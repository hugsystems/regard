using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.Core.Backup;

/// <summary>The limits a restore enforces (see <see cref="BackupService.DefaultRestoreLimits"/>); tests pass small ones.</summary>
public sealed record RestoreLimits(long MaxBytes, int MaxEntries);

/// <summary>A restore was refused before anything was touched (the target folder holds foreign files, or it holds data and overwriting was not asked for).</summary>
/// <param name="canOverwrite">True when asking for an overwrite would help (the target holds Regard data); false when the folder is foreign.</param>
public sealed class RestoreRefusedException(string message, bool canOverwrite = false) : InvalidOperationException(message)
{
    public bool CanOverwrite { get; } = canOverwrite;
}

/// <summary>
/// Backup = one zip with <c>regard.db</c> and <c>attachments/</c>. The database is copied with
/// <c>VACUUM INTO</c> (a consistent snapshot, never a raw copy of a live WAL database).
/// Creating writes <c>&lt;out&gt;.tmp</c> and renames it at the end; restoring extracts into a staging folder, checks the database
/// and swaps folders by rename, so a failed restore never leaves a half-written data folder.
/// </summary>
public sealed class BackupService
{
    public const string DatabaseEntry = "regard.db";
    public const string AttachmentsPrefix = "attachments/";
    private const string PreRestoreInfix = ".pre-restore-";
    public const string TempFolderName = ".tmp";
    public static readonly TimeSpan DefaultPreRestoreRetention = TimeSpan.FromDays(30);

    /// <summary>Restore limits: a backup of a CRM is never this big; a zip bomb or a manipulated file must not fill the disk.</summary>
    public const long MaxRestoreBytes = 2L * 1024 * 1024 * 1024;
    public const int MaxRestoreEntries = 100_000;
    public static readonly RestoreLimits DefaultRestoreLimits = new(MaxRestoreBytes, MaxRestoreEntries);
    private const long RatioCheckAboveBytes = 200L * 1024 * 1024;
    private const int MaxCompressionRatio = 150;

    private readonly RegardDatabase _db;

    public BackupService(RegardDatabase db) => _db = db;

