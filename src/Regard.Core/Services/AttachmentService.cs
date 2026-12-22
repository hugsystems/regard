using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;

namespace Regard.Core.Services;

/// <summary>Result of <see cref="AttachmentService.CleanupOrphansAsync"/>.</summary>
/// <param name="OrphanFiles">Stored names of files without a database row.</param>
/// <param name="RemovedCount">How many of them were deleted (0 on a dry run).</param>
/// <param name="MissingFiles">Rows whose file is gone (reported, never removed).</param>
public sealed record OrphanReport(IReadOnlyList<string> OrphanFiles, int RemovedCount, IReadOnlyList<Attachment> MissingFiles);

/// <summary>
/// Files are copied into <c>attachments\</c> under a unique stored name (never linked).
/// When an activity is completed its attachments are shared with the history entries (same stored file);
/// the file is removed when the last row referencing it is deleted.
/// </summary>
public sealed class AttachmentService
{
    /// <summary>An unreferenced file younger than this is not an orphan yet.</summary>
    public static readonly TimeSpan DefaultOrphanAge = TimeSpan.FromHours(24);

    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public AttachmentService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<Attachment> AddAsync(string ownerType, long ownerId, string sourcePath, CancellationToken ct = default)
    {
        if (ownerType != OwnerTypes.Activity && ownerType != OwnerTypes.History)
            throw new ArgumentException($"Unknown owner type '{ownerType}'.", nameof(ownerType));
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Attachment source not found.", sourcePath);

        Directory.CreateDirectory(_db.AttachmentsDir);
        var fileName = Path.GetFileName(sourcePath);
        var storedName = Guid.NewGuid().ToString("N") + AttachmentPaths.StoredExtension(fileName);
        var target = AttachmentPaths.Resolve(_db.AttachmentsDir, storedName);
        File.Copy(sourcePath, target, overwrite: false);
        // File.Copy keeps the old write time of the source: without this a fresh copy would look years old and the orphan cleanup
        // (which runs with every backup) could take it for a leftover before its database row exists.
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);

        long size;
        string sha;
        await using (var fs = File.OpenRead(target))
        {
            size = fs.Length;
            sha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        }

