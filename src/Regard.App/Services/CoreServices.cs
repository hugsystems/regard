using Microsoft.Extensions.DependencyInjection;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Data;
using Regard.Core.Demo;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.Services;

/// <summary>Registers everything of Regard.Core with the app's service collection (one database, singleton services).</summary>
public static class CoreServices
{
    /// <summary>
    /// Opens the database of <paramref name="location"/> (demo: generates the fictional data first; <paramref name="demoReset"/> regenerates it)
    /// and registers the Core services as singletons. View models only talk to these services.
    /// </summary>
    public static IServiceCollection AddRegardCore(this IServiceCollection sc, DataLocation location, bool demoReset = false)
    {
        if (location.IsDemo)
        {
            // Not on the UI thread's sync context: Task.Run keeps the blocking wait deadlock-free.
            // DemoGuard refuses the real data folder and folders with contacts but without the demo flag (DemoGuardException: App shows it and ends).
            Task.Run(() => DemoGuard.EnsureAsync(location, demoReset)).GetAwaiter().GetResult();
        }

        var db = RegardDatabase.Open(location.DataDir);
        // W4: leftovers go at startup: crashed backup snapshots and previous states (.pre-restore-*) older than 30 days
        try { BackupService.CleanupTemp(location.DataDir); BackupService.CleanupPreRestoreFolders(location.DataDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* housekeeping must never stop the app */ }
        sc.AddSingleton(location);
        sc.AddSingleton(db);
        sc.AddSingleton(TimeProvider.System);
        sc.AddSingleton(p => new ContactService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(new ContactSearch(db));
        sc.AddSingleton(p => new ActivityService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new HistoryService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new NoteService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new AttachmentService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(new SavedSearchService(db));
        sc.AddSingleton(new StatusService(db));
        sc.AddSingleton(new LabelService(db));
        sc.AddSingleton(p => new StatisticsService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(new ContactExportService(db));
        sc.AddSingleton(new BackupService(db));
        // W5b: automatic backup (on by default; the demo writes next to its own data folder) and the holiday state of the calendar
        sc.AddSingleton(p => new AutoBackupService(db, location, p.GetRequiredService<BackupService>(), p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(new HolidayService(db));
        // W4: data care (quality report, duplicates, merge) and per-person export
        sc.AddSingleton(p => new Regard.Core.Quality.DataQualityService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new Regard.Core.Quality.ContactMergeService(db, p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new PersonExportService(db, p.GetRequiredService<TimeProvider>()));
        return sc;
    }
}