    /// <summary>
    /// Writes the backup zip. The target must be outside the data folder. Orphan attachment files are removed first,
    /// so the backup does not carry dead weight. An existing target is replaced only after the new zip is complete.
    /// </summary>
    public async Task CreateAsync(string zipPath, CancellationToken ct = default)
    {
        var target = Path.GetFullPath(zipPath);
        var dataRoot = Path.GetFullPath(_db.DataDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        if (target.StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
            throw RegardValidationException.Of("Backup.Error.InsideDataFolder", _db.DataDir);

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        try { await new AttachmentService(_db).CleanupOrphansAsync(ct: ct); }
        catch (IOException) { /* cleaning up is a courtesy; the backup must still happen */ }

        var tmp = target + ".tmp";
        // The plain-text snapshot lives in the data folder (protected like the data itself, not in the shared %TEMP%) and is always removed.
        var tempDir = Path.Combine(_db.DataDir, TempFolderName);
        Directory.CreateDirectory(tempDir);
        var snapshot = Path.Combine(tempDir, "backup-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await using (var conn = await _db.OpenConnectionAsync(ct))
                await conn.ExecAsync($"VACUUM INTO '{snapshot.Replace("'", "''")}'");

            TryDelete(tmp);
            await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(snapshot, DatabaseEntry, CompressionLevel.Optimal);

                if (Directory.Exists(_db.AttachmentsDir))
                    // only files Regard itself stored (the zip must be restorable: restore accepts nothing else)
                    foreach (var file in Directory.EnumerateFiles(_db.AttachmentsDir))
                    {
                        ct.ThrowIfCancellationRequested();
                        var fileName = Path.GetFileName(file);
                        if (!AttachmentPaths.IsValidStoredName(fileName)) continue;
                        zip.CreateEntryFromFile(file, AttachmentsPrefix + fileName, CompressionLevel.Optimal);
                    }
            }
            File.Move(tmp, target, overwrite: true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
        finally
        {
            TryDelete(snapshot);
            TryDelete(snapshot + "-wal");
            TryDelete(snapshot + "-shm");
            try { if (Directory.Exists(tempDir) && !Directory.EnumerateFileSystemEntries(tempDir).Any()) Directory.Delete(tempDir); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // ---- leftovers: temp snapshots and the previous data folders of restores ----

    /// <summary>Removes snapshot files that a crashed backup left in <c>&lt;data&gt;\.tmp</c> (call at startup). Returns how many were deleted.</summary>
    public static int CleanupTemp(string dataDir)
    {
        var dir = Path.Combine(dataDir, TempFolderName);
        if (!Directory.Exists(dir)) return 0;
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            // a backup that runs right now owns its file: only touch what has been idle for a while
            if (File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddHours(-1)) continue;
            try { File.Delete(file); removed++; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>A folder <c>&lt;data&gt;.pre-restore-&lt;timestamp&gt;</c> that a restore left behind (the data as it was before).</summary>
    public sealed record PreRestoreFolder(string Path, DateTimeOffset Created);

    /// <summary>The previous-state folders next to <paramref name="dataDir"/>, oldest first. The date comes from the folder name.</summary>
    public static IReadOnlyList<PreRestoreFolder> ListPreRestoreFolders(string dataDir)
    {
        var root = Path.GetFullPath(dataDir).TrimEnd('\\', '/');
        var parent = Path.GetDirectoryName(root);
        if (parent == null || !Directory.Exists(parent)) return [];
        var prefix = Path.GetFileName(root) + PreRestoreInfix;
        var list = new List<PreRestoreFolder>();
        foreach (var dir in Directory.EnumerateDirectories(parent, prefix + "*"))
        {
            var suffix = Path.GetFileName(dir)[prefix.Length..];
            var created = suffix.Length >= 15 && DateTime.TryParseExact(suffix[..15], "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed)
                ? new DateTimeOffset(parsed, TimeZoneInfo.Local.GetUtcOffset(parsed))
                : new DateTimeOffset(Directory.GetCreationTime(dir));
            list.Add(new PreRestoreFolder(dir, created));
        }
        return list.OrderBy(f => f.Created).ToList();
    }

    /// <summary>Deletes previous-state folders older than <paramref name="olderThan"/> (default 30 days). Returns the removed (or, on a dry run, the affected) folders.</summary>
    public static IReadOnlyList<PreRestoreFolder> CleanupPreRestoreFolders(string dataDir, TimeSpan? olderThan = null, TimeProvider? time = null, bool dryRun = false)
    {
        var limit = (time ?? TimeProvider.System).GetLocalNow() - (olderThan ?? DefaultPreRestoreRetention);
        var affected = new List<PreRestoreFolder>();
        foreach (var f in ListPreRestoreFolders(dataDir).Where(f => f.Created < limit))
        {
            if (!dryRun)
            {
                TryDeleteDirectory(f.Path);
                if (Directory.Exists(f.Path)) continue; // locked: stays until the next start
            }
            affected.Add(f);
        }
        return affected;
    }

    /// <summary>
    /// Restores a backup zip into <paramref name="dataDir"/>. Refuses when the folder already holds data
    /// (contacts, activities, history, notes, saved searches or attachment files) unless <paramref name="overwrite"/> is true.
    /// The zip is extracted next to the data folder, the database is checked (<c>PRAGMA integrity_check</c>, schema version not newer
    /// than this build), then the folders are swapped by rename. The previous data stays as <c>&lt;data&gt;.pre-restore-&lt;timestamp&gt;</c>
    /// (only the newest one is kept). Any failure leaves the current data untouched.
    /// Close the application's own database use first; no connection to the target may be open.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a zip, no database inside, damaged database, schema newer than this Regard.</exception>
    /// <exception cref="InvalidOperationException">The target holds data and <paramref name="overwrite"/> is false.</exception>
    public static async Task RestoreAsync(string zipPath, string dataDir, bool overwrite = false, CancellationToken ct = default,
        TimeProvider? time = null, RestoreLimits? limits = null)
    {
        time ??= TimeProvider.System;
        limits ??= DefaultRestoreLimits;
        var root = Path.GetFullPath(dataDir).TrimEnd('\\', '/');
        var parent = Path.GetDirectoryName(root) ?? throw new ArgumentException("The data folder has no parent folder.", nameof(dataDir));
        var name = Path.GetFileName(root);

        using var zip = ZipFile.OpenRead(zipPath); // InvalidDataException for anything that is not a zip

        if (zip.GetEntry(DatabaseEntry) == null)
            throw new InvalidDataException(Loc.Get("Backup.Error.NotABackup"));

        // The target may only be a new/empty folder or a Regard data folder: never a folder with somebody else's files,
        // because the swap below moves (and, when nothing worth keeping is left, deletes) the old folder.
        var state = DataFolderGuard.Inspect(root);
        if (state == DataFolderState.Foreign)
            throw new RestoreRefusedException(ForeignFolderMessage(root));

        // Validate every entry before touching anything: only what Regard writes, no tricks, within the limits.
        var staging = Path.Combine(parent, name + ".restore-" + Guid.NewGuid().ToString("N")[..8]);
        var total = ValidateEntries(zip, new FileInfo(zipPath).Length, staging, limits);
        CheckFreeSpace(parent, total);

        var hadData = await HasDataAsync(root, ct);
        if (!overwrite && hadData)
            throw new RestoreRefusedException(Loc.Get("Backup.Error.TargetHasData"), canOverwrite: true);

        string? previous = null;
        try
        {
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(Path.Combine(staging, "attachments"));
            long written = 0;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.FullName == DemoGuard.MarkerFile) continue; // directory entry; the marker belongs to the folder
                var target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                written += await ExtractAsync(entry, target, limits.MaxBytes - written, ct);
            }

            zip.Dispose(); // the zip may lie inside the data folder: its handle must not block the rename below
            await VerifyDatabaseAsync(Path.Combine(staging, DatabaseEntry), ct);
            SqliteConnection.ClearAllPools();

            // Swap by rename. Moving the current folder fails (and changes nothing) when a file in it is still in use.
            if (Directory.Exists(root))
            {
                previous = UniqueDirectory(parent, name + PreRestoreInfix + time.GetLocalNow().ToString("yyyyMMdd-HHmmss"));
                Directory.Move(root, previous);
            }
            try { Directory.Move(staging, root); }
            catch
            {
                if (previous != null) { try { Directory.Move(previous, root); } catch (IOException) { } }
                throw;
            }
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }

        if (previous != null)
        {
            // Logs and the demo marker belong to the folder, not to the backup.
            CarryOver(previous, root, "logs");
            CarryOver(previous, root, DemoGuard.MarkerFile);
            CarryOver(previous, root, SettingsFile.FileName);   // the settings of this PC survive a restore: automatic backup target ...
            CarryOver(previous, root, UiSettingsFile.FileName); // ... and the window's memory (language, first-start hint)
        }
        foreach (var old in Directory.EnumerateDirectories(parent, name + PreRestoreInfix + "*"))
            if (!string.Equals(Path.GetFullPath(old), previous, StringComparison.OrdinalIgnoreCase)) TryDeleteDirectory(old);
        if (previous != null && !hadData) TryDeleteDirectory(previous); // nothing worth keeping
    }

    /// <summary>The refusal text for a restore into a folder that holds somebody else's files.</summary>
    public static string ForeignFolderMessage(string folder) => Loc.Format("Backup.Error.ForeignFolder", folder);

    /// <summary>Only entries Regard writes, within the limits. Returns the declared total of the uncompressed sizes.</summary>
    private static long ValidateEntries(ZipArchive zip, long zipFileSize, string staging, RestoreLimits limits)
    {
        if (zip.Entries.Count > limits.MaxEntries)
            throw new InvalidDataException(Loc.Format("Backup.Error.TooManyEntries", zip.Entries.Count, limits.MaxEntries));

        var stagingWithSep = staging + Path.DirectorySeparatorChar;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0, compressed = 0;
        foreach (var entry in zip.Entries)
        {
            var n = entry.FullName;
            var allowed = n == DatabaseEntry || n == DemoGuard.MarkerFile || n == AttachmentsPrefix
                || (n.StartsWith(AttachmentsPrefix, StringComparison.Ordinal) && AttachmentPaths.IsValidStoredName(n[AttachmentsPrefix.Length..]));
            if (!allowed || n.Contains(':') || n.Contains('\\'))
                throw new InvalidDataException(Loc.Format("Backup.Error.ForeignEntry", Shorten(n)));
            if (!seen.Add(n))
                throw new InvalidDataException(Loc.Format("Backup.Error.DuplicateEntry", Shorten(n)));
            var full = Path.GetFullPath(Path.Combine(staging, n));
            if (!full.StartsWith(stagingWithSep, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.Format("Backup.Error.UnsafePath", Shorten(n)));
            total += entry.Length;
            compressed += entry.CompressedLength;
            if (total > limits.MaxBytes)
                throw new InvalidDataException(Loc.Format("Backup.Error.TooBig", FormatSize(limits.MaxBytes)));
        }
        if (total > RatioCheckAboveBytes && total / Math.Max(1, Math.Max(compressed, zipFileSize)) > MaxCompressionRatio)
            throw new InvalidDataException(Loc.Get("Backup.Error.Ratio"));
        return total;
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024 * 1024):0.#} GB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..60] + "…";

    private static void CheckFreeSpace(string folder, long needed)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return; // network share: no reliable figure
            var free = new DriveInfo(root).AvailableFreeSpace;
            if (free < needed + needed / 10 + 10 * 1024 * 1024)
                throw new InvalidDataException(Loc.Format("Backup.Error.NoSpace", root, needed / (1024 * 1024), free / (1024 * 1024)));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { /* unknown drive: the copy itself will fail cleanly */ }
    }

    /// <summary>Copies one entry and counts what really comes out (a header may lie about the size).</summary>
    private static async Task<long> ExtractAsync(ZipArchiveEntry entry, string target, long budget, CancellationToken ct)
    {
        await using var input = entry.Open();
        await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long written = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            written += read;
            if (written > entry.Length || written > budget)
                throw new InvalidDataException(Loc.Get("Backup.Error.Damaged"));
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        return written;
    }

    private static async Task VerifyDatabaseAsync(string dbPath, CancellationToken ct)
    {
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
            await using var conn = new SqliteConnection(cs);
            await conn.OpenAsync(ct);

            await using (var cmd = conn.Cmd("PRAGMA integrity_check"))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                var first = await r.ReadAsync(ct) ? r.GetString(0) : "no result";
                if (!string.Equals(first, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Loc.Format("Backup.Error.DbDamaged", first));
            }

            await using (var cmd = conn.Cmd("PRAGMA user_version"))
            {
                var version = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                if (version > RegardDatabase.CurrentSchemaVersion)
                    throw new InvalidDataException(Loc.Format("Backup.Error.Newer", version, RegardDatabase.CurrentSchemaVersion));
            }

            // A manipulated backup must not smuggle in paths: every stored attachment name has to be one that Regard generates.
            if (await conn.CountAsync("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='attachment'") > 0)
                await using (var cmd = conn.Cmd("SELECT stored_name FROM attachment"))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    while (await r.ReadAsync(ct))
                        if (!AttachmentPaths.IsValidStoredName(r.IsDBNull(0) ? null : r.GetString(0)))
                            throw new InvalidDataException(Loc.Format("Backup.Error.BadAttachmentName", r.IsDBNull(0) ? "" : r.GetString(0)));

            var tables = await conn.CountAsync("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('contact','activity','status')");
            if (tables != 3)
                throw new InvalidDataException(Loc.Get("Backup.Error.NotRegardDb"));
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException(Loc.Get("Backup.Error.Unreadable"), ex);
        }
    }

    private static string UniqueDirectory(string parent, string baseName)
    {
        var path = Path.Combine(parent, baseName);
        for (var i = 2; Directory.Exists(path); i++) path = Path.Combine(parent, baseName + "-" + i);
        return path;
    }

    private static void CarryOver(string from, string to, string name)
    {
        try
        {
            var source = Path.Combine(from, name);
            var target = Path.Combine(to, name);
            if (Directory.Exists(source) && !Directory.Exists(target)) Directory.Move(source, target);
            else if (File.Exists(source) && !File.Exists(target)) File.Copy(source, target);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static async Task<bool> HasDataAsync(string root, CancellationToken ct)
    {
        var attachments = Path.Combine(root, "attachments");
        if (Directory.Exists(attachments) && Directory.EnumerateFiles(attachments, "*", SearchOption.AllDirectories).Any())
            return true;

        var dbPath = Path.Combine(root, DatabaseEntry);
        if (!File.Exists(dbPath) || new FileInfo(dbPath).Length == 0) return false;
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
            await using var conn = new SqliteConnection(cs);
            await conn.OpenAsync(ct);
            foreach (var table in new[] { "contact", "activity", "history", "note", "saved_search" })
                if (await conn.CountAsync($"SELECT COUNT(*) FROM {table}") > 0) return true;
            return false;
        }
        catch (SqliteException)
        {
            return true; // unreadable file: do not overwrite silently
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
