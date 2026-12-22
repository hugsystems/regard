using System.Text.RegularExpressions;
using Regard.Core;
using Regard.Core.Data;

namespace Regard.Cli.Tests;

/// <summary><c>contact mail</c> (mailto link, never a started program in tests) and the language of the command line.</summary>
public class MailAndLanguageCliTests : IDisposable
{
    private readonly CliSandbox _s = new() { Language = "en" };

    public void Dispose() => _s.Dispose();

    private string AddAnna(params string[] extra) =>
        _s.AddContact(["--last-name", "Maier", "--first-name", "Anna", "--company", "Muster Ltd", "--email", "anna.maier@example.org", .. extra]).ToString();

    [Fact, CliCommandTest("contact mail")]
    public void Print_gives_the_mailto_link_and_opens_nothing()
    {
        var id = AddAnna();
        var plain = _s.Ok("contact", "mail", id, "--print");
        Assert.Equal("mailto:anna.maier@example.org", plain.Out.Trim());

        var j = _s.Json("contact", "mail", id, "--print", "--subject", "Quote 5 & more", "--body", "Hello\nWorld");
        Assert.Equal("mailto:anna.maier@example.org?subject=Quote%205%20%26%20more&body=Hello%0D%0AWorld", j.GetProperty("uri").GetString());
        Assert.Equal("anna.maier@example.org", j.GetProperty("address").GetString());
        Assert.Empty(_s.OpenedUris);
        Assert.Empty(_s.Json("history", "list", id).EnumerateArray());   // logs nothing
    }

    [Fact, CliCommandTest("contact mail")]
    public void Without_print_the_link_is_opened_in_the_mail_program_and_still_nothing_is_logged()
    {
        var id = AddAnna();
        var r = _s.Ok("contact", "mail", id);
        Assert.Equal("mailto:anna.maier@example.org", Assert.Single(_s.OpenedUris));
        Assert.Contains("opened in your mail program", r.Out);
        Assert.Empty(_s.Json("history", "list", id).EnumerateArray());
    }

    [Fact, CliCommandTest("contact mail")]
    public void Log_writes_one_email_history_entry()
    {
        var id = AddAnna();
        _s.Ok("contact", "mail", id, "--log", "--subject", "Quote");
        var entry = Assert.Single(_s.Json("history", "list", id).EnumerateArray());
        Assert.Equal("email", entry.GetProperty("type").GetString());
        Assert.Equal("Quote", entry.GetProperty("subject").GetString());
    }

    [Fact, CliCommandTest("contact mail")]
    public void The_email_index_picks_the_address_and_a_missing_one_is_an_error()
    {
        var id = AddAnna();
        _s.Ok("email", "add", id, "--address", "second@example.org");
        Assert.Equal("mailto:second@example.org", _s.Ok("contact", "mail", id, "--email-index", "2", "--print").Out.Trim());
        var tooFar = _s.Run("contact", "mail", id, "--email-index", "3", "--print");
        Assert.Equal(1, tooFar.Code);

        var none = _s.AddContact("--last-name", "Ohne").ToString();
        var r = _s.Run("contact", "mail", none, "--print");
        Assert.Equal(1, r.Code);
        Assert.Contains("has no email address", r.Err);
    }

