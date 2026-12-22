using Regard.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Regard.Updates.Tests;

internal sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class FakeClient : IUpdateClient
{
    public bool IsInstalled { get; set; } = true;
    public string CurrentVersion { get; set; } = "1.0.0";
    public string? PendingVersion { get; set; }
    public UpdateOffer? Offer { get; set; }
    public Exception? CheckError { get; set; }
    public Exception? DownloadError { get; set; }
    public int Checks, Downloads, Applied;

    public Task<UpdateOffer?> CheckAsync(CancellationToken ct)
    {
        Checks++;
        if (CheckError != null) throw CheckError;
        return Task.FromResult(Offer);
    }

    public Task DownloadAsync(UpdateOffer offer, Action<int> progress, CancellationToken ct)
    {
        Downloads++;
        if (DownloadError != null) throw DownloadError;
        progress(50); progress(100);
        PendingVersion = offer.Version;
        return Task.CompletedTask;
    }

    public bool LastRestart;
    public void ApplyAfterExit(UpdateOffer offer, bool restart) { Applied++; LastRestart = restart; }
    public void ApplyPendingNowAndRestart() => Applied++;

    public static UpdateOffer MakeOffer(string version = "1.0.1") =>
        new("1.0.0", version, [new ReleaseNote(version, "- fixes")], false, new object());
}

