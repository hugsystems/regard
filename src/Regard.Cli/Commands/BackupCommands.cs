using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>backup create|restore|cleanup</c>: one zip with database and attachments.</summary>
internal static partial class BackupCommands
{
    private const string StandardPattern = "regard-backup-{datetime}.zip";

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["backup", "create"],
            "Back up the database and attachments into a zip file. --out may contain {date}, {time} and {datetime} or be a folder (then " + StandardPattern + "); --keep N keeps only the newest N backups with this name",
            "backup create --out <file.zip|folder> [--keep N]", CreateAsync, ["out", "keep"],
            Examples: ["backup create --out D:\\Backups\\regard-{date}.zip", "backup create --out \\\\nas\\regard\\ --keep 14"]);
        yield return new(["backup", "auto"],
            "Show or change the automatic backup (default: on, daily, keep the last 10, folder Documents\\Regard Backups)",
            "backup auto [--enable|--disable] [--target <folder>] [--keep N] [--interval-hours N]", AutoAsync,
            ["target", "keep", "interval-hours"], ["enable", "disable"],
            Examples: ["backup auto", "backup auto --target \\\\nas\\regard --keep 20", "backup auto --disable"]);
        yield return new(["backup", "auto", "status"],
            "State of the automatic backup for monitoring and task scheduling: due, needs attention, last result. Exit 0 = fine, 4 = needs attention (the last attempt failed or the last backup is too old)",
            "backup auto status", AutoStatusAsync,
            Examples: ["backup auto status --json"]);
        yield return new(["backup", "auto", "run"],
            "Run the automatic backup when it is due; with --force right away (into the configured folder, with rotation). A failed run ends with exit 1 and is retried immediately on the next call",
            "backup auto run [--force]", AutoRunAsync, null, ["force"],
            Examples: ["backup auto run", "backup auto run --force"]);
        yield return new(["backup", "restore"], "Restore a backup: only into an empty or new folder or into a Regard data folder; if the data folder already holds data, --overwrite and --yes are required. A folder with foreign files is never touched",
            "backup restore --from <file.zip> [--overwrite --yes]", RestoreAsync, ["from"], ["overwrite"], NeedsDatabase: false,
            Examples: ["--data-dir D:\\New backup restore --from D:\\Backups\\regard.zip"]);
        yield return new(["backup", "cleanup"],
            "Delete earlier data states that a restore left next to the data folder (folders *.pre-restore-*, older than --days, default 30)",
            "backup cleanup [--days N] [--dry-run] --yes", CleanupAsync, ["days"], ["dry-run"], NeedsDatabase: false,
            Examples: ["backup cleanup --dry-run", "backup cleanup --days 7 --yes"]);
    }

    private static async Task<int> AutoAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        if (ctx.Flag("enable") && ctx.Flag("disable")) throw new UsageException(Loc.Get("Cli.Backup.EnableAndDisableDoNot"));
        int? keep = null, hours = null;
        if (ctx.Opt("keep") is { } k) keep = int.TryParse(k, out var kv) ? kv : throw new UsageException(Loc.Get("Cli.Backup.KeepMustBeANumber"));
        if (ctx.Opt("interval-hours") is { } h) hours = int.TryParse(h, out var hv) ? hv : throw new UsageException(Loc.Get("Cli.Backup.IntervalHoursMustBeA"));
        bool? enabled = ctx.Flag("enable") ? true : ctx.Flag("disable") ? false : null;

        var auto = ctx.Svc.AutoBackup;
        IReadOnlyList<BackupTargetWarning> warnings = [];
        if (ctx.Opt("target") is { } target)
        {
            // relative, unreachable, read-only and in-the-data-folder targets are refused here with a German sentence (exit 1)
            var check = BackupTargetCheck.Check(target, ctx.Svc.Location.DataDir);
            if (!check.IsValid) throw check.InsideDataFolder ? new UsageException(check.Error!) : new CliFailure(check.Error!);
            warnings = check.Warnings;
        }
        var changing = enabled != null || ctx.Opt("target") != null || keep != null || hours != null;
        var s = changing ? await auto.UpdateAsync(enabled, ctx.Opt("target"), keep, hours) : await auto.GetSettingsAsync();
        if (!changing) warnings = (await auto.CheckTargetAsync()).Warnings;
        var now = ctx.Time.GetUtcNow();
        var due = AutoBackupService.IsDue(s, now);
        var attention = AutoBackupService.NeedsAttention(s, now);
        if (!ctx.Json) foreach (var w in warnings) ctx.Err.WriteLine(Loc.Get("Cli.Backup.Note") + w.Message);
        return ctx.Emit(new
        {
            enabled = s.Enabled, target = s.Target, keep = s.Keep, intervalHours = s.IntervalHours,
            lastRunUtc = s.LastRunUtc, lastAttemptUtc = s.LastAttemptUtc, lastResult = s.LastResult,
            due, needsAttention = attention, warnings = warnings.Select(w => new { kind = w.Kind, message = w.Message, service = w.Service }),
        }, () => PrintSettings(ctx, s, due, attention));
    }

    private static void PrintSettings(CliContext ctx, AutoBackupSettings s, bool due, bool attention)
    {
        ctx.Line(Loc.Format("Cli.Backup.AutomaticBackup", Loc.Get(s.Enabled ? "Cli.On" : "Cli.Off")));
        ctx.Line(Loc.Format("Cli.Backup.TargetFolder", s.Target));
        ctx.Line(Loc.Format("Cli.Backup.KeepTheLastBackups", s.Keep));
        ctx.Line(Loc.Format("Cli.Backup.IntervalHours", s.IntervalHours));
        ctx.Line(Loc.Get("Cli.Backup.LastBackup") + (s.LastRunUtc is { } at ? CliOutput.DateTime(at.ToLocalTime()) : Loc.Get("Cli.Backup.NoneYet")));
        ctx.Line(Loc.Get("Cli.Backup.LastResult") + (s.LastResultOk switch { true => "ok: " + s.LastResultMessage, false => Loc.Get("Cli.CliEntry.Error") + s.LastResultMessage, _ => "–" }));
        ctx.Line(Loc.Get("Cli.Backup.Due") + Loc.Get(due ? "Cli.Yes" : "Cli.No"));
        if (attention) ctx.Line(Loc.Get("Cli.Backup.AttentionTheBackupNeedsAttention"));
    }

    private static async Task<int> AutoStatusAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var auto = ctx.Svc.AutoBackup;
        var status = await auto.GetStatusAsync();
        var s = status.Settings;
        var target = await auto.CheckTargetAsync();
        var backups = await auto.ListBackupsAsync();
        var code = ctx.Emit(new
        {
            enabled = s.Enabled, target = s.Target, keep = s.Keep, intervalHours = s.IntervalHours,
            lastRunUtc = s.LastRunUtc, lastAttemptUtc = s.LastAttemptUtc, lastResult = s.LastResult,
            due = status.Due, needsAttention = status.NeedsAttention,
            targetError = target.Error, warnings = target.Warnings.Select(w => new { kind = w.Kind, message = w.Message, service = w.Service }),
            backups = backups.Count, newest = backups.Count > 0 ? backups[0].Name : null,
        }, () =>
        {
            PrintSettings(ctx, s, status.Due, status.NeedsAttention);
            ctx.Line(Loc.Format("Cli.Backup.ExistingBackups", backups.Count) + (backups.Count > 0 ? Loc.Format("Cli.Backup.Newest", backups[0].Name) : ""));
            if (target.Error != null) ctx.Line(Loc.Get("Cli.Backup.TargetFolderProblem") + target.Error);
        });
        return status.NeedsAttention ? CliEntry.NeedsAttention : code;
    }

    private static async Task<int> AutoRunAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var auto = ctx.Svc.AutoBackup;
        var run = ctx.Flag("force") ? await auto.RunNowAsync() : await auto.RunIfDueAsync();
        if (!run.Ok)
        {
            // one JSON object (not two), exit 1: a scheduled task and a monitor see the failure
            if (ctx.Json)
            {
                ctx.WriteJson(new { ran = run.Ran, ok = false, path = run.Path, message = run.Message, removed = run.Removed, error = run.Message, exitCode = CliEntry.Failed });
                return CliEntry.Failed;
            }
            throw new CliFailure(Loc.Get("Cli.Backup.AutomaticBackupFailed") + run.Message);
        }
        return ctx.Emit(new { ran = run.Ran, ok = run.Ok, path = run.Path, message = run.Message, removed = run.Removed }, () =>
        {
            if (!run.Ran) { ctx.Line(run.Message ?? Loc.Get("Cli.Backup.NothingToDo")); return; }
            ctx.Line(Loc.Format("Cli.Backup.BackupCreated", run.Path, CliOutput.Bytes(new FileInfo(run.Path!).Length)));
            foreach (var r in run.Removed) ctx.Line(Loc.Format("Cli.Backup.OldBackupDeleted", Path.GetFileName(r)));
        });
    }

    private static async Task<int> CreateAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var now = ctx.Time.GetLocalNow();
        var raw = ctx.Require("out")
            .Replace("{datetime}", now.ToString("yyyy-MM-dd_HHmm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HHmm"), StringComparison.OrdinalIgnoreCase);

        var keep = 0;
        if (ctx.Opt("keep") is { } k && (!int.TryParse(k, out keep) || keep < 1))
            throw new UsageException(Loc.Get("Cli.Backup.KeepMustBeANumber2"));

        // a folder as target: the file gets the standard name
        var path = Path.GetFullPath(raw);
        if (raw.EndsWith('\\') || raw.EndsWith('/') || Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
            BackupRotation.CleanupTempLeftovers(path);
            path = Path.Combine(path, BackupRotation.UniqueFileName(path, now));
        }
        if (keep > 0 && !BackupRotation.IsStandardName(Path.GetFileName(path)))
            throw new UsageException(Loc.Format("Cli.Backup.KeepOnlyRotatesFilesNamed", StandardPattern));

        if (File.Exists(path) && !await ctx.ConfirmAsync(Loc.Format("Cli.Backup.TheFileExistsAndWill", path)))
            return ctx.Emit(new { path, created = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Backup.CreateAsync(path);
        var size = new FileInfo(path).Length;

        // names carry the timestamp: newest = last in time order
        var removed = keep > 0 ? BackupRotation.Rotate(Path.GetDirectoryName(path)!, keep, path).ToList() : new List<string>();
        return ctx.Emit(new { path, bytes = size, created = true, removed },
            () =>
            {
                ctx.Line(Loc.Format("Cli.Backup.BackupCreated", path, CliOutput.Bytes(size)));
                foreach (var r in removed) ctx.Line(Loc.Format("Cli.Backup.OldBackupDeleted", Path.GetFileName(r)));
            });
    }

    private static async Task<int> RestoreAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var zip = Path.GetFullPath(ctx.Require("from"));
        if (!File.Exists(zip)) throw new CliFailure(Loc.Format("Cli.Backup.BackupNotFound", zip));
        var location = DataLocation.Resolve(ctx.Globals.Demo, ctx.Env.GetEnv, null, ctx.Globals.DataDir);
        // somebody else's folder is refused before anything is asked or touched
        if (DataFolderGuard.Inspect(location.DataDir) == DataFolderState.Foreign)
            throw new CliFailure(BackupService.ForeignFolderMessage(Path.GetFullPath(location.DataDir)));
        var overwrite = ctx.Flag("overwrite");
        if (overwrite && !await ctx.ConfirmAsync(Loc.Format("Cli.Backup.TheDataFolderWillBe", location.DataDir)))
            return ctx.Emit(new { restored = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));

        SqliteConnection.ClearAllPools();
        try { await BackupService.RestoreAsync(zip, location.DataDir, overwrite); }
        catch (RestoreRefusedException ex) { throw new CliFailure(ex.CanOverwrite ? ex.Message + Loc.Get("Cli.Backup.ToReplaceItGiveOverwrite") : ex.Message); }
        catch (InvalidDataException ex) { throw new CliFailure(ex.Message); }
        return ctx.Emit(new { restored = true, dataDir = location.DataDir }, () => ctx.Line(Loc.Format("Cli.Backup.BackupRestoredTo", location.DataDir)));
    }

    private static async Task<int> CleanupAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var days = (int)BackupService.DefaultPreRestoreRetention.TotalDays;
        if (ctx.Opt("days") is { } d && (!int.TryParse(d, out days) || days < 0))
            throw new UsageException(Loc.Get("Cli.Backup.DaysMustBeANumber"));
        var location = DataLocation.Resolve(ctx.Globals.Demo, ctx.Env.GetEnv, null, ctx.Globals.DataDir);
        var limit = TimeSpan.FromDays(days);

        var due = BackupService.CleanupPreRestoreFolders(location.DataDir, limit, ctx.Time, dryRun: true);
        var folders = due.Select(f => new { path = f.Path, created = f.Created }).ToList();
        if (due.Count == 0)
            return ctx.Emit(new { folders, removed = 0 }, () => ctx.Line(Loc.Format("Cli.Backup.NoEarlierDataStatesOlder", days)));
        if (ctx.Flag("dry-run"))
            return ctx.Emit(new { folders, removed = 0 }, () =>
            {
                foreach (var f in due) ctx.Line($"{f.Path}  ({CliOutput.Date(f.Created)})");
                ctx.Line(Loc.Format("Cli.Backup.FoldersWouldBeDeletedWithout", due.Count));
            });

        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Backup.PermanentlyDeleteEarlierDataStates", due.Count)))
            return ctx.Emit(new { folders, removed = 0 }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        var removed = BackupService.CleanupPreRestoreFolders(location.DataDir, limit, ctx.Time);
        return ctx.Emit(new { folders, removed = removed.Count }, () => ctx.Line(Loc.Format("Cli.Backup.EarlierDataStatesDeleted", removed.Count)));
    }
}
