using Regard.Updates;

namespace Regard.Cli.Tests;

/// <summary>A scripted update client: no network, no installer.</summary>
internal sealed class ScriptedUpdateClient : IUpdateClient
{
    public bool IsInstalled { get; set; } = true;
    public string CurrentVersion => "1.0.0";
    public string? PendingVersion => null;
    public UpdateOffer? Offer { get; set; }
    public int Downloads, Applied;
    public Task<UpdateOffer?> CheckAsync(CancellationToken ct) => Task.FromResult(Offer);
    public Task DownloadAsync(UpdateOffer offer, Action<int> progress, CancellationToken ct) { Downloads++; progress(100); return Task.CompletedTask; }
    public void ApplyAfterExit(UpdateOffer offer, bool restart) => Applied++;
    public void ApplyPendingNowAndRestart() { }
    public static UpdateOffer Offered(string version, bool critical = false) =>
        new("1.0.0", version, [new ReleaseNote(version, (critical ? "<!-- regard:critical -->\n" : "") + "- better")], critical, new object());
}

/// <summary>Execution tests of <c>update check|apply|settings</c> (more in tests/Regard.Updates.Tests). The client factory is a static seam, so these run one at a time.</summary>
[Collection("UpdateFactory")]
public sealed class UpdateCommandTests : IDisposable
{
    private readonly ScriptedUpdateClient _client = new();

    public UpdateCommandTests() => UpdateClientFactory.Override = () => _client;
    public void Dispose() => UpdateClientFactory.Override = null;

    [Fact]
    [CliCommandTest("update check")]
    public void Check_says_not_supported_up_to_date_or_available()
    {
        using var s = new CliSandbox();
        _client.IsInstalled = false;
        Assert.False(s.Json("update", "check").GetProperty("supported").GetBoolean());

        _client.IsInstalled = true;
        Assert.False(s.Json("update", "check").GetProperty("updateAvailable").GetBoolean());

        _client.Offer = ScriptedUpdateClient.Offered("1.0.1");
        var found = s.Json("update", "check");
        Assert.True(found.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal("1.0.1", found.GetProperty("latestVersion").GetString());
    }

    [Fact]
    [CliCommandTest("update apply")]
    public void Apply_installs_the_offered_version_and_refuses_a_copy_that_is_not_installed()
    {
        using var s = new CliSandbox();
        _client.Offer = ScriptedUpdateClient.Offered("1.0.1");
        Assert.True(s.Json("update", "apply", "--yes").GetProperty("updated").GetBoolean());
        Assert.Equal((1, 1), (_client.Downloads, _client.Applied));

        _client.IsInstalled = false;
        Assert.Equal(1, s.Run("update", "apply", "--yes").Code);
    }

    [Fact]
    [CliCommandTest("update settings")]
    public void Settings_switch_the_daily_check_off_and_on_in_the_data_folder()
    {
        using var s = new CliSandbox();
        Assert.True(s.Json("update", "settings").GetProperty("autoCheck").GetBoolean());
        s.Ok("update", "settings", "--auto-check", "off");
        Assert.False(s.Json("update", "settings").GetProperty("autoCheck").GetBoolean());
        Assert.False(UpdatePreferencesStore.ForDataDir(s.Dir).Load().AutoCheck);
        Assert.Equal(2, s.Run("update", "settings", "--auto-check", "sometimes").Code);
    }

    [Fact]
    [CliCommandTest("update settings")]
    public void Settings_switch_the_automatic_install_on_and_off()
    {
        using var s = new CliSandbox();
        Assert.False(s.Json("update", "settings").GetProperty("autoInstall").GetBoolean());   // off by default: Regard asks first
        s.Ok("update", "settings", "--auto-install", "on");
        Assert.True(s.Json("update", "settings").GetProperty("autoInstall").GetBoolean());
        Assert.True(UpdatePreferencesStore.ForDataDir(s.Dir).Load().AutoInstall);
        s.Ok("update", "settings", "--auto-install", "off");
        Assert.False(UpdatePreferencesStore.ForDataDir(s.Dir).Load().AutoInstall);
        Assert.Equal(2, s.Run("update", "settings", "--auto-install", "maybe").Code);
    }

    [Fact]
    [CliCommandTest("update skip")]
    public void Skip_remembers_the_offered_version_but_refuses_a_critical_release_and_a_missing_update()
    {
        using var s = new CliSandbox();
        Assert.Equal(1, s.Run("update", "skip").Code);                                         // nothing offered
        _client.Offer = ScriptedUpdateClient.Offered("1.0.1");
        Assert.Equal("1.0.1", s.Json("update", "skip").GetProperty("skippedVersion").GetString());
        Assert.Equal("1.0.1", UpdatePreferencesStore.ForDataDir(s.Dir).Load().SkippedVersion);
        Assert.True(s.Json("update", "check").GetProperty("skipped").GetBoolean());              // a manual check still shows it, and says so

        using var other = new CliSandbox();
        _client.Offer = ScriptedUpdateClient.Offered("1.0.2", critical: true);
        Assert.Equal(1, other.Run("update", "skip").Code);
        Assert.Null(UpdatePreferencesStore.ForDataDir(other.Dir).Load().SkippedVersion);
        Assert.True(other.Json("update", "check").GetProperty("critical").GetBoolean());
    }

    [Fact]
    [CliCommandTest("update remind")]
    public void Remind_keeps_the_automatic_prompt_quiet_for_24_hours()
    {
        using var s = new CliSandbox();
        var before = DateTimeOffset.UtcNow;
        var answer = s.Json("update", "remind");
        var until = UpdatePreferencesStore.ForDataDir(s.Dir).Load().RemindAfter;
        Assert.NotNull(until);
        Assert.InRange(until!.Value, before.AddHours(23.9), DateTimeOffset.UtcNow.AddHours(24.1));
        Assert.True(answer.TryGetProperty("remindAfter", out _));
    }
}

[CollectionDefinition("UpdateFactory", DisableParallelization = true)]
public sealed class UpdateFactoryCollection;
