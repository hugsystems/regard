using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Regard.Updates;

/// <summary>The part of Velopack the app and the CLI use. A seam so tests and the demo never reach for the network.</summary>
public interface IUpdateClient
{
    /// <summary>False when the app does not run from a Velopack install (development build, portable zip): there is nothing to update.</summary>
    bool IsInstalled { get; }
    string CurrentVersion { get; }
    Task<UpdateOffer?> CheckAsync(CancellationToken ct);
    Task DownloadAsync(UpdateOffer offer, Action<int> progress, CancellationToken ct);
    /// <summary>Version of an update that is downloaded and waits for the next restart, or null.</summary>
    string? PendingVersion { get; }
    /// <summary>Starts the update after this process exits. <paramref name="restart"/>: start the app again afterwards.</summary>
    void ApplyAfterExit(UpdateOffer offer, bool restart);
    /// <summary>Installs the update that waits for a restart and starts the new version. The process ends.</summary>
    void ApplyPendingNowAndRestart();
}

public sealed class VelopackUpdateClient : IUpdateClient
{
    public const string RepositoryUrl = "https://github.com/hugsystems/regard";
    /// <summary>
    /// A folder or http(s) URL that holds a Velopack feed (releases.win.json + packages). Replaces the GitHub feed.
    /// For local release tests only (tools\local-release-test.ps1); the installed app never sets it by itself.
    /// </summary>
    public const string SourceEnvironmentVariable = "REGARD_UPDATE_SOURCE";

    private readonly UpdateManager _manager;
    private readonly RecordingSource _source;

    public VelopackUpdateClient() : this(CreateSource(Environment.GetEnvironmentVariable)) { }

    public VelopackUpdateClient(IUpdateSource source, IVelopackLocator? locator = null)
    {
        // The console program (Regard.com) never ran Regard.exe's start-up code, so Velopack does not know the install yet. This sets the
        // locator without applying anything (there are no hook arguments in a command line).
        if (locator is null && !VelopackLocator.IsCurrentSet) VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        _source = new RecordingSource(source);
        _manager = new UpdateManager(_source, null, locator);
    }

    /// <summary>The feed: <c>REGARD_UPDATE_SOURCE</c> (folder or URL) when set, else the GitHub releases of <see cref="RepositoryUrl"/>.</summary>
    public static IUpdateSource CreateSource(Func<string, string?> getEnv)
    {
        var custom = getEnv(SourceEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(custom)) return new GithubSource(RepositoryUrl, null, false);
        return Uri.TryCreate(custom, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? new SimpleWebSource(custom)
            : new SimpleFileSource(new DirectoryInfo(custom));
    }

    public bool IsInstalled => _manager.IsInstalled;
    public string CurrentVersion => _manager.CurrentVersion?.ToString() ?? "0.0.0";
    public string? PendingVersion => _manager.UpdatePendingRestart?.Version.ToString();

    public async Task<UpdateOffer?> CheckAsync(CancellationToken ct)
    {
        var info = await _manager.CheckForUpdatesAsync();
        if (info is null) return null;
        var target = info.TargetFullRelease;
        var current = CurrentVersion;
        // Notes of every version between the installed one and the new one, newest first. The feed the check just read has them all.
        var notes = (_source.LastFeed?.Assets ?? [])
            .Where(a => a.Type == VelopackAssetType.Full
                        && UpdatePolicy.CompareVersions(a.Version.ToString(), current) > 0
                        && UpdatePolicy.CompareVersions(a.Version.ToString(), target.Version.ToString()) <= 0)
            .OrderByDescending(a => a.Version.ToString(), Comparer<string>.Create(UpdatePolicy.CompareVersions))
            .Select(a => new ReleaseNote(a.Version.ToString(), a.NotesMarkdown ?? ""))
            .ToList();
        if (notes.Count == 0) notes.Add(new ReleaseNote(target.Version.ToString(), target.NotesMarkdown ?? ""));
        return new UpdateOffer(current, target.Version.ToString(), notes, notes.Any(n => ReleaseNotes.IsCritical(n.Markdown)), info);
    }

    public Task DownloadAsync(UpdateOffer offer, Action<int> progress, CancellationToken ct) =>
        _manager.DownloadUpdatesAsync((UpdateInfo)offer.Handle, progress, ct);

    public void ApplyAfterExit(UpdateOffer offer, bool restart) =>
        _manager.WaitExitThenApplyUpdates(((UpdateInfo)offer.Handle).TargetFullRelease, silent: true, restart: restart);

    public void ApplyPendingNowAndRestart()
    {
        if (_manager.UpdatePendingRestart is { } pending) _manager.ApplyUpdatesAndRestart(pending);
    }

    /// <summary>Passes everything through and keeps the last feed, so the notes of the versions in between need no second request.</summary>
    private sealed class RecordingSource(IUpdateSource inner) : IUpdateSource
    {
        public VelopackAssetFeed? LastFeed { get; private set; }

        public async Task<VelopackAssetFeed> GetReleaseFeed(Velopack.Logging.IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
            => LastFeed = await inner.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);

        public Task DownloadReleaseEntry(Velopack.Logging.IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
            => inner.DownloadReleaseEntry(logger, releaseEntry, localFile, progress, cancelToken);
    }
}

/// <summary>Creates the update client. A test can set <see cref="Override"/> so no command ever reaches the network.</summary>
public static class UpdateClientFactory
{
    public static Func<IUpdateClient>? Override { get; set; }

    public static IUpdateClient Create() => Override?.Invoke() ?? new VelopackUpdateClient();
}