        var now = _time.GetLocalNow();
        try
        {
            await using var conn = await _db.OpenConnectionAsync(ct);
            var id = await conn.InsertAsync("""
                INSERT INTO attachment(owner_type,owner_id,file_name,stored_name,size,sha256,created_at)
                VALUES(@t,@o,@f,@s,@z,@h,@n)
                """, ("t", ownerType), ("o", ownerId), ("f", fileName), ("s", storedName), ("z", size), ("h", sha), ("n", Iso.Format(now)));
            return new Attachment
            {
                Id = id, OwnerType = ownerType, OwnerId = ownerId, FileName = fileName, StoredName = storedName,
                Size = size, Sha256 = sha, CreatedAt = now,
            };
        }
        catch
        {
            File.Delete(target);
            throw;
        }
    }

    public async Task<List<Attachment>> ListAsync(string ownerType, long ownerId, CancellationToken ct = default)
    {
        var list = new List<Attachment>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("""
            SELECT id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at FROM attachment
            WHERE owner_type=@t AND owner_id=@o ORDER BY id
            """, ("t", ownerType), ("o", ownerId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Attachment
            {
                Id = r.GetInt64(0), OwnerType = r.GetString(1), OwnerId = r.GetInt64(2), FileName = r.GetString(3),
                StoredName = r.GetString(4), Size = r.GetInt64(5), Sha256 = r.GetString(6), CreatedAt = r.Date(7),
            });
        return list;
    }

    /// <summary>One attachment by id, or null.</summary>
    public async Task<Attachment?> GetAsync(long attachmentId, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("""
            SELECT id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at FROM attachment WHERE id=@id
            """, ("id", attachmentId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new Attachment
        {
            Id = r.GetInt64(0), OwnerType = r.GetString(1), OwnerId = r.GetInt64(2), FileName = r.GetString(3),
            StoredName = r.GetString(4), Size = r.GetInt64(5), Sha256 = r.GetString(6), CreatedAt = r.Date(7),
        };
    }

    /// <summary>All attachments of a contact: those of its history entries and of its activities, oldest first.</summary>
    public async Task<List<Attachment>> ListForContactAsync(long contactId, CancellationToken ct = default)
    {
        var list = new List<Attachment>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("""
            SELECT id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at FROM attachment
            WHERE (owner_type='history' AND owner_id IN (SELECT id FROM history WHERE contact_id=@c))
               OR (owner_type='activity' AND owner_id IN (SELECT activity_id FROM activity_contact WHERE contact_id=@c))
            ORDER BY id
            """, ("c", contactId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Attachment
            {
                Id = r.GetInt64(0), OwnerType = r.GetString(1), OwnerId = r.GetInt64(2), FileName = r.GetString(3),
                StoredName = r.GetString(4), Size = r.GetInt64(5), Sha256 = r.GetString(6), CreatedAt = r.Date(7),
            });
        return list;
    }

    /// <summary>Absolute path of the stored copy (to open it with the shell).</summary>
    /// <exception cref="InvalidDataException">The stored name is invalid or points outside <c>attachments\</c> (manipulated database).</exception>
    public string GetFullPath(Attachment attachment) => AttachmentPaths.Resolve(_db.AttachmentsDir, attachment.StoredName);

    private static readonly HashSet<string> UnsafeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".bat", ".cmd", ".com", ".scr", ".msi", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".lnk", ".url",
        ".hta", ".reg", ".jar", ".cpl", ".pif",
        // macro-enabled Office files, disk images, packages, help and system files, shell links and other launchers
        ".docm", ".xlsm", ".pptm", ".dotm", ".iso", ".img", ".vhd", ".vhdx", ".msix", ".appx", ".appinstaller", ".chm", ".dll", ".sys",
        ".scf", ".library-ms", ".settingcontent-ms", ".application", ".gadget", ".msp", ".mst",
        // pages and images that run script in a browser, more script hosts and launchers, remote desktop and console files
        ".html", ".htm", ".svg", ".vbe", ".wsh", ".xll", ".rdp", ".msc", ".py", ".pyw", ".ps1xml", ".psc1", ".url", ".website",
        ".appref-ms", ".jnlp",
    };

    /// <summary>
    /// True for file types that run code or change the system when opened (programs, scripts, shortcuts, registry files).
    /// GUI and CLI ask before opening such a file. Works on a file name or a path; the check is on the last extension only.
    /// </summary>
    public static bool IsPotentiallyUnsafe(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var name = fileName.Trim().TrimEnd('.', ' '); // Windows ignores trailing dots and spaces: "setup.exe." is "setup.exe"
        var ext = Path.GetExtension(name);
        return ext.Length > 1 && UnsafeExtensions.Contains(ext);
    }

    /// <summary>
    /// Finds files in the attachment folder that no row references (they are deleted unless <paramref name="dryRun"/>) and rows whose
    /// file is missing (only reported). Only files whose name is one Regard generates are ever touched (anything else in the folder is
    /// left alone), and files younger than <paramref name="minAge"/> (default 24 hours) are skipped, so a file that is just being added
    /// is never taken for an orphan.
    /// </summary>
    public async Task<OrphanReport> CleanupOrphansAsync(bool dryRun = false, TimeSpan? minAge = null, CancellationToken ct = default)
    {
        var age = minAge ?? DefaultOrphanAge;
        // list the folder first, read the rows second: a file that is added in between is in the rows but not in the list, never the other way round
        var files = Directory.Exists(_db.AttachmentsDir) ? Directory.EnumerateFiles(_db.AttachmentsDir).ToList() : [];
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Attachment>();
        await using (var conn = await _db.OpenConnectionAsync(ct))
        await using (var cmd = conn.Cmd("SELECT id,owner_type,owner_id,file_name,stored_name,size,sha256,created_at FROM attachment ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var a = new Attachment
                {
                    Id = r.GetInt64(0), OwnerType = r.GetString(1), OwnerId = r.GetInt64(2), FileName = r.GetString(3),
                    StoredName = r.GetString(4), Size = r.GetInt64(5), Sha256 = r.GetString(6), CreatedAt = r.Date(7),
                };
                rows.Add(a);
                referenced.Add(a.StoredName);
            }

        var orphans = new List<string>();
        var removed = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            if (!AttachmentPaths.IsValidStoredName(name)) continue;   // not ours: never delete it
            if (referenced.Contains(name)) continue;
            if (File.GetLastWriteTimeUtc(file) > DateTime.UtcNow - age) continue;
            orphans.Add(name);
            if (dryRun) continue;
            try { File.Delete(file); removed++; }
            catch (IOException) { /* locked: stays an orphan until the next cleanup */ }
            catch (UnauthorizedAccessException) { }
        }

        var missing = rows.Where(a => AttachmentPaths.TryResolve(_db.AttachmentsDir, a.StoredName) is not { } p || !File.Exists(p)).ToList();
        return new OrphanReport(orphans, removed, missing);
    }

    public async Task DeleteAsync(long attachmentId, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        string? stored;
        await using (var cmd = conn.Cmd("SELECT stored_name FROM attachment WHERE id=@id", ("id", attachmentId)))
            stored = await cmd.ExecuteScalarAsync(ct) as string;
        if (stored == null) return;
        await conn.ExecAsync("DELETE FROM attachment WHERE id=@id", ("id", attachmentId));
        await DeleteUnreferencedFilesAsync(conn, _db.AttachmentsDir, new[] { stored }, ct);
    }

    /// <summary>Deletes the rows of one owner and returns their stored names; call <see cref="DeleteUnreferencedFilesAsync"/> after commit.</summary>
    internal static async Task<List<string>> RemoveRowsAsync(SqliteConnection conn, string ownerType, long ownerId, CancellationToken ct)
    {
        var names = new List<string>();
        await using (var cmd = conn.Cmd("SELECT stored_name FROM attachment WHERE owner_type=@t AND owner_id=@o", ("t", ownerType), ("o", ownerId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) names.Add(r.GetString(0));
        await conn.ExecAsync("DELETE FROM attachment WHERE owner_type=@t AND owner_id=@o", ("t", ownerType), ("o", ownerId));
        return names;
    }

    internal static async Task DeleteUnreferencedFilesAsync(SqliteConnection conn, string attachmentsDir, IEnumerable<string> storedNames, CancellationToken ct)
    {
        foreach (var name in storedNames.Distinct())
        {
            if (await conn.CountAsync("SELECT COUNT(*) FROM attachment WHERE stored_name=@n", ("n", name)) > 0) continue;
            var path = AttachmentPaths.TryResolve(attachmentsDir, name);
            if (path == null) continue; // not a name Regard generates: never delete anything it points to
            try { File.Delete(path); }
            catch (IOException) { /* locked by a viewer; stays as an orphan file */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
