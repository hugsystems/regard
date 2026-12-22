using System.Text.RegularExpressions;
using Regard.Core.Quality;
using Regard.Localization;

namespace Regard.Core.Tests;

/// <summary>Stored keys and built-in status names in the language of the user; the shared ui-settings.json; demo data in both languages.</summary>
public class LabelsAndLanguageTests
{
    [Fact]
    public void Stored_keys_show_as_words_in_the_current_language_and_unknown_ones_as_they_are()
    {
        using (Loc.Scope("en"))
        {
            Assert.Equal("Call", Labels.HistoryType(HistoryTypes.Call));
            Assert.Equal("High", Labels.Priority(Priorities.High));
            Assert.Equal("Main line", Labels.PhoneKind(PhoneKinds.Central));
            Assert.Equal("Company", Labels.ContactKind(ContactKinds.Company));
            Assert.Equal("something-new", Labels.HistoryType("something-new"));
            Assert.Equal("", Labels.HistoryType(null));
        }
        using (Loc.Scope("de"))
        {
            Assert.Equal("Anruf", Labels.HistoryType(HistoryTypes.Call));
            Assert.Equal("Hoch", Labels.Priority(Priorities.High));
            Assert.Equal("Zentrale", Labels.PhoneKind(PhoneKinds.Central));
            Assert.Equal("Firma", Labels.ContactKind(ContactKinds.Company));
        }
    }

    [Theory]
    [InlineData("Herr", "Mr", "Herr")]
    [InlineData("mr", "Mr", "Herr")]
    [InlineData("Frau", "Ms", "Frau")]
    [InlineData("Ms", "Ms", "Frau")]
    [InlineData("Divers", "Mx", "Divers")]
    [InlineData("Mx", "Mx", "Divers")]
    [InlineData("Dr. h. c.", "Dr. h. c.", "Dr. h. c.")]    // free text stays exactly as it was typed
    public void The_built_in_salutations_show_in_the_language_of_the_ui_and_other_text_stays(string stored, string english, string german)
    {
        using (Loc.Scope("en")) Assert.Equal(english, Labels.Salutation(stored));
        using (Loc.Scope("de")) Assert.Equal(german, Labels.Salutation(stored));
    }

    [Theory]
    [InlineData("Germany", "Germany", "Deutschland")]
    [InlineData("Deutschland", "Germany", "Deutschland")]
    [InlineData("germany", "Germany", "Deutschland")]
    [InlineData("Austria", "Austria", "Austria")]          // only the default country is translated; everything else is shown as stored
    public void The_default_country_shows_in_the_language_of_the_ui(string stored, string english, string german)
    {
        using (Loc.Scope("en")) Assert.Equal(english, Labels.Country(stored));
        using (Loc.Scope("de")) Assert.Equal(german, Labels.Country(stored));
        using (Loc.Scope("de")) { Assert.Null(Labels.Country(null)); Assert.Equal("", Labels.Country("")); }
    }

    [Fact]
    public void The_pick_list_of_salutations_follows_the_language()
    {
        using (Loc.Scope("en")) Assert.Equal(["Mr", "Ms", "Mx"], Labels.SalutationChoices());
        using (Loc.Scope("de")) Assert.Equal(["Herr", "Frau", "Divers"], Labels.SalutationChoices());
    }

    [Theory]
    [InlineData("call", "call")]
    [InlineData("CALL", "call")]
    [InlineData("Anruf", "call")]
    [InlineData("  anruf ", "call")]
    [InlineData("E-Mail", "email")]
    [InlineData("Besuch", "visit")]
    [InlineData("visit", "visit")]
    [InlineData("Sonstiges", "other")]
    public void What_a_person_types_finds_the_key_in_either_language(string typed, string key)
    {
        using (Loc.Scope("en")) Assert.Equal(key, Labels.ParseHistoryType(typed));
        using (Loc.Scope("de")) Assert.Equal(key, Labels.ParseHistoryType(typed));
    }

