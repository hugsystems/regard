namespace Regard.Updates;

public enum UpdateState { NotInstalled, Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

/// <summary>
/// The update flow without any UI: check (automatic at most once per day, or manual), download in the background, apply on restart.
/// The Settings control, the start-up code and the CLI use the same object. Never throws; failures end in <see cref="UpdateState.Failed"/>.
/// </summary>
public sealed class UpdateCoordinator
{
    private readonly IUpdateClient _client;
    private readonly UpdatePreferencesStore _store;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private int _busy;

    public UpdateCoordinator(IUpdateClient client, UpdatePreferencesStore store, TimeProvider? time = null)
    {
        _client = client; _store = store; _time = time ?? TimeProvider.System;
        State = client.IsInstalled ? (client.PendingVersion is null ? UpdateState.Idle : UpdateState.Ready) : UpdateState.NotInstalled;
        if (client.PendingVersion is { } pending) ReadyVersion = pending;
    }

    public UpdateState State { get; private set; }
    public UpdateOffer? Offer { get; private set; }
    /// <summary>Version that is downloaded and installs at the next start.</summary>
    public string? ReadyVersion { get; private set; }
    public int Progress { get; private set; }
    public string? Error { get; private set; }
    public string CurrentVersion => _client.CurrentVersion;
    public bool IsInstalled => _client.IsInstalled;
    public UpdatePreferences Preferences => _store.Load();

    /// <summary>Raised after every state change, on whatever thread did the work. UI code marshals to its dispatcher.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised when an automatic check found an update the user should decide about (release notes, install, remind later, skip). The window shows
    /// the dialog. Not raised for a skipped version, during "Remind me later", or when the update is downloaded silently (<see cref="UpdatePreferences.AutoInstall"/>).
    /// </summary>
    public event Action<UpdateOffer>? PromptRequested;

    public void SetAutoCheck(bool on) { _store.Update(p => p with { AutoCheck = on }); Changed?.Invoke(); }
    public void SetAutoInstall(bool on) { _store.Update(p => p with { AutoInstall = on }); Changed?.Invoke(); }

    /// <summary>"Skip this version" for the offered update. False when there is none or when it is critical (it cannot be skipped).</summary>
    public bool SkipVersion()
    {
        if (Offer is not { Critical: false } offer) return false;
        _store.Update(p => UpdatePolicy.Skip(p, offer));
        Changed?.Invoke();
        return true;
    }

    /// <summary>"Remind me later": the next automatic check stays quiet for 24 hours.</summary>
    public void RemindLater() { _store.Update(p => UpdatePolicy.Remind(p, _time.GetUtcNow())); Changed?.Invoke(); }

    /// <summary>
    /// The check at start (and while Regard runs; it does its work at most once a day). A found update is then either downloaded silently
    /// (automatic install, installs at the next start) or offered to the user through <see cref="PromptRequested"/>.
    /// </summary>
    public async Task RunAutomaticAsync(CancellationToken ct = default)
    {
        if (!_client.IsInstalled || !UpdatePolicy.IsCheckDue(_store.Load(), _time.GetUtcNow())) return;
        await CheckAsync(manual: false, ct);
        if (State != UpdateState.Available || Offer is not { } offer) return;
        var prefs = _store.Load();
        if (!UpdatePolicy.ShouldShow(offer, prefs, _time.GetUtcNow(), manual: false)) return;   // skipped or "remind me later": Settings still shows it
        if (prefs.AutoInstall && !offer.Critical) await DownloadAsync(ct);
        else PromptRequested?.Invoke(offer);
    }

    /// <summary>
    /// Installs the downloaded update when this process has ended and, with <paramref name="restart"/>, starts the new version. The caller ends the
    /// app right after. False when the offer is not downloaded yet.
    /// </summary>
    public bool InstallAfterExit(bool restart)
    {
        if (!_client.IsInstalled || Offer is not { } offer || State != UpdateState.Ready || ReadyVersion != offer.Version) return false;
        try { _client.ApplyAfterExit(offer, restart); return true; }
        catch (Exception ex) { Fail(ex); return false; }
    }

    /// <summary>
    /// For the start of the window: "Regard was updated from X to Y" exactly once after an update (null otherwise). Remembers the running version in updates.json.
    /// </summary>
    public (string From, string To)? TakeUpdatedNotice()
    {
        if (!_client.IsInstalled) return null;
        var current = _client.CurrentVersion;
        var seen = _store.Load().LastSeenVersion;
        if (seen == current) return null;
        _store.Update(p => p with { LastSeenVersion = current });
        return seen is not null && UpdatePolicy.CompareVersions(current, seen) > 0 ? (seen, current) : null;
    }

    /// <summary>"Check for updates": ignores the once-a-day rule.</summary>
    public async Task CheckAsync(bool manual = true, CancellationToken ct = default)
    {
        if (!_client.IsInstalled) { Set(UpdateState.NotInstalled); return; }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            Error = null;
            Set(UpdateState.Checking);
            var offer = await _client.CheckAsync(ct);
            _store.Update(p => p with { LastCheckUtc = _time.GetUtcNow(), LastFoundVersion = offer?.Version });
            Offer = offer;
            if (offer is null) Set(ReadyVersion is null ? UpdateState.UpToDate : UpdateState.Ready);
            else if (ReadyVersion == offer.Version) Set(UpdateState.Ready);
            else Set(UpdateState.Available);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Fail(ex); }
        catch (OperationCanceledException) { Set(UpdateState.Idle); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Downloads the offered update. It is installed when the app starts the next time (or by <see cref="ApplyAndRestart"/>).</summary>
    public async Task DownloadAsync(CancellationToken ct = default)
    {
        if (Offer is not { } offer || State is not (UpdateState.Available or UpdateState.Failed)) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            Error = null; Progress = 0;
            Set(UpdateState.Downloading);
            await _client.DownloadAsync(offer, p => { Progress = p; Changed?.Invoke(); }, ct);
            ReadyVersion = offer.Version;
            Progress = 100;
            Set(UpdateState.Ready);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Fail(ex); }
        catch (OperationCanceledException) { Set(UpdateState.Available); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Installs the downloaded update and starts the new version; this process ends. Returns false when nothing is downloaded.</summary>
    public bool ApplyAndRestart()
    {
        if (!_client.IsInstalled || _client.PendingVersion is null) return false;
        try { _client.ApplyPendingNowAndRestart(); return true; }
        catch (Exception ex) { Fail(ex); return false; }
    }

    /// <summary>
    /// Early in <c>Main</c> of the window program: a downloaded update is installed now (the app starts again in the new version).
    /// Returns true when the process is about to be replaced; the caller ends at once. Never throws.
    /// </summary>
    public static bool TryApplyPendingAtStart(IUpdateClient client, Action<string>? log = null)
    {
        try
        {
            if (!client.IsInstalled || client.PendingVersion is null) return false;
            log?.Invoke($"Installing the downloaded update {client.PendingVersion}.");
            client.ApplyPendingNowAndRestart();
            return true;
        }
        catch (Exception ex) { log?.Invoke("Installing the pending update failed: " + ex.Message); return false; }
    }

    private void Fail(Exception ex)
    {
        Error = ex.Message;
        Set(UpdateState.Failed);
    }

    private void Set(UpdateState state)
    {
        lock (_gate) State = state;
        Changed?.Invoke();
    }
}
