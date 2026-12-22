using System.Globalization;
using Regard.Core.Data;
using Regard.Localization;

namespace Regard.Core.Backup;

/// <param name="Enabled">Default true: the backup runs without asking.</param>
/// <param name="Target">Folder for the backup files (created on demand).</param>
/// <param name="Keep">How many backups stay in the folder (1..100).</param>
/// <param name="IntervalHours">A new backup is due when the last successful one is at least this old.</param>
/// <param name="LastRunUtc">Time of the last <b>successful</b> automatic or manual run; null = never.</param>
/// <param name="LastAttemptUtc">Time of the last try, successful or not.</param>
/// <param name="LastResultOk">null = nothing ran yet.</param>
/// <param name="LastResultMessage">The file name on success, the German error text on failure.</param>
public sealed record AutoBackupSettings(bool Enabled, string Target, int Keep, int IntervalHours, DateTimeOffset? LastRunUtc,
    DateTimeOffset? LastAttemptUtc, bool? LastResultOk, string? LastResultMessage)
{
    /// <summary>"ok: name" / "error: text" as stored in the settings table.</summary>
    public string? LastResult => LastResultOk is null ? null : (LastResultOk.Value ? "ok: " : "error: ") + LastResultMessage;
}

/// <param name="Due">A backup is due now (also after a failed try: it is retried at once).</param>
/// <param name="NeedsAttention">The last try failed, or the last successful backup is too old: somebody should look (CLI exit code 4).</param>
public sealed record AutoBackupStatus(AutoBackupSettings Settings, bool Due, bool NeedsAttention);

/// <param name="Ran">False when nothing was due (or the feature is off).</param>
/// <param name="Ok">True when no error happened (also when nothing was due).</param>
public sealed record AutoBackupRun(bool Ran, bool Ok, string? Path, string? Message, IReadOnlyList<string> Removed)
{
    public static AutoBackupRun Skipped(string reason) => new(false, true, null, reason, []);
}

/// <summary>
/// The automatic backup: on by default, daily, the newest 10 files are kept, no question asked. Settings live in
/// <c>&lt;data&gt;\settings.json</c> (keys <c>autobackup.*</c>), not in the database, so that a restore never changes them; databases of earlier
/// versions that still hold the values in table <c>meta</c> are migrated on first use (the values move, the rows are deleted). <see cref="RunIfDueAsync"/> is called by the app (a minute after the start, then hourly,
/// once at shutdown) and by <c>backup auto run</c>; it never throws, errors are recorded and shown by the app. The backup itself is
/// <see cref="BackupService"/> (consistent snapshot, refuses the data folder as target), the rotation <see cref="BackupRotation"/>.
/// </summary>
public sealed class AutoBackupService
{
    public const int DefaultKeep = 10;
    public const int DefaultIntervalHours = 24;
    public const int MaxKeep = 100;
    public const int MaxIntervalHours = 24 * 30;
    public const string DefaultFolderName = "Regard Backups";
    public const string DemoFolderName = "Regard Demo Backups";

    /// <summary>
    /// The back-off the app's own scheduler can ask for (<see cref="RunIfDueAsync(bool, CancellationToken)"/> with true): after a failed try it waits this long,
    /// so the hourly timer and the shutdown run do not hammer a missing drive. The command line (<c>backup auto run</c>) never waits:
    /// a failed run is due again immediately, so a scheduled task that repeats after five minutes really retries.
    /// </summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);

    /// <summary>The info bar shows when the last successful backup is older than this (or twice the interval, whichever is longer).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(3);

    private const string KeyEnabled = "autobackup.enabled";
    private const string KeyTarget = "autobackup.target";
    private const string KeyKeep = "autobackup.keep";
    private const string KeyInterval = "autobackup.intervalHours";
    private const string KeyLastRun = "autobackup.lastRunUtc";
    private const string KeyLastAttempt = "autobackup.lastAttemptUtc";
    private const string KeyLastResult = "autobackup.lastResult";