    [Fact]
    public void An_address_with_a_line_break_is_refused_before_anything_is_opened()
    {
        var id = AddAnna();
        // the Core rules let such a value in only through a damaged database, so write it straight into the file
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(_s.Dir, "regard.db") + ";Pooling=false"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE email SET address = 'a@example.org' || char(13) || char(10) || 'Bcc: evil@example.org'";
            cmd.ExecuteNonQuery();
        }
        var r = _s.Run("contact", "mail", id);
        Assert.Equal(2, r.Code);
        Assert.Empty(_s.OpenedUris);
    }

    // ---------------------------------------------------------------------------------------------- language

    [Fact]
    public void The_language_follows_lang_then_the_environment_then_the_setting()
    {
        // setting says German
        File.WriteAllText(Path.Combine(_s.Dir, "ui-settings.json"), "{ \"FirstStartDismissed\": true, \"Language\": \"de\" }");

        string Help(Func<string, string?> env, params string[] args)
        {
            var o = new StringWriter();
            var code = CliEntry.Run(["--data-dir", _s.Dir, .. args], o, new StringWriter(), new CliEnvironment { GetEnv = env });
            Assert.Equal(0, code);
            return o.ToString();
        }

        Assert.Contains("Kontaktverwaltung", Help(_ => null, "help"));                                          // setting
        Assert.Contains("contact management", Help(n => n == "REGARD_LANG" ? "en" : null, "help"));           // environment beats setting
        Assert.Contains("Kontaktverwaltung", Help(n => n == "REGARD_LANG" ? "de" : null, "help"));
        Assert.Contains("contact management", Help(n => n == "REGARD_LANG" ? "de" : null, "--lang", "en", "help"));   // --lang beats the environment
        Assert.Contains("Kontaktverwaltung", Help(n => n == "REGARD_LANG" ? "en" : null, "--lang", "de", "help"));
        Assert.Contains("contact management", Help(n => n == "REGARD_LANG" ? "nonsense" : null, "--lang", "en", "help"));   // an unknown environment value is skipped
    }

    [Fact]
    public void An_unknown_lang_value_is_a_usage_error()
    {
        var r = _s.Run("--lang", "fr", "stats");
        Assert.Equal(2, r.Code);
        Assert.Contains("fr", r.Err);
    }

    [Fact, CliCommandTest("settings language")]
    public void Settings_language_reads_and_writes_the_shared_ui_settings_and_keeps_the_other_keys()
    {
        var file = Path.Combine(_s.Dir, "ui-settings.json");
        File.WriteAllText(file, "{ \"FirstStartDismissed\": true }");

        var shown = _s.Json("settings", "language");
        Assert.Equal("system", shown.GetProperty("setting").GetString());

        var set = _s.Ok("settings", "language", "de");
        Assert.Contains("Language setting changed", set.Out);
        var text = File.ReadAllText(file);
        Assert.Contains("\"Language\": \"de\"", text);
        Assert.Contains("\"FirstStartDismissed\": true", text);
        Assert.Equal("de", _s.Json("settings", "language").GetProperty("setting").GetString());
        Assert.Equal("de", LanguageSettings.Get(_s.Dir));

        Assert.Equal(2, _s.Run("settings", "language", "klingon").Code);
        Assert.Equal("de", _s.Json("settings", "language").GetProperty("setting").GetString());   // refused: unchanged

        _s.Ok("settings", "language", "system");
        Assert.Equal("system", _s.Json("settings", "language").GetProperty("setting").GetString());
    }

    private static readonly Regex GermanWord = new(@"\b(und|oder|nicht|der|die|das|kein|keine|mit|von|ist|Fehler|Datei|Ordner|Kontakte?|Sicherung|Termine?|Aufgabe|Papierkorb|Hilfe|Befehl\w*)\b");

    [Fact]
    public void A_sample_of_commands_prints_the_chosen_language_and_the_json_does_not_change()
    {
        _s.Language = "en";
        var id = AddAnna("--status", "CUS", "--zip", "10115", "--city", "Berlin");
        _s.Ok("tag", "add", id, "--name", "VIP");
        _s.Ok("history", "add", id, "--type", "call", "--subject", "Quote discussed");

        string[][] commands =
        [
            ["help"], ["help", "contact", "add"], ["status", "list"], ["contact", "show", id], ["contact", "list"], ["history", "list", id],
            ["stats"], ["check"], ["tasks"], ["duplicates", "list"], ["backup", "auto"],
        ];
        foreach (var command in commands)
        {
            _s.Language = "en";
            var en = _s.Ok(command).Out;
            _s.Language = "de";
            var de = _s.Ok(command).Out;
            Assert.NotEqual(en, de);
            Assert.False(GermanWord.IsMatch(en), $"German words in the English output of '{string.Join(' ', command)}':\n{en}");
        }

        // JSON is language-neutral: keys and values the same in both languages (only message texts may differ)
        foreach (var command in new[] { new[] { "contact", "show", id }, ["contact", "list"], ["history", "list", id], ["status", "list"], ["stats"] })
        {
            _s.Language = "en";
            var en = _s.Run([.. command, "--json"]).Out;
            _s.Language = "de";
            var de = _s.Run([.. command, "--json"]).Out;
            Assert.Equal(en, de);
        }
    }

    [Fact]
    public void Table_headers_dates_and_status_labels_follow_the_language()
    {
        _s.Language = "en";
        var id = AddAnna("--status", "CUS");
        var en = _s.Ok("contact", "list").Out;
        Assert.Contains("Customer", en);
        Assert.Contains("Company", en);
        _s.Language = "de";
        var de = _s.Ok("contact", "list").Out;
        Assert.Contains("Kunde", de);           // the built-in status in German until it is renamed
        Assert.Contains("Firma", de);
        // a renamed status keeps the user's word in both languages
        _s.Ok("status", "edit", "CUS", "--label", "VIP client");
        Assert.Contains("VIP client", _s.Ok("contact", "list").Out);
        _s.Language = "en";
        Assert.Contains("VIP client", _s.Ok("contact", "list").Out);
        Assert.NotEmpty(id);
    }
}
