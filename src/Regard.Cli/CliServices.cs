using Microsoft.Data.Sqlite;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Data;
using Regard.Core.Demo;
using Regard.Core.Quality;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.Cli;

/// <summary>The Core services of one data folder; the CLI handlers only call these.</summary>
public sealed class CliServices : IDisposable
{
    public DataLocation Location { get; }
    public RegardDatabase Db { get; }
    public ContactService Contacts { get; }
    public ContactSearch Search { get; }
    public ActivityService Activities { get; }
    public HistoryService History { get; }
    public NoteService Notes { get; }
    public AttachmentService Attachments { get; }
    public SavedSearchService Saved { get; }
    public StatusService Statuses { get; }
    public LabelService Labels { get; }
    public StatisticsService Stats { get; }
    public ContactExportService Export { get; }
    public BackupService Backup { get; }
    public AutoBackupService AutoBackup { get; }
    public DataQualityService Quality { get; }
    public ContactMergeService Merge { get; }

    private CliServices(DataLocation location, RegardDatabase db, TimeProvider time)
    {
        Location = location;
        Db = db;
        Contacts = new ContactService(db, time);
        Search = new ContactSearch(db);
        Activities = new ActivityService(db, time);
        History = new HistoryService(db, time);
        Notes = new NoteService(db, time);
        Attachments = new AttachmentService(db, time);
        Saved = new SavedSearchService(db);
        Statuses = new StatusService(db);
        Labels = new LabelService(db);
        Stats = new StatisticsService(db, time);
        Export = new ContactExportService(db);
        Backup = new BackupService(db);
        AutoBackup = new AutoBackupService(db, location, Backup, time);
        Quality = new DataQualityService(db, time);
        Merge = new ContactMergeService(db, time);
    }

    /// <summary>Opens (and migrates) the database; in demo mode fictional data is generated on first use.</summary>
    public static async Task<CliServices> OpenAsync(DataLocation location, TimeProvider time, CancellationToken ct = default)
    {
        // DemoGuardException (real folder, contacts without demo flag) ends the run with exit code 1 and its message.
        if (location.IsDemo) await DemoGuard.EnsureAsync(location, reset: false, time, ct: ct);
        var db = RegardDatabase.Open(location.DataDir);
        return new CliServices(location, db, time);
    }

    /// <summary>Releases pooled SQLite connections so that a temp folder can be deleted or a restore can replace the file.</summary>
    public void Dispose() => SqliteConnection.ClearAllPools();
}