    private readonly RegardDatabase _db;
    private readonly DataLocation _location;
    private readonly BackupService _backup;
    private readonly TimeProvider _time;
    private readonly string _defaultTarget;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SettingsFile _settings;

    /// <param name="defaultTarget">Test hook; normally <c>Documents\Regard Backups</c> (demo: next to the demo data folder).</param>
    public AutoBackupService(RegardDatabase db, DataLocation location, BackupService backup, TimeProvider? time = null, string? defaultTarget = null)
    {
        _db = db;
        _location = location;
        _backup = backup;
        _time = time ?? TimeProvider.System;
        _defaultTarget = defaultTarget ?? DefaultTargetFor(location);
        _settings = new SettingsFile(location.DataDir);
    }

    /// <summary>
    /// Real data: <c>%USERPROFILE%\Documents\Regard Backups</c>. Demo: <c>&lt;demo data dir&gt;\..\Regard Demo Backups</c>,
    /// so the demo never writes into the user's Documents.
    /// </summary>
    public static string DefaultTargetFor(DataLocation location, string? documents = null)
    {
        if (location.IsDemo)
        {
            var root = Path.GetFullPath(location.DataDir).TrimEnd('\\', '/');
            var parent = Path.GetDirectoryName(root) ?? root;
            return Path.Combine(parent, DemoFolderName);
        }
        documents ??= Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
            documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
        return Path.Combine(documents, DefaultFolderName);
    }

    public string DefaultTarget => _defaultTarget;

    // ---------------------------------------------------------------- settings

    private static readonly string[] AllKeys = { KeyEnabled, KeyTarget, KeyKeep, KeyInterval, KeyLastRun, KeyLastAttempt, KeyLastResult };

    /// <summary>
    /// Earlier versions kept the settings in the database. Moves such values into settings.json (a key that already has a value there wins,
    /// so a restored old database cannot overwrite the current settings) and deletes the rows. Cheap when there is nothing to move.
    /// </summary>
    private async Task MigrateLegacyAsync(CancellationToken ct)
    {
        List<(string Key, string Value)> legacy = [];
        foreach (var key in AllKeys)
            if (await MetaStore.GetAsync(_db, key, ct) is { } value) legacy.Add((key, value));
        if (legacy.Count == 0) return;
        _settings.Update(d => { foreach (var (key, value) in legacy) d.TryAdd(key, value); });
        await MetaStore.DeleteAsync(_db, AllKeys, ct);
    }

    public async Task<AutoBackupSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        await MigrateLegacyAsync(ct);
        var values = new Dictionary<string, string?>();
        foreach (var key in AllKeys) values[key] = _settings.Get(key);

