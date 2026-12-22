using System.Text.Json;
using Regard.Cli;
using Regard.Core.Data;
using Regard.Updates;

namespace Regard.Updates.Tests;

/// <summary>Sets <see cref="UpdateClientFactory.Override"/> for the CLI; the tests that do so must not run at the same time.</summary>
[CollectionDefinition("UpdateFactory", DisableParallelization = true)]
public sealed class UpdateFactoryCollection;

[Collection("UpdateFactory")]
public sealed class UpdateCommandsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "regard-updcli-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeClient _client = new();

    public UpdateCommandsTests() => UpdateClientFactory.Override = () => _client;

    public void Dispose()
    {
        UpdateClientFactory.Override = null;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private (int Exit, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var exit = CliEntry.Run(args, o, e, new CliEnvironment { GetEnv = n => n == "REGARD_LANG" ? "en" : Environment.GetEnvironmentVariable(n) });   // the texts asserted here are the English ones
        return (exit, o.ToString(), e.ToString());
    }

    private string MakeDataFolder()
    {
        Directory.CreateDirectory(_dir);
        RegardDatabase.Open(_dir);   // creates regard.db with the schema
        return _dir;
    }

    [Fact]
    public void Check_on_a_copy_that_is_not_installed_says_so_and_is_not_an_error()
    {
        _client.IsInstalled = false;
        var r = Run("update", "check", "--json");
        Assert.Equal(0, r.Exit);
        using var doc = JsonDocument.Parse(r.Out);
        Assert.False(doc.RootElement.GetProperty("supported").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("updateAvailable").GetBoolean());
        Assert.Contains("cannot update itself", Run("update", "check").Out);
    }

    [Fact]
    public void Check_reports_up_to_date_and_an_available_version_with_its_notes()
    {
        var upToDate = Run("update", "check", "--json");
        using (var doc = JsonDocument.Parse(upToDate.Out))
        {
            Assert.Equal(0, upToDate.Exit);
            Assert.True(doc.RootElement.GetProperty("supported").GetBoolean());
            Assert.False(doc.RootElement.GetProperty("updateAvailable").GetBoolean());
            Assert.Equal("1.0.0", doc.RootElement.GetProperty("currentVersion").GetString());
        }

        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var found = Run("update", "check", "--json");
        using var doc2 = JsonDocument.Parse(found.Out);
        Assert.True(doc2.RootElement.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal("1.0.1", doc2.RootElement.GetProperty("latestVersion").GetString());
        Assert.Equal("- fixes", doc2.RootElement.GetProperty("notes")[0].GetProperty("text").GetString());
        var text = Run("update", "check").Out;
        Assert.Contains("Regard 1.0.1 is available (installed: 1.0.0)", text);
        Assert.Contains("regard update apply", text);
    }

    [Fact]
    public void A_failing_check_is_exit_code_1_with_the_reason()
    {
        _client.CheckError = new HttpRequestException("offline");
        var r = Run("update", "check");
        Assert.Equal(1, r.Exit);
        Assert.Contains("offline", r.Err);
    }

    [Fact]
    public void Apply_downloads_and_hands_over_to_the_installer_or_does_nothing_when_current()
    {
        Assert.Equal(0, Run("update", "apply", "--yes").Exit);
        Assert.Equal(0, _client.Downloads);   // nothing offered: nothing downloaded

        _client.Offer = FakeClient.MakeOffer("1.0.1");
        var r = Run("update", "apply", "--yes", "--json");
        Assert.Equal(0, r.Exit);
        Assert.Equal((1, 1), (_client.Downloads, _client.Applied));
        using var doc = JsonDocument.Parse(r.Out);
        Assert.True(doc.RootElement.GetProperty("updated").GetBoolean());
    }

    [Fact]
    public void Apply_on_a_copy_that_is_not_installed_fails()
    {
        _client.IsInstalled = false;
        Assert.Equal(1, Run("update", "apply", "--yes").Exit);
    }

    [Fact]
    public void Settings_show_and_change_the_daily_check()
    {
        var dir = MakeDataFolder();
        var shown = Run("--data-dir", dir, "update", "settings", "--json");
        using (var doc = JsonDocument.Parse(shown.Out))
            Assert.True(doc.RootElement.GetProperty("autoCheck").GetBoolean());

        Assert.Equal(0, Run("--data-dir", dir, "update", "settings", "--auto-check", "off").Exit);
        Assert.False(UpdatePreferencesStore.ForDataDir(dir).Load().AutoCheck);
        Assert.Equal(0, Run("--data-dir", dir, "update", "settings", "--auto-check", "on").Exit);
        Assert.True(UpdatePreferencesStore.ForDataDir(dir).Load().AutoCheck);
        Assert.Equal(2, Run("--data-dir", dir, "update", "settings", "--auto-check", "maybe").Exit);
    }

    [Fact]
    public void Settings_refuse_a_data_folder_that_does_not_exist_and_create_nothing()
    {
        var typo = Path.Combine(_dir, "typo");
        var r = Run("--data-dir", typo, "update", "settings", "--auto-check", "off");
        Assert.Equal(1, r.Exit);
        Assert.False(Directory.Exists(typo));
    }

    [Fact]
    public void The_update_commands_are_in_the_help()
    {
        var help = Run("help", "update").Out;
        Assert.Contains("update check", help);
        Assert.Contains("update apply", help);
        Assert.Contains("update settings", help);
    }
}
