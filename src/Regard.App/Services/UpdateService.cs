using Microsoft.UI.Dispatching;
using Regard.App.Helpers;
using Regard.App.Views;
using Regard.Updates;

namespace Regard.App.Services;

/// <summary>
/// The app's one update object: <see cref="UpdateCoordinator"/> (check at most once a day, download in the background, install at the
/// next start) plus the texts for the Settings control. Created on first use; <c>Settings &gt; Updates</c> and the start-up code share it.
/// Not installed with the installer (a build from source, the portable zip, tests): every call is a no-op and the status says so.
/// </summary>
public sealed class UpdateService
{
    private static UpdateService? _current;
    private static readonly object Gate = new();

    /// <summary>The service of this process. The preferences live in the data folder (<c>updates.json</c>), so a run with its own data folder never shares them.</summary>
    public static UpdateService Current
    {
        get { lock (Gate) return _current ??= new UpdateService(UpdateClientFactory.Create(), UpdatePreferencesStore.ForDataDir(App.DataDir.DataDir)); }
    }

    public UpdateService(IUpdateClient client, UpdatePreferencesStore store, TimeProvider? time = null) =>
        Coordinator = new UpdateCoordinator(client, store, time);

    public UpdateCoordinator Coordinator { get; }
    private int _started;

    /// <summary>
    /// Starts the automatic check (a short delay after the start, so the window comes first). Not for screenshot runs (<c>--capture</c>) and runs
    /// with a data folder of their own (<c>REGARD_DATA_DIR</c>, tests). Demo mode is allowed: it only looks for a new version, it never touches data.
    /// </summary>
    public void StartAutomatic(bool capture, TimeSpan? delay = null, MainWindow? window = null)
    {
        if (capture || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Regard.Core.DataLocation.EnvVariable))) return;
        if (!Coordinator.IsInstalled || Interlocked.Exchange(ref _started, 1) == 1) return;
        if (window is not null)
        {
            // An offer the user should decide about opens the dialog; after an update the next start says so once.
            Coordinator.PromptRequested += offer =>
                window.DispatcherQueue.TryEnqueue(async () =>
                {
                    try { await UpdatePrompt.ShowOfferAsync(window, Coordinator, offer); }
                    catch (Exception ex) { App.LogCrash("Update dialog: " + ex); }
                });
            if (Coordinator.TakeUpdatedNotice() is { } updated)
                window.DispatcherQueue.TryEnqueue(async () =>
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(2)); await UpdatePrompt.ShowUpdatedAsync(window, updated.To); }
                    catch (Exception ex) { App.LogCrash("Update notice: " + ex); }
                });
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay ?? TimeSpan.FromSeconds(20));
                // At start, then every hour while Regard stays open: the check itself runs at most once a day (UpdatePolicy.IsCheckDue).
                using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
                do { await Coordinator.RunAutomaticAsync(); }
                while (await timer.WaitForNextTickAsync());
            }
            catch (Exception ex) { App.LogCrash("Automatic update check: " + ex); }
        });
    }

    /// <summary>Runs <paramref name="action"/> on the dispatcher thread of the control that listens to <see cref="UpdateCoordinator.Changed"/>.</summary>
    public static void OnUi(DispatcherQueue queue, Action action)
    {
        if (queue.HasThreadAccess) action(); else queue.TryEnqueue(() => action());
    }

    /// <summary>The one-line status for the Settings control, in the language of the UI.</summary>
    public string StatusText() => Coordinator.State switch
    {
        UpdateState.NotInstalled => L10n.Get("Update.NotInstalled"),
        UpdateState.Idle => L10n.Format("Update.Idle", Coordinator.CurrentVersion),
        UpdateState.Checking => L10n.Get("Update.Checking"),
        UpdateState.UpToDate => L10n.Format("Update.UpToDate", Coordinator.CurrentVersion),
        UpdateState.Available when Coordinator.Offer is { Critical: true } => L10n.Format("Update.AvailableCritical", Coordinator.Offer.Version),
        UpdateState.Available when Coordinator.Offer is { } o && string.Equals(Coordinator.Preferences.SkippedVersion, o.Version, StringComparison.OrdinalIgnoreCase)
            => L10n.Format("Update.AvailableSkipped", o.Version),
        UpdateState.Available => L10n.Format("Update.Available", Coordinator.Offer?.Version ?? ""),
        UpdateState.Downloading => L10n.Format("Update.Downloading", Coordinator.Offer?.Version ?? "", Coordinator.Progress),
        UpdateState.Ready => L10n.Format("Update.Ready", Coordinator.ReadyVersion ?? Coordinator.Offer?.Version ?? ""),
        UpdateState.Failed => L10n.Format("Update.Failed", Coordinator.Error ?? ""),
        _ => "",
    };

    /// <summary>Release notes of the offered version(s) as plain text; empty when there is no offer.</summary>
    public string NotesText() => Coordinator.Offer is not { } offer ? "" : string.Join(Environment.NewLine + Environment.NewLine,
        offer.Notes.Select(n => n.Version + Environment.NewLine + ReleaseNotes.ToPlainText(n.Markdown)));
}