        var keep = int.TryParse(values[KeyKeep], NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? Math.Clamp(k, 1, MaxKeep) : DefaultKeep;
        var hours = int.TryParse(values[KeyInterval], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? Math.Clamp(h, 1, MaxIntervalHours) : DefaultIntervalHours;
        var target = string.IsNullOrWhiteSpace(values[KeyTarget]) ? _defaultTarget : values[KeyTarget]!;
        bool? ok = null;
        string? message = null;
        if (values[KeyLastResult] is { Length: > 0 } result)
        {
            if (result.StartsWith("ok: ", StringComparison.Ordinal)) { ok = true; message = result[4..]; }
            else if (result.StartsWith("error: ", StringComparison.Ordinal)) { ok = false; message = result[7..]; }
        }
        return new AutoBackupSettings(
            values[KeyEnabled] != "0", target, keep, hours, ParseTime(values[KeyLastRun]), ParseTime(values[KeyLastAttempt]), ok, message);
    }

    /// <summary>Changes the given settings (null = unchanged). Rejects a target inside the data folder and numbers out of range.</summary>
    public async Task<AutoBackupSettings> UpdateAsync(bool? enabled = null, string? target = null, int? keep = null, int? intervalHours = null,
        CancellationToken ct = default)
    {
        if (keep is { } k && (k < 1 || k > MaxKeep))
            throw RegardValidationException.Of("AutoBackup.Error.Keep", MaxKeep);
        if (intervalHours is { } h && (h < 1 || h > MaxIntervalHours))
            throw RegardValidationException.Of("AutoBackup.Error.Interval", MaxIntervalHours);
        string? fullTarget = null;
        if (target != null)
        {
            if (string.IsNullOrWhiteSpace(target))
                throw RegardValidationException.Of("AutoBackup.Error.Target");
            var check = BackupTargetCheck.Check(target, _location.DataDir);
            if (!check.IsValid)
            {
                throw new RegardValidationException(check.InsideDataFolder ? "Backup.Error.InsideDataFolder" : "AutoBackup.Error.Target", check.Error!);
            }
            fullTarget = check.FullPath!;
        }

        await MigrateLegacyAsync(ct);
        _settings.Update(d =>
        {
            if (enabled is { } e) d[KeyEnabled] = e ? "1" : "0";
            if (fullTarget != null) d[KeyTarget] = fullTarget;
            if (keep is { } k2) d[KeyKeep] = k2.ToString(CultureInfo.InvariantCulture);
            if (intervalHours is { } h2) d[KeyInterval] = h2.ToString(CultureInfo.InvariantCulture);
        });
        return await GetSettingsAsync(ct);
    }

    private bool IsInsideDataFolder(string fullPath)
    {
        var dataRoot = Path.GetFullPath(_location.DataDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return (fullPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar).StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- when is a backup due, what needs attention

    /// <summary>
    /// True when the feature is on and the last successful run is at least the interval old (or there was none) <b>or the last try failed</b>:
    /// a failure never makes the next run "not due". Only <paramref name="applyRetryBackoff"/> (the app's scheduler) waits
    /// <see cref="RetryAfterFailure"/> after a failed try.
    /// </summary>
    public static bool IsDue(AutoBackupSettings s, DateTimeOffset now, bool applyRetryBackoff = false)
    {
        if (!s.Enabled) return false;
        if (s.LastResultOk == false)
            return !(applyRetryBackoff && s.LastAttemptUtc is { } attempt && now - attempt < RetryAfterFailure);
        return s.LastRunUtc is not { } last || now - last >= TimeSpan.FromHours(s.IntervalHours);
    }

    /// <summary>
    /// True when the user should be told: the feature is on and the last try failed, or the last successful backup is older than
    /// <see cref="StaleAfter"/> (at least twice the interval). Never true for "nothing ran yet" and never while the feature is off.
    /// </summary>
    public static bool NeedsAttention(AutoBackupSettings s, DateTimeOffset now)
    {
        if (!s.Enabled) return false;
        if (s.LastResultOk == false) return true;
        var limit = TimeSpan.FromHours(Math.Max(StaleAfter.TotalHours, 2.0 * s.IntervalHours));
        return s.LastRunUtc is { } last && now - last > limit;
    }

    // ---------------------------------------------------------------- status, target, files

    /// <summary>Settings plus what a monitor or the info bar wants to know: is a backup due, does someone have to look at it.</summary>
    public async Task<AutoBackupStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        var now = _time.GetUtcNow();
        return new AutoBackupStatus(settings, IsDue(settings, now), NeedsAttention(settings, now));
    }

    /// <summary>Checks a target folder (default: the configured one) for the settings page: error and warnings, see <see cref="BackupTargetCheck"/>.</summary>
    public async Task<BackupTargetResult> CheckTargetAsync(string? target = null, CancellationToken ct = default)
    {
        target ??= (await GetSettingsAsync(ct)).Target;
        return BackupTargetCheck.Check(target, _location.DataDir);
    }

    /// <summary>The backups in the configured target folder, newest first (empty when the folder is missing or unreachable).</summary>
    public async Task<IReadOnlyList<BackupFile>> ListBackupsAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        try { return BackupRotation.ListFiles(settings.Target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    // ---------------------------------------------------------------- running

    /// <summary>Creates a backup when one is due. Never throws; an error is recorded in the settings and returned. No back-off after a failure.</summary>
    public Task<AutoBackupRun> RunIfDueAsync(CancellationToken ct = default) => RunIfDueAsync(false, ct);

    /// <param name="applyRetryBackoff">The app's scheduler passes true: after a failed try it waits <see cref="RetryAfterFailure"/>.</param>
    public async Task<AutoBackupRun> RunIfDueAsync(bool applyRetryBackoff, CancellationToken ct = default)
    {
        try { return await RunCoreAsync(onlyIfDue: true, applyRetryBackoff, ct); }
        catch (OperationCanceledException) { return new AutoBackupRun(false, false, null, Loc.Get("Err.Cancelled"), []); }
        catch (Exception ex) { return new AutoBackupRun(false, false, null, UserMessages.Describe(ex), []); }
    }

    /// <summary>Backs up now into the configured target with rotation (also when the feature is off or nothing is due). Never throws.</summary>
    public async Task<AutoBackupRun> RunNowAsync(CancellationToken ct = default)
    {
        try { return await RunCoreAsync(onlyIfDue: false, applyRetryBackoff: false, ct); }
        catch (OperationCanceledException) { return new AutoBackupRun(false, false, null, Loc.Get("Err.Cancelled"), []); }
        catch (Exception ex) { return new AutoBackupRun(false, false, null, UserMessages.Describe(ex), []); }
    }

    private async Task<AutoBackupRun> RunCoreAsync(bool onlyIfDue, bool applyRetryBackoff, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var settings = await GetSettingsAsync(ct);
            if (onlyIfDue && !IsDueNow(settings, applyRetryBackoff, out var reason)) return AutoBackupRun.Skipped(reason);

            string? path = null;
            string? folder = null;
            try
            {
                folder = Path.GetFullPath(settings.Target);
                if (IsInsideDataFolder(folder))
                    throw RegardValidationException.Of("Backup.Error.InsideDataFolder", _location.DataDir);
                Directory.CreateDirectory(folder);

                // one backup at a time per target folder, across processes (the app and "backup auto run")
                using var folderLock = BackupLock.TryAcquire(folder);
                if (folderLock == null) return AutoBackupRun.Skipped(Loc.Get("AutoBackup.Skipped.Busy"));

                // the other process may have finished just before we got the lock
                if (onlyIfDue)
                {
                    settings = await GetSettingsAsync(ct);
                    if (!IsDueNow(settings, applyRetryBackoff, out var again)) return AutoBackupRun.Skipped(again);
                }

                BackupRotation.CleanupTempLeftovers(folder);
                var now = _time.GetLocalNow();
                path = Path.Combine(folder, BackupRotation.UniqueFileName(folder, now));
                await _backup.CreateAsync(path, ct);
                var removed = BackupRotation.Rotate(folder, settings.Keep, protect: path);
                await RecordAsync(now, ok: true, Path.GetFileName(path), ct);
                return new AutoBackupRun(true, true, path, Path.GetFileName(path), removed);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                var message = UserMessages.Describe(ex, folder);
                try { await RecordAsync(_time.GetLocalNow(), ok: false, message, CancellationToken.None); } catch (Exception) { /* the database itself is the problem */ }
                return new AutoBackupRun(true, false, path, message, []);
            }
        }
        finally { _gate.Release(); }
    }

    private bool IsDueNow(AutoBackupSettings settings, bool applyRetryBackoff, out string reason)
    {
        reason = "";
        if (!settings.Enabled) { reason = Loc.Get("AutoBackup.Skipped.Off"); return false; }
        if (!IsDue(settings, _time.GetUtcNow(), applyRetryBackoff)) { reason = Loc.Get("AutoBackup.Skipped.NotDue"); return false; }
        return true;
    }

    private async Task RecordAsync(DateTimeOffset local, bool ok, string message, CancellationToken ct)
    {
        var utc = local.ToUniversalTime();
        _settings.Update(d =>
        {
            d[KeyLastAttempt] = BackupRotation.Invariant(utc);
            if (ok) d[KeyLastRun] = BackupRotation.Invariant(utc);
            d[KeyLastResult] = (ok ? "ok: " : "error: ") + message;
        });
        await Task.CompletedTask;
    }

    private static DateTimeOffset? ParseTime(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;
}