    [Fact]
    public void Unknown_words_parse_to_null()
    {
        Assert.Null(Labels.ParseHistoryType("telepathy"));
        Assert.Null(Labels.ParsePriority(""));
        Assert.Equal(Priorities.High, Labels.ParsePriority("Hoch"));
        Assert.Equal(PhoneKinds.Mobile, Labels.ParsePhoneKind("Mobil"));
        Assert.Equal(AddressKinds.Invoice, Labels.ParseAddressKind("Rechnung"));
    }

    [Fact]
    public void A_builtin_status_shows_in_the_language_of_the_user_until_it_is_renamed()
    {
        using (Loc.Scope("en")) Assert.Equal("Customer", StatusLabels.Display("customer", "Customer"));
        using (Loc.Scope("de"))
        {
            Assert.Equal("Kunde", StatusLabels.Display("customer", "Customer"));
            Assert.Equal("Kunde", StatusLabels.Display("customer", "Kunde"));            // stored in German: still the built-in name
            Assert.Equal("VIP-Kunde", StatusLabels.Display("customer", "VIP-Kunde"));    // renamed by the user: never touched
            Assert.Equal("Customer", StatusLabels.Display(null, "Customer"));            // a status the user created
        }
    }

    [Fact]
    public async Task Status_rows_and_list_rows_carry_the_translated_label_and_the_stored_one()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = StatusCodes.Customer });
        using (Loc.Scope("de"))
        {
            var status = (await env.Statuses.ListAsync()).Single(s => s.Code == StatusCodes.Customer);
            Assert.Equal("customer", status.BuiltinKey);
            Assert.Equal("Customer", status.Label);          // as stored
            Assert.Equal("Kunde", status.DisplayLabel);
            var row = Assert.Single(await env.Search.SearchAsync(new ContactQuery()));
            Assert.Equal("Kunde", row.StatusLabel);
            Assert.Equal("Customer", row.StatusStoredLabel);
            Assert.Equal("customer", row.StatusBuiltinKey);
        }
        // renaming keeps what the user wrote, in every language
        await env.Statuses.SaveAsync(new Status { Code = StatusCodes.Customer, Label = "VIP client", Color = "#1F6FD1", Sort = 1 });
        using (Loc.Scope("de")) Assert.Equal("VIP client", Assert.Single(await env.Search.SearchAsync(new ContactQuery())).StatusLabel);
        using (Loc.Scope("en")) Assert.Equal("VIP client", Assert.Single(await env.Search.SearchAsync(new ContactQuery())).StatusLabel);
    }

    [Fact]
    public async Task Contact_changed_entries_in_either_language_are_bookkeeping_for_the_data_quality_check()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Old", Company = "Old GmbH", Phones = { new Phone { Number = "0761 123456" } } });
        using (Loc.Scope("de")) { var c = (await env.Contacts.GetAsync(id))!; c.Company = "Older GmbH"; await env.Contacts.UpdateAsync(c); }
        using (Loc.Scope("en")) { var c = (await env.Contacts.GetAsync(id))!; c.Company = "Oldest GmbH"; await env.Contacts.UpdateAsync(c); }
        var subjects = (await env.History.GetForContactAsync(id)).Select(h => h.Subject).ToList();
        Assert.Contains("Kontakt geändert", subjects);
        Assert.Contains("Contact changed", subjects);
        // two years later neither entry counts as real contact history, so the contact is reported as stale
        env.Time.Set(env.Time.GetUtcNow().AddYears(3));
        var report = await new Regard.Core.Quality.DataQualityService(env.Db, env.Time).AnalyzeAsync();
        Assert.Contains(report.Issues, i => i.ContactId == id && i.Kind == Regard.Core.Quality.QualityIssueKind.NoHistoryForYears);
    }

    // ---------------------------------------------------------------------------------------------- ui-settings.json

    [Fact]
    public void The_language_lives_in_the_window_settings_file_and_other_keys_survive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "ui-settings.json"), "{ \"FirstStartDismissed\": true, \"FirstSeenAt\": \"2026-01-01T00:00:00+01:00\" }");
            Assert.Equal("system", LanguageSettings.Get(dir));
            LanguageSettings.Set(dir, "de");
            var text = File.ReadAllText(Path.Combine(dir, "ui-settings.json"));
            Assert.Contains("\"Language\": \"de\"", text);
            Assert.Contains("\"FirstStartDismissed\": true", text);
            Assert.Contains("FirstSeenAt", text);
            Assert.Equal("de", LanguageSettings.Get(dir));
            Assert.Equal("de", UiSettingsFile.ReadLanguage(dir));

            LanguageSettings.Set(dir, "en-GB");          // a culture name counts as its language
            Assert.Equal("en", LanguageSettings.Get(dir));
            Assert.Throws<RegardValidationException>(() => LanguageSettings.Set(dir, "klingon"));
            Assert.Equal("en", LanguageSettings.Get(dir));

            // an older file that spelled the key in lower case is read and written back under the same spelling
            File.WriteAllText(Path.Combine(dir, "ui-settings.json"), "{ \"language\": \"de\" }");
            Assert.Equal("de", LanguageSettings.Get(dir));
            LanguageSettings.Set(dir, "en");
            Assert.Contains("\"language\": \"en\"", File.ReadAllText(Path.Combine(dir, "ui-settings.json")));

            File.WriteAllText(Path.Combine(dir, "ui-settings.json"), "{ nonsense");
            Assert.Equal("system", LanguageSettings.Get(dir));   // damaged = no setting
            LanguageSettings.Set(dir, "de");
            Assert.Equal("de", LanguageSettings.Get(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_order_is_command_line_then_environment_then_setting()
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Equal("system", LanguageSettings.Choose(null, null, dir));
            LanguageSettings.Set(dir, "de");
            Assert.Equal("de", LanguageSettings.Choose(null, null, dir));
            Assert.Equal("en", LanguageSettings.Choose(null, "en", dir));
            Assert.Equal("de", LanguageSettings.Choose("de", "en", dir));
            Assert.Equal("en", LanguageSettings.Choose("en", "de", dir));
            Assert.Equal("de", LanguageSettings.Choose(null, "nonsense", dir));   // an unusable value is skipped
            LanguageSettings.Set(dir, "system");
            Assert.Equal("system", LanguageSettings.Choose(null, "", dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("de-AT", "de-AT")]
    [InlineData("de", "de-DE")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("fr-FR", "en-US")]
    public void System_follows_the_windows_language_and_falls_back_to_english(string windows, string expected) =>
        Assert.Equal(expected, UiLanguage.Resolve("system", System.Globalization.CultureInfo.GetCultureInfo(windows)).Name);

    [Fact]
    public void An_explicit_language_wins_over_the_windows_language()
    {
        Assert.Equal("en-US", UiLanguage.Resolve("en", System.Globalization.CultureInfo.GetCultureInfo("de-DE")).Name);
        Assert.Equal("de-DE", UiLanguage.Resolve("de-AT", System.Globalization.CultureInfo.GetCultureInfo("en-US")).Name);
    }

    // ---------------------------------------------------------------------------------------------- demo data

    private static readonly Regex GermanWord = new(@"\b(und|oder|nicht|der|die|das|für|mit|von|ist|wird|Kunde|Angebot|Rückruf|Termin|Besuch|Lieferung|Rechnung|bitte)\b|[äöüß]");

    private static async Task<List<string>> Texts(RegardDatabase db, string sql)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var list = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) if (!r.IsDBNull(0)) list.Add(r.GetString(0));
        return list;
    }

    [Fact]
    public async Task Demo_data_is_generated_in_the_language_in_effect_with_the_same_shape()
    {
        var en = Path.Combine(Path.GetTempPath(), "regard-demo-en-" + Guid.NewGuid().ToString("N"));
        var de = Path.Combine(Path.GetTempPath(), "regard-demo-de-" + Guid.NewGuid().ToString("N"));
        try
        {
            DemoDataResult rEn, rDe;
            using (Loc.Scope("en")) rEn = await DemoDataGenerator.EnsureDemoDataAsync(en, reset: false, TestClock.Time());
            using (Loc.Scope("de")) rDe = await DemoDataGenerator.EnsureDemoDataAsync(de, reset: false, TestClock.Time());
            Assert.Equal(rEn, rDe);                         // same seed, same counts in both languages

            var dbEn = RegardDatabase.Open(en);
            var dbDe = RegardDatabase.Open(de);

            // English: English words, keys as stored values, the new default statuses, no German leftovers
            var subjects = await Texts(dbEn, "SELECT subject FROM history UNION SELECT details FROM history UNION SELECT text FROM note UNION SELECT name FROM saved_search UNION SELECT name FROM tag UNION SELECT job_title FROM contact");
            Assert.NotEmpty(subjects);
            Assert.DoesNotContain(subjects, t => GermanWord.IsMatch(t));
            Assert.Contains(subjects, t => t.StartsWith("Quote Q-") || t.Contains("quote Q-"));
            Assert.All(await Texts(dbEn, "SELECT DISTINCT type FROM history"), t => Assert.Contains(t, HistoryTypes.All));
            Assert.Equal(new[] { "CUS", "OTH", "PAR", "PRO", "SUP" }, (await Texts(dbEn, "SELECT DISTINCT status_code FROM contact")).OrderBy(x => x));
            Assert.Contains("Prospects", await Texts(dbEn, "SELECT name FROM saved_search"));
            Assert.Contains("Mr", await Texts(dbEn, "SELECT DISTINCT salutation FROM contact"));
            Assert.Contains("Germany", await Texts(dbEn, "SELECT DISTINCT country FROM address"));

            // German: German words, the same keys
            var german = await Texts(dbDe, "SELECT subject FROM history UNION SELECT text FROM note UNION SELECT name FROM saved_search");
            Assert.Contains(german, t => t.StartsWith("Angebot AN-") || t.Contains("Angebot AN-"));
            Assert.Contains("Interessenten", await Texts(dbDe, "SELECT name FROM saved_search"));
            Assert.Contains("Herr", await Texts(dbDe, "SELECT DISTINCT salutation FROM contact"));
            Assert.Equal(await Texts(dbEn, "SELECT DISTINCT type FROM history ORDER BY 1"), await Texts(dbDe, "SELECT DISTINCT type FROM history ORDER BY 1"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var d in new[] { en, de }) try { Directory.Delete(d, true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task Demo_data_has_a_few_plausible_duplicate_groups_so_the_duplicates_page_is_not_empty(string language)
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-demo-dup-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var scope = Loc.Scope(language);
            await DemoDataGenerator.EnsureDemoDataAsync(dir, reset: false, TestClock.Time());
            var db = RegardDatabase.Open(dir);
            var groups = await new DataQualityService(db, TestClock.Time()).FindDuplicatesAsync();
            Assert.InRange(groups.Count, 3, 5);
            Assert.All(groups, g => Assert.Equal(2, g.ContactIds.Count));
            // plausible: a group shows two real contacts, and every contact is a demo contact (fictional example addresses only)
            var emails = await Texts(db, "SELECT address FROM email");
            Assert.All(emails, e => Assert.Matches(@"@example\.(com|org)$", e));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void The_demo_topics_are_consistent_in_both_languages()
    {
        foreach (var language in new[] { "en", "de" })
            using (Loc.Scope(language))
                foreach (var type in HistoryTypes.All)
                    foreach (var topic in DemoContent.ForType(type))
                        foreach (var subject in topic.Subjects)
                            Assert.True(DemoContent.IsConsistent(type, subject.Replace("{n}", DemoContent.QuotePrefix + "1001").Replace("{c}", "Arvenhof Consulting GmbH"), topic.Details[0]),
                                $"{language}/{type}/{subject}");
    }
}
