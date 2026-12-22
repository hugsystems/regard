using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Data;
using Regard.Core.Demo;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>Core services on a fresh temp data folder (optionally filled with the fictional demo data). Never touches real data.</summary>
public sealed class ContactTestEnv : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "regard-app-tests-" + Guid.NewGuid().ToString("N"));
    public RegardDatabase Db { get; private set; } = null!;
    public ContactService Contacts { get; private set; } = null!;
    public ContactSearch Search { get; private set; } = null!;
    public StatusService Statuses { get; private set; } = null!;
    public SavedSearchService Saved { get; private set; } = null!;
    public ContactExportService Export { get; private set; } = null!;
    public NoteService Notes { get; private set; } = null!;
    public BackupService Backup { get; private set; } = null!;
    public AutoBackupService Auto { get; private set; } = null!;
    public HolidayService Holidays { get; private set; } = null!;

    /// <summary>The default target of <see cref="Auto"/>: next to the data folder, never the real Documents folder.</summary>
    public string AutoTarget => Dir + "-out" + Path.DirectorySeparatorChar + "auto";

    public SettingsViewModel NewSettings(DataLocation? location = null, string? version = null, TimeProvider? time = null) =>
        new(location ?? DataLocation.FromDirectory(Dir), Backup, Auto, Holidays, version, time);

    public static async Task<ContactTestEnv> CreateAsync(bool demo = true)
    {
        var env = new ContactTestEnv();
        if (demo) await DemoDataGenerator.EnsureDemoDataAsync(env.Dir, reset: false);
        env.Db = RegardDatabase.Open(env.Dir);
        env.Contacts = new ContactService(env.Db);
        env.Search = new ContactSearch(env.Db);
        env.Statuses = new StatusService(env.Db);
        env.Saved = new SavedSearchService(env.Db);
        env.Export = new ContactExportService(env.Db);
        env.Notes = new NoteService(env.Db);
        env.Backup = new BackupService(env.Db);
        env.Auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, defaultTarget: env.AutoTarget);
        env.Holidays = new HolidayService(env.Db);
        return env;
    }

    /// <summary>A view model with a short debounce so that the tests do not wait long.</summary>
    public ContactsViewModel NewViewModel() =>
        new(Search, Contacts, Statuses, Saved, Export, debounce: TimeSpan.FromMilliseconds(10));

    public string TempFile(string name)
    {
        Directory.CreateDirectory(Dir);
        return Path.Combine(Dir, name);
    }

    /// <summary>A file path outside the data folder (a backup inside the data folder is refused).</summary>
    public string OutFile(string name)
    {
        Directory.CreateDirectory(Dir + "-out");
        return Path.Combine(Dir + "-out", name);
    }

    public void Dispose()
    {
        var parent = Path.GetDirectoryName(Dir)!;
        var siblings = Directory.EnumerateDirectories(parent, Path.GetFileName(Dir) + ".pre-restore-*").Append(Dir + "-out").Append(Dir);
        foreach (var dir in siblings)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (IOException) { /* a temp folder that stays behind is harmless */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Waits until the condition holds (the debounced search runs on the thread pool).</summary>
    public static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Condition not reached.");
            await Task.Delay(10);
        }
    }
}