public sealed class UpdateLogicTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "regard-upd-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeClient _client = new();

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private UpdatePreferencesStore Store() => UpdatePreferencesStore.ForDataDir(_dir);
    private UpdateCoordinator Coordinator() => new(_client, Store(), _clock);

    [Fact]
    public void Preferences_round_trip_and_a_broken_file_gives_defaults()
    {
        var store = Store();
        Assert.True(store.Load().AutoCheck);
        store.Update(p => p with { AutoCheck = false, LastFoundVersion = "1.2.3" });
        Assert.False(Store().Load().AutoCheck);
        Assert.Equal("1.2.3", Store().Load().LastFoundVersion);
        File.WriteAllText(Path.Combine(_dir, "updates.json"), "{ not json");
        Assert.True(Store().Load().AutoCheck);
    }

    [Fact]
    public void Check_is_due_at_most_once_per_day()
    {
        var now = _clock.Now;
        Assert.True(UpdatePolicy.IsCheckDue(new UpdatePreferences(), now));
        Assert.False(UpdatePolicy.IsCheckDue(new UpdatePreferences { LastCheckUtc = now.AddHours(-23) }, now));
        Assert.True(UpdatePolicy.IsCheckDue(new UpdatePreferences { LastCheckUtc = now.AddHours(-24) }, now));
        Assert.True(UpdatePolicy.IsCheckDue(new UpdatePreferences { LastCheckUtc = now.AddDays(3) }, now));   // clock went back
        Assert.False(UpdatePolicy.IsCheckDue(new UpdatePreferences { AutoCheck = false }, now));
    }

    [Theory]
    [InlineData("1.0.10", "1.0.9", 1)]
    [InlineData("1.0.0", "1.0.0-beta", 0)]
    [InlineData("0.9.0", "1.0.0", -1)]
    public void Versions_compare_numerically(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(UpdatePolicy.CompareVersions(a, b)));

    [Fact]
    public async Task Automatic_run_checks_once_a_day_and_downloads_in_the_background()
    {
        Store().Update(p => p with { AutoInstall = true });
        _client.Offer = FakeClient.MakeOffer();
        var c = Coordinator();

        await c.RunAutomaticAsync();
        Assert.Equal(UpdateState.Ready, c.State);
        Assert.Equal("1.0.1", c.ReadyVersion);
        Assert.Equal((1, 1), (_client.Checks, _client.Downloads));
        Assert.Equal(_clock.Now, Store().Load().LastCheckUtc);

        await Coordinator().RunAutomaticAsync();            // the same day: no second request
        Assert.Equal(1, _client.Checks);
        _clock.Now = _clock.Now.AddHours(25);
        await Coordinator().RunAutomaticAsync();            // a day later: asks again
        Assert.Equal(2, _client.Checks);
    }

    // ---- the choices of the user: prompt, remind later, skip, critical ----------------------------------------------------------------

    private static UpdateOffer Critical(string version = "1.0.1") =>
        new("1.0.0", version, [new ReleaseNote(version, "<!-- regard:critical -->\n- security fix")], true, new object());

    [Fact]
    public void Policy_decides_when_an_automatic_check_may_bother_the_user()
    {
        var now = _clock.Now;
        var offer = FakeClient.MakeOffer("1.0.1");
        Assert.True(UpdatePolicy.ShouldShow(offer, new UpdatePreferences(), now, manual: false));
        // "Skip this version" holds for that version only ...
        var skipped = new UpdatePreferences { SkippedVersion = "1.0.1" };
        Assert.False(UpdatePolicy.ShouldShow(offer, skipped, now, manual: false));
        Assert.True(UpdatePolicy.ShouldShow(FakeClient.MakeOffer("1.0.2"), skipped, now, manual: false));
        Assert.True(UpdatePolicy.ShouldShow(offer, skipped, now, manual: true));                        // a manual check always shows it
        Assert.True(UpdatePolicy.ShouldShow(Critical(), skipped, now, manual: false));                  // ... and never for a critical release
        // "Remind me later" holds for 24 hours.
        var later = UpdatePolicy.Remind(new UpdatePreferences(), now);
        Assert.Equal(now.AddHours(24), later.RemindAfter);
        Assert.False(UpdatePolicy.ShouldShow(offer, later, now.AddHours(23), manual: false));
        Assert.True(UpdatePolicy.ShouldShow(offer, later, now.AddHours(24), manual: false));
        Assert.True(UpdatePolicy.ShouldShow(offer, later, now.AddHours(1), manual: true));
    }

    [Fact]
    public void Skipping_remembers_the_version_but_a_critical_release_cannot_be_skipped()
    {
        var remembered = UpdatePolicy.Skip(new UpdatePreferences { RemindAfter = _clock.Now.AddHours(5) }, FakeClient.MakeOffer("1.0.1"));
        Assert.Equal("1.0.1", remembered.SkippedVersion);
        Assert.Null(remembered.RemindAfter);
        Assert.Null(UpdatePolicy.Skip(new UpdatePreferences(), Critical()).SkippedVersion);
    }

    [Fact]
    public void Preferences_keep_the_new_choices_and_old_files_still_load()
    {
        Store().Update(p => p with { AutoInstall = true, SkippedVersion = "1.2.3", RemindAfter = _clock.Now, LastSeenVersion = "1.0.0" });
        var back = Store().Load();
        Assert.True(back.AutoInstall);
        Assert.Equal("1.2.3", back.SkippedVersion);
        Assert.Equal("1.0.0", back.LastSeenVersion);
        Assert.Equal(_clock.Now, back.RemindAfter);
        File.WriteAllText(Path.Combine(_dir, "updates.json"), "{ \"autoCheck\": false, \"lastFoundVersion\": \"1.0.1\" }");   // written by 1.0.1
        var old = Store().Load();
        Assert.False(old.AutoCheck);
        Assert.False(old.AutoInstall);
    }

    [Fact]
    public async Task By_default_an_automatic_find_asks_the_user_and_downloads_nothing()
    {
        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var c = Coordinator();
        var asked = new List<string>();
        c.PromptRequested += o => asked.Add(o.Version);

        await c.RunAutomaticAsync();

        Assert.Equal(["1.0.1"], asked);
        Assert.Equal(UpdateState.Available, c.State);
        Assert.Equal(0, _client.Downloads);
    }

    [Fact]
    public async Task With_automatic_install_the_download_is_silent_unless_the_release_is_critical()
    {
        Store().Update(p => p with { AutoInstall = true });
        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var asked = 0;
        var c = Coordinator();
        c.PromptRequested += _ => asked++;
        await c.RunAutomaticAsync();
        Assert.Equal((0, 1, UpdateState.Ready), (asked, _client.Downloads, c.State));

        _clock.Now = _clock.Now.AddDays(2);
        _client.PendingVersion = null;
        _client.Offer = Critical("1.0.2");
        var critical = Coordinator();
        critical.PromptRequested += _ => asked++;
        await critical.RunAutomaticAsync();
        Assert.Equal((1, 1, UpdateState.Available), (asked, _client.Downloads, critical.State));   // a critical release is always shown, never installed behind the back
    }

    [Fact]
    public async Task A_skipped_version_stays_quiet_and_a_newer_one_asks_again()
    {
        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var c = Coordinator();
        await c.CheckAsync(manual: true);
        Assert.True(c.SkipVersion());
        Assert.Equal("1.0.1", Store().Load().SkippedVersion);

        var asked = new List<string>();
        _clock.Now = _clock.Now.AddDays(1);
        var next = Coordinator();
        next.PromptRequested += o => asked.Add(o.Version);
        await next.RunAutomaticAsync();
        Assert.Empty(asked);
        Assert.Equal(UpdateState.Available, next.State);   // Settings still shows it

        _clock.Now = _clock.Now.AddDays(1);
        _client.Offer = FakeClient.MakeOffer("1.0.2");
        var newer = Coordinator();
        newer.PromptRequested += o => asked.Add(o.Version);
        await newer.RunAutomaticAsync();
        Assert.Equal(["1.0.2"], asked);
    }

    [Fact]
    public async Task Remind_me_later_waits_24_hours_and_a_critical_release_cannot_be_skipped()
    {
        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var c = Coordinator();
        await c.RunAutomaticAsync();
        c.RemindLater();

        var asked = 0;
        _clock.Now = _clock.Now.AddHours(25);          // the daily check is due again, the reminder time has passed
        var again = Coordinator();
        again.PromptRequested += _ => asked++;
        await again.RunAutomaticAsync();
        Assert.Equal(1, asked);

        _client.Offer = Critical("1.0.2");
        var crit = Coordinator();
        await crit.CheckAsync(manual: true);
        Assert.False(crit.SkipVersion());
        Assert.Null(Store().Load().SkippedVersion);
    }

    [Fact]
    public async Task Install_on_exit_needs_a_downloaded_update_and_then_hands_over_to_the_updater()
    {
        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var c = Coordinator();
        await c.CheckAsync();
        Assert.False(c.InstallAfterExit(restart: true));      // nothing downloaded yet
        Assert.Equal(0, _client.Applied);

        await c.DownloadAsync();
        Assert.True(c.InstallAfterExit(restart: true));
        Assert.Equal((1, true), (_client.Applied, _client.LastRestart));
    }

    [Fact]
    public void After_an_update_the_next_start_says_so_once()
    {
        var c = Coordinator();
        Assert.Null(c.TakeUpdatedNotice());                   // first run: nothing to report
        _client.CurrentVersion = "1.0.1";
        var after = Coordinator();
        Assert.Equal(("1.0.0", "1.0.1"), after.TakeUpdatedNotice());
        Assert.Null(Coordinator().TakeUpdatedNotice());       // only once
        _client.CurrentVersion = "1.0.0";                     // a downgrade is not an update
        Assert.Null(Coordinator().TakeUpdatedNotice());
        _client.IsInstalled = false;
        Assert.Null(Coordinator().TakeUpdatedNotice());
    }

    [Fact]
    public async Task Automatic_run_does_nothing_when_switched_off_or_not_installed()
    {
        Store().Update(p => p with { AutoCheck = false });
        await Coordinator().RunAutomaticAsync();
        Assert.Equal(0, _client.Checks);

        Store().Update(p => p with { AutoCheck = true });
        _client.IsInstalled = false;
        var c = Coordinator();
        await c.RunAutomaticAsync();
        await c.CheckAsync();
        Assert.Equal(UpdateState.NotInstalled, c.State);
        Assert.Equal(0, _client.Checks);
    }

    [Fact]
    public async Task Manual_check_ignores_the_daily_rule_and_reports_up_to_date()
    {
        var c = Coordinator();
        await c.CheckAsync();
        await c.CheckAsync();
        Assert.Equal(2, _client.Checks);
        Assert.Equal(UpdateState.UpToDate, c.State);
        Assert.Null(c.Offer);
    }

    [Fact]
    public async Task Manual_check_offers_and_download_makes_it_ready_for_the_restart()
    {
        _client.Offer = FakeClient.MakeOffer("1.1.0");
        var c = Coordinator();
        var states = new List<UpdateState>();
        c.Changed += () => states.Add(c.State);

        await c.CheckAsync();
        Assert.Equal(UpdateState.Available, c.State);
        Assert.Equal("1.1.0", c.Offer!.Version);
        await c.DownloadAsync();
        Assert.Equal(UpdateState.Ready, c.State);
        Assert.Equal(100, c.Progress);
        Assert.Contains(UpdateState.Downloading, states);
        Assert.True(c.ApplyAndRestart());
        Assert.Equal(1, _client.Applied);
    }

    [Fact]
    public async Task Failures_end_in_the_failed_state_and_a_download_can_be_retried()
    {
        _client.CheckError = new HttpRequestException("offline");
        var c = Coordinator();
        await c.CheckAsync();
        Assert.Equal(UpdateState.Failed, c.State);
        Assert.Equal("offline", c.Error);
        Assert.Null(Store().Load().LastCheckUtc);           // a failed check does not count: the next start asks again

        _client.CheckError = null;
        _client.Offer = FakeClient.MakeOffer();
        _client.DownloadError = new IOException("disk full");
        await c.CheckAsync();
        await c.DownloadAsync();
        Assert.Equal(UpdateState.Failed, c.State);
        _client.DownloadError = null;
        await c.DownloadAsync();
        Assert.Equal(UpdateState.Ready, c.State);
    }

    [Fact]
    public void A_downloaded_update_is_ready_at_the_next_start_and_applied_early()
    {
        _client.PendingVersion = "1.0.1";
        Assert.Equal(UpdateState.Ready, Coordinator().State);
        Assert.True(UpdateCoordinator.TryApplyPendingAtStart(_client));
        Assert.Equal(1, _client.Applied);

        var none = new FakeClient();
        Assert.False(UpdateCoordinator.TryApplyPendingAtStart(none));
        Assert.False(UpdateCoordinator.TryApplyPendingAtStart(new FakeClient { PendingVersion = "2.0.0", IsInstalled = false }));
    }

    [Fact]
    public void Release_notes_become_plain_text_and_the_critical_marker_is_found()
    {
        var md = "<!-- regard:critical -->\n## Regard 1.0.1\n\n- **Fix** the [thing](https://example.org/x)\n- second";
        Assert.True(ReleaseNotes.IsCritical(md));
        Assert.Equal("Regard 1.0.1" + Environment.NewLine + "- Fix the thing" + Environment.NewLine + "- second", ReleaseNotes.ToPlainText(md));
        Assert.False(ReleaseNotes.IsCritical("plain"));
    }

    [Fact]
    public void The_feed_source_comes_from_the_environment_or_defaults_to_github()
    {
        Assert.IsType<GithubSource>(VelopackUpdateClient.CreateSource(_ => null));
        Assert.IsType<SimpleFileSource>(VelopackUpdateClient.CreateSource(_ => _dir));
        Assert.IsType<SimpleWebSource>(VelopackUpdateClient.CreateSource(_ => "https://example.org/feed"));
    }

    /// <summary>The real Velopack client against a feed that offers 1.0.1 while 1.0.0 is "installed" (test locator): no network, no files.</summary>
    [Fact]
    public async Task The_velopack_client_finds_a_newer_version_in_a_feed_and_ignores_an_old_one()
    {
        Directory.CreateDirectory(_dir);
        var locator = new TestVelopackLocator("Regard.App", "1.0.0", _dir, null);
        var client = new VelopackUpdateClient(new FeedSource(Feed("1.0.1", "1.0.0")), locator);
        Assert.True(client.IsInstalled);
        Assert.Equal("1.0.0", client.CurrentVersion);

        var offer = await client.CheckAsync(CancellationToken.None);
        Assert.NotNull(offer);
        Assert.Equal("1.0.1", offer!.Version);
        Assert.Equal("1.0.0", offer.CurrentVersion);
        Assert.Contains("Better", offer.Notes[0].Markdown);

        var same = new VelopackUpdateClient(new FeedSource(Feed("1.0.0")), locator);
        Assert.Null(await same.CheckAsync(CancellationToken.None));
    }

    private static VelopackAssetFeed Feed(params string[] versions) => VelopackAssetFeed.FromJson(
        "{\"Assets\":[" + string.Join(',', versions.Select(v =>
            $"{{\"PackageId\":\"Regard.App\",\"Version\":\"{v}\",\"Type\":\"Full\",\"FileName\":\"Regard.App-{v}-full.nupkg\"," +
            $"\"SHA1\":\"0000000000000000000000000000000000000000\",\"SHA256\":\"{new string('0', 64)}\",\"Size\":1,\"NotesMarkdown\":\"Better {v}\"}}")) + "]}");

    private sealed class FeedSource(VelopackAssetFeed feed) : IUpdateSource
    {
        public Task<VelopackAssetFeed> GetReleaseFeed(Velopack.Logging.IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) =>
            Task.FromResult(feed);
        public Task DownloadReleaseEntry(Velopack.Logging.IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
            Task.CompletedTask;
    }
}
