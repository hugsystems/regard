using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.App.Tests;

/// <summary>"E-Mail schreiben" from a contact (addresses, mailto link, no mail program) and the language setting of the settings page.</summary>
public class MailAndLanguageTests
{
    private static Contact Sample() => new()
    {
        Company = "Example Ltd",
        Emails = [new Email { Kind = EmailKinds.Business, Address = "info@example.org" }, new Email { Kind = EmailKinds.Private, Address = " INFO@example.org " }],
        ContactPersons = [new ContactPerson { Name = "Ann Example", Email = "ann@example.org" }, new ContactPerson { Name = "No Mail" }],
    };

    [Fact]
    public void Targets_are_the_contact_addresses_then_the_persons_without_duplicates()
    {
        using var _ = Loc.Scope("en");
        var targets = MailActions.Targets(Sample());
        Assert.Equal(["info@example.org", "ann@example.org"], targets.Select(t => t.Address));
        Assert.Equal("info@example.org · Business", targets[0].MenuText);
        Assert.Equal("ann@example.org · Ann Example", targets[1].MenuText);
        Assert.True(MailActions.HasTargets(Sample()));
        Assert.False(MailActions.HasTargets(new Contact { Company = "x" }));
        Assert.False(MailActions.HasTargets(null));
    }

    [Fact]
    public async Task Open_builds_the_mailto_link_and_starts_the_mail_program()
    {
        Uri? seen = null;
        var result = await MailActions.OpenAsync("ann+test@example.org", uri => { seen = uri; return Task.FromResult(true); });
        Assert.True(result.Started);
        Assert.Null(result.Message);
        Assert.Equal("mailto:ann+test@example.org", seen!.OriginalString);
    }

    [Fact]
    public async Task Without_a_mail_program_the_result_says_so_in_both_languages()
    {
        using (Loc.Scope("en"))
            Assert.Contains("No email program", (await MailActions.OpenAsync("a@example.org", _ => Task.FromResult(false))).Message);
        using (Loc.Scope("de"))
            Assert.Contains("kein E-Mail-Programm", (await MailActions.OpenAsync("a@example.org", _ => throw new InvalidOperationException())).Message);
    }

    [Theory]
    [InlineData("a@example.org\r\nbcc: x@example.org")]
    [InlineData("a@example.org,b@example.org")]
    [InlineData("not-an-address")]
    public async Task A_bad_address_is_refused_and_nothing_is_launched(string address)
    {
        var launched = false;
        var result = await MailActions.OpenAsync(address, _ => { launched = true; return Task.FromResult(true); });
        Assert.False(result.Started);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.False(launched);
    }

    [Fact]
    public void Overview_marks_email_rows_for_the_mail_button()
    {
        Assert.True(new OverviewValue("a@example.org", "Business", "a@example.org").HasMail);
        Assert.False(new OverviewValue("0711 555").HasMail);
    }

    [Fact]
    public void Language_setting_is_saved_and_asks_for_a_restart_when_it_differs()
    {
        var path = Path.Combine(Path.GetTempPath(), "regard-ui-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = new UiPrefs(path);
            Assert.Equal("system", prefs.Language);
            prefs.SetLanguage("en");
            Assert.Equal("en", new UiPrefs(path).Language);
            Assert.Equal("en", UiPrefs.ReadLanguage(path));
            Assert.Equal("system", UiPrefs.ReadLanguage(path + ".missing"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Settings_page_offers_the_restart_only_for_a_different_language()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var path = Path.Combine(env.Dir, "ui.json");
        var prefs = new UiPrefs(path);
        // the process runs in German (see GermanByDefault)
        var vm = new SettingsViewModel(Regard.Core.DataLocation.FromDirectory(env.Dir), env.Backup, env.Auto, env.Holidays, null, null, prefs);
        Assert.False(vm.RestartRequired);
        vm.LanguageIndex = SettingsViewModel.LanguageIndexOf("en");
        Assert.True(vm.RestartRequired);
        Assert.Equal("en", prefs.Language);
        vm.LanguageIndex = SettingsViewModel.LanguageIndexOf("de");
        Assert.False(vm.RestartRequired);
    }

    [Fact]
    public async Task Status_rows_keep_the_stored_label_until_the_user_types_another()
    {
        var builtin = new Status { Code = "CUS", Label = "Customer", Color = "#1F6FD1", BuiltinKey = "customer" };
        var row = new StatusEditRow(new Regard.Core.Services.StatusUsage(builtin, 3));
        Assert.Equal("Kunde", row.Label);           // German run: the box shows the translated name
        Assert.Equal("Customer", row.ToStatus().Label);   // untouched: the stored text stays, the status stays translatable
        row.Label = "Key accounts";
        Assert.Equal("Key accounts", row.ToStatus().Label);
        await Task.CompletedTask;
    }
}
