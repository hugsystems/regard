using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Regard.App.Helpers;
using Regard.App.Services;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Data;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    public static MainWindow? MainWindow { get; private set; }

    /// <summary>Parsed command line: --demo, --demo-reset, --page.</summary>
    public static StartArguments StartArgs { get; private set; } = StartArguments.Empty;

    /// <summary>Where the data lives (real or demo), resolved once from the command line and REGARD_DATA_DIR.</summary>
    public static DataLocation DataDir => _dataDir ??= DataLocation.Resolve(StartArgs.Demo);
    private static DataLocation? _dataDir;

    public static T GetService<T>() where T : notnull => Services.GetRequiredService<T>();

    /// <summary>File of the app's own memory in the data folder (first-start hint, language).</summary>
    public const string UiPrefsFile = "ui-settings.json";

    /// <summary>The language of this run: <c>--lang</c>, then the environment variable REGARD_LANG, then the setting, else the Windows display language.</summary>
    private static string ChooseLanguage(string? stored) =>
        Regard.Localization.UiLanguage.Choose(StartArgs.Lang, Environment.GetEnvironmentVariable("REGARD_LANG"), stored);

    /// <summary>
    /// Sets the language of the process: the texts of Core, the CLI texts and <see cref="L10n"/> (through <c>Loc</c>) and the MRT Core language
    /// that resolves <c>x:Uid</c> in XAML. The language of XAML is fixed when a view is created, so a change in the settings needs a restart.
    /// </summary>
    public static void ApplyLanguage(string? setting)
    {
        L10n.Apply(setting);
        try { Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = L10n.IsGerman ? "de-DE" : "en-US"; }
        catch (Exception ex) { LogCrash("The UI language override failed: " + ex.Message); }
    }

    public App()
    {
        StartArgs = StartArguments.Parse(Environment.GetCommandLineArgs().Skip(1));
        // Language first: before any window, XAML text or view model text exists. The dialogs of the data folder check below already need it,
        // so it is applied twice: without the stored setting (command line, REGARD_LANG, Windows), and again once the data folder is known.
        ApplyLanguage(ChooseLanguage(null));
        InitializeComponent();
        UnhandledException += (_, e) => LogCrash(e.Exception.ToString());

        ResolveDataFolderOrExit();
        ApplyLanguage(ChooseLanguage(UiPrefs.ReadLanguage(Path.Combine(DataDir.DataDir, UiPrefsFile))));
        var sc = new ServiceCollection();
        try { sc.AddRegardCore(DataDir, StartArgs.DemoReset); }
        catch (DemoGuardException ex)
        {
            // --demo on a folder that is not a demo folder: say why and end before anything of the data is touched.
            StartupError.Show(Regard.Core.UserMessages.Describe(ex));
            Environment.Exit(1);
        }
        sc.AddSingleton(p => new ContactsViewModel(p.GetRequiredService<ContactSearch>(), p.GetRequiredService<ContactService>(),
            p.GetRequiredService<StatusService>(), p.GetRequiredService<SavedSearchService>(), p.GetRequiredService<ContactExportService>()));
        sc.AddTransient(p => new NotesViewModel(p.GetRequiredService<NoteService>()));
        // W2 P-B registrations
        sc.AddSingleton(p => new ContactFileService(p.GetRequiredService<RegardDatabase>()));
        sc.AddSingleton(p => new CalendarViewModel(p.GetRequiredService<ActivityService>(), p.GetRequiredService<ContactFileService>(), p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<HolidayService>()));
        sc.AddSingleton(p => new TasksViewModel(p.GetRequiredService<ActivityService>(), p.GetRequiredService<ContactFileService>()));
        sc.AddTransient(p => new ActivityEditorViewModel(p.GetRequiredService<ActivityService>(), p.GetRequiredService<AttachmentService>(),
            p.GetRequiredService<ContactSearch>(), p.GetRequiredService<ContactFileService>(), p.GetRequiredService<TimeProvider>()));
        sc.AddTransient(p => new ActivityCompleteViewModel(p.GetRequiredService<ActivityService>()));
        sc.AddTransient(p => new HistoryTabViewModel(p.GetRequiredService<HistoryService>(), p.GetRequiredService<AttachmentService>()));
        sc.AddTransient(p => new HistoryEntryEditorViewModel(p.GetRequiredService<HistoryService>(), p.GetRequiredService<AttachmentService>(), p.GetRequiredService<TimeProvider>()));
        sc.AddTransient(p => new ActivityTabViewModel(p.GetRequiredService<ActivityService>(), p.GetRequiredService<ContactFileService>()));
        sc.AddTransient(p => new ContactFilesViewModel(p.GetRequiredService<ContactFileService>(), p.GetRequiredService<AttachmentService>()));
        // end W2 P-B registrations
        // W5: Datenpflege (quality report, duplicates, merge)
        sc.AddTransient(p => new QualityViewModel(p.GetRequiredService<Regard.Core.Quality.DataQualityService>(), p.GetRequiredService<ContactFileService>()));
        sc.AddTransient(p => new MergeViewModel(p.GetRequiredService<Regard.Core.Quality.ContactMergeService>()));
        // W5: quick call dialog (PersonExportService is registered by AddRegardCore)
        sc.AddTransient(p => new QuickCallViewModel(p.GetRequiredService<HistoryService>(), p.GetRequiredService<TimeProvider>()));
        // W5: the app's own memory (last backup, first-start hint) and the info bars built on it
        sc.AddSingleton(new UiPrefs(Path.Combine(DataDir.DataDir, UiPrefsFile)));
        sc.AddSingleton(p => new AppNoticesViewModel(p.GetRequiredService<UiPrefs>(), DataDir.DataDir, p.GetRequiredService<AutoBackupService>(), p.GetRequiredService<TimeProvider>()));
        sc.AddSingleton(p => new SettingsViewModel(DataDir, p.GetRequiredService<BackupService>(), p.GetRequiredService<AutoBackupService>(),
            p.GetRequiredService<HolidayService>(), null, p.GetRequiredService<TimeProvider>(), p.GetRequiredService<UiPrefs>()));
        sc.AddSingleton(p => new AutoBackupScheduler(p.GetRequiredService<AutoBackupService>()));
        sc.AddSingleton(p => new SettingsStatusViewModel(p.GetRequiredService<StatusService>()));
        sc.AddSingleton(p => new SettingsLabelsViewModel(p.GetRequiredService<Regard.Core.Services.LabelService>()));
        Services = sc.BuildServiceProvider();
    }

    /// <summary>
    /// A data folder that was chosen on purpose (REGARD_DATA_DIR) must already hold Regard data; otherwise the app would silently start with an empty
    /// database after a typo. Instead it says so and asks: create a new folder there, or quit. The default folder is created on the first start.
    /// </summary>
    private static void ResolveDataFolderOrExit()
    {
        var check = DataFolderGuard.Check(StartArgs.Demo, create: false);
        if (!check.IsOk)
        {
            if (!check.CanCreate || !StartupError.AskCreateDataFolder(check.Problem!))
            {
                if (!check.CanCreate) StartupError.Show(check.Problem!);
                Environment.Exit(1);
            }
            check = DataFolderGuard.Check(StartArgs.Demo, create: true);
            if (!check.IsOk) { StartupError.Show(check.Problem!); Environment.Exit(1); }
        }
        _dataDir = check.Location;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            MainWindow = new MainWindow();
            MainWindow.Activate();
            StartAutoBackup(MainWindow);
            Regard.App.Services.UpdateService.Current.StartAutomatic(capture: StartArgs.Capture is { Length: > 0 }, window: MainWindow);   // daily update check; asks, or downloads in the background (automatic install)
        }
        catch (Exception ex)
        {
            LogCrash("Start failed: " + ex);
            throw;
        }
    }

    /// <summary>
    /// The automatic backup: about a minute after the start, then every hour, once more at a clean shutdown (bounded to a few seconds).
    /// No dialog, no question. Screenshot runs (<c>--capture</c>) never write backups.
    /// </summary>
    private static void StartAutoBackup(MainWindow window)
    {
        if (StartArgs.Capture is { Length: > 0 }) return;
        var scheduler = GetService<AutoBackupScheduler>();
        scheduler.Checked += _ => window.DispatcherQueue.TryEnqueue(window.RefreshBackupNotice);
        scheduler.Start();
        window.Closed += (_, _) =>
        {
            // The window is gone: a short blocking wait (on a pool thread, so the UI thread cannot deadlock) is invisible to the user.
            try { Task.Run(() => scheduler.RunAtShutdownAsync()).Wait(TimeSpan.FromSeconds(AutoBackupScheduler.DefaultShutdownLimit.TotalSeconds + 2)); }
            catch (Exception ex) { LogCrash("Backup at shutdown: " + ex); }
        };
    }

    /// <summary>A second start handed over to this instance (see Program.Main): bring the window to the front. May be called on any thread.</summary>
    public static void OnRedirectedActivation()
    {
        var window = MainWindow;
        window?.DispatcherQueue.TryEnqueue(window.ShowAndActivate);
    }

    public static void LogCrash(string text)
    {
        try
        {
            var dir = DataDir.LogsDir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        }
        catch { /* logging must never crash the app */ }
    }
}
