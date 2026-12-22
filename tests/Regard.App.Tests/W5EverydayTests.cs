using System.Text.RegularExpressions;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Quality;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>Fixed clock for the tests.</summary>
internal sealed class ClockW5(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public class DuFormTests
{
    // Formal address words: "Sie", "Ihr(e/en/em/er/es)", "Ihnen" (the du-form only has lower case "ihr" for a different meaning, which the UI does not use).
    private static readonly Regex Formal = new(@"\b(Sie|Ihnen|Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres)\b", RegexOptions.CultureInvariant);

    [Fact]
    public void No_ui_string_uses_the_formal_address()
    {
        var bad = L10n.All.Where(kv => Formal.IsMatch(kv.Value)).Select(kv => kv.Key + ": " + kv.Value).ToList();
        Assert.True(bad.Count == 0, "Sie-Form in der Oberfläche:" + Environment.NewLine + string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void Instructions_use_the_du_form()
    {
        Assert.Contains("Öffne es nur, wenn du der Quelle vertraust", L10n.Get("Safety.UnsafeText"));
        Assert.Contains("leg den ersten an", L10n.Get("Contacts.EmptyNone"));
        Assert.Contains("Deine Daten", L10n.Get("Notice.FirstStart"));
    }
}

public class ContrastMathTests
{
    [Theory]
    [InlineData("#000000", "#FFFFFF", 21.0)]
    [InlineData("#FFFFFF", "#FFFFFF", 1.0)]
    public void Ratio_matches_wcag(string a, string b, double expected) =>
        Assert.Equal(expected, ContrastMath.Ratio(a, b), 1);

    [Fact]
    public void Best_text_is_black_on_light_and_white_on_dark()
    {
        Assert.Equal(ContrastMath.Black, ContrastMath.BestTextHex("#F9A825"));
        Assert.Equal(ContrastMath.White, ContrastMath.BestTextHex("#13307F"));
    }

    [Fact]
    public void Badge_text_is_always_readable_because_it_is_black_or_white_by_best_contrast()
    {
        // The badge picks the better of black and white, so even mid gray reaches 4.58:1: sweep the whole gray axis and the preset palette.
        for (var v = 0; v <= 255; v++)
            Assert.True(ContrastMath.BestRatio(ContrastMath.ToHex((byte)v, (byte)v, (byte)v)) >= 4.5, "gray " + v);
        Assert.Equal("", StatusColors.Warning("#808080"));
        Assert.All(StatusColors.Presets, hex => Assert.True(ContrastMath.IsReadable(hex), hex + " is not readable"));
    }

    [Fact]
    public void A_fixed_text_color_can_fall_below_the_limit()
    {
        // The check itself works (it is what would warn if the text color were not chosen automatically).
        Assert.False(ContrastMath.IsReadable("#808080", "#FFFFFF"));   // 3.95:1
        Assert.True(ContrastMath.IsReadable("#808080", "#000000"));    // 5.3:1
        Assert.False(ContrastMath.IsReadable("#F9A825", "#FFFFFF"));
    }

    [Fact]
    public void Garbage_is_treated_as_gray()
    {
        Assert.Equal(ContrastMath.Luminance("#808080"), ContrastMath.Luminance("not a color"));
    }
}

public class UiPrefsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_start_hint_is_remembered_across_restarts_and_a_damaged_file_gives_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "regard-prefs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = new UiPrefs(path);
            first.EnsureFirstSeen(T0);
            first.DismissFirstStart();
            var second = new UiPrefs(path);
            Assert.Equal(T0, second.FirstSeenAt);
            Assert.True(second.FirstStartDismissed);
            File.WriteAllText(path, "{ not json");
            Assert.False(new UiPrefs(path).FirstStartDismissed);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_old_file_with_backup_fields_still_loads()
    {
        var path = Path.Combine(Path.GetTempPath(), "regard-prefs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"LastBackupAt\":\"2026-12-01T10:00:00+00:00\",\"LastBackupFolder\":\"D:\\\\x\",\"FirstStartDismissed\":true}");
            Assert.True(new UiPrefs(path).FirstStartDismissed);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task First_start_bar_has_no_backup_question_and_dismisses()
    {
        var prefs = new UiPrefs(null);
        var vm = new AppNoticesViewModel(prefs, @"C:\Daten", null, new ClockW5(T0));
        Assert.True(vm.ShowFirstStart);
        Assert.Contains(@"C:\Daten", vm.FirstStartTooltip);   // the path is the tooltip of "Datenordner"
        Assert.DoesNotContain("Richte eine Sicherung ein", vm.FirstStartMessage);
        Assert.Contains("automatisch", vm.FirstStartMessage);
        await vm.RefreshAsync();
        Assert.False(vm.ShowBackupProblem);
        vm.DismissFirstStart();
        Assert.False(vm.ShowFirstStart);
    }
}

public class StartSizeTests
{
    [Fact]
    public void Size_argument_is_parsed_and_checked()
    {
        var a = StartArguments.Parse(["--demo", "--capture", "x.png", "--size", "1000x650"]);
        Assert.Equal(1000, a.Width);
        Assert.Equal(650, a.Height);
        Assert.Null(StartArguments.Parse(["--size", "huge"]).Width);
        Assert.Null(StartArguments.ParseSize("100x100"));
        Assert.Equal((1360, 840), StartArguments.ParseSize("1360X840"));
    }
}

public class AutomationNameTests
{
    [Fact]
    public void List_row_name_has_company_person_city_and_the_status_written_out()
    {
        var row = new ContactListRow { Id = 1, Company = "Kessler Werkzeugbau", DisplayName = "Anna Kessler", City = "Freiburg", StatusCode = "CUS", StatusLabel = "Kunde" };
        Assert.Equal("Firma Kessler Werkzeugbau, Name Anna Kessler, Ort Freiburg, Status Kunde", ContactFormat.AutomationName(row));
        Assert.Equal("Name Max Muster, ohne Status", ContactFormat.AutomationName(new ContactListRow { DisplayName = "Max Muster" }));
    }

    [Fact]
    public void Header_name_tells_the_sort_direction()
    {
        Assert.Equal("Firma", ContactFormat.HeaderName("Firma", false, false));
        Assert.Equal("Firma, aufsteigend sortiert", ContactFormat.HeaderName("Firma", true, false));
        Assert.Equal("Firma, absteigend sortiert", ContactFormat.HeaderName("Firma", true, true));
    }

    private static ActivityRow Row(Action<Activity> tweak)
    {
        var a = new Activity { Id = 5, Type = ActivityTypes.Meeting, Subject = "Angebot AG-17", Start = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero), End = new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero) };
        a.ContactIds.Add(7);
        tweak(a);
        var labels = new Dictionary<long, ContactLabel> { [7] = new ContactLabel(7, "Anna Kessler", "Firma X") };
        return new ActivityRow(a, labels);
    }

    [Fact]
    public void Calendar_chip_name_has_time_type_subject_contact_and_overdue_as_words()
    {
        var overdue = Row(_ => { });
        var name = overdue.AutomationName(new DateTime(2026, 12, 22, 8, 0, 0));
        Assert.Equal("10:00–11:00, Besprechung, Angebot AG-17, Anna Kessler (Firma X), überfällig", name);
        Assert.True(overdue.IsOverdueAt(new DateTime(2026, 12, 22, 8, 0, 0)));

        var future = overdue.AutomationName(new DateTime(2026, 12, 21, 8, 0, 0));
        Assert.DoesNotContain("überfällig", future);

        var done = Row(a => a.DoneAt = a.Start);
        Assert.EndsWith("erledigt", done.AutomationName(new DateTime(2026, 12, 25)));
        Assert.False(done.IsOverdueAt(new DateTime(2026, 12, 25)));
    }

    [Fact]
    public void All_day_chip_says_ganztaegig()
    {
        var row = Row(a => { a.AllDay = true; a.Start = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero); a.End = a.Start.AddDays(1); });
        Assert.StartsWith("Ganztägig, Besprechung", row.AutomationName(new DateTime(2026, 12, 21, 8, 0, 0)));
    }
}

public class EmptyStateTests
{
    [Fact]
    public async Task Empty_database_says_no_contacts_yet()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        Assert.Equal(ListEmptyKind.NoContacts, vm.EmptyKind);
        Assert.True(vm.IsNoContacts);
        Assert.Contains("leg den ersten an", vm.EmptyTitle);
    }

    [Fact]
    public async Task No_search_result_names_the_search_and_offers_a_reset()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        Assert.Equal(ListEmptyKind.None, vm.EmptyKind);
        vm.SearchText = "qqqxyznichtda";
        await ContactTestEnv.WaitForAsync(() => vm.EmptyKind == ListEmptyKind.NoMatches);
        Assert.True(vm.IsNoMatches);
        Assert.Equal("Keine Treffer für „qqqxyznichtda“.", vm.EmptyTitle);
        vm.ClearFilters();
        await ContactTestEnv.WaitForAsync(() => vm.EmptyKind == ListEmptyKind.None);
    }

    [Fact]
    public async Task Empty_recycle_bin_has_its_own_text()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        vm.ShowDeleted = true;
        await ContactTestEnv.WaitForAsync(() => vm.EmptyKind == ListEmptyKind.TrashEmpty);
        Assert.Equal("Der Papierkorb ist leer.", vm.EmptyTitle);
    }
}

public class QuickCallTests
{
    [Fact]
    public async Task Quick_call_saves_a_history_entry_of_type_call_with_the_time_of_now()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var time = new ClockW5(new DateTimeOffset(2026, 12, 21, 14, 30, 0, TimeSpan.Zero));
        var history = new HistoryService(env.Db, time);
        var contactId = (await env.Search.SearchAsync(new Regard.Core.Search.ContactQuery())).First().Id;
        var vm = new QuickCallViewModel(history, time);
        vm.Initialize(contactId, "Firma X");
        Assert.Contains("Anruf notieren: Firma X", vm.DialogTitle);
        vm.Result = "Rückruf vereinbart\nAngebot bis Freitag";
        var raised = 0;
        void Hook() => raised++;
        ActivityChanges.Changed += Hook;
        try { Assert.True(await vm.SaveAsync()); }
        finally { ActivityChanges.Changed -= Hook; }
        // ActivityChanges is a static event; tests running in parallel may raise it too, so only require at least one.
        Assert.True(raised >= 1);

        var entries = await history.GetForContactAsync(contactId);
        var entry = entries.First(e => e.Subject == "Rückruf vereinbart");
        Assert.Equal(HistoryTypes.Call, entry.Type);
        Assert.Equal(time.Now, entry.OccurredAt);
        Assert.Equal("Angebot bis Freitag", entry.Details);
    }

    [Fact]
    public async Task Empty_result_is_allowed_and_long_text_goes_to_the_details()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var time = new ClockW5(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
        var vm = new QuickCallViewModel(new HistoryService(env.Db, time), time);
        vm.Initialize(1, "X");
        Assert.Equal("Anruf", vm.BuildEntry().Subject);
        vm.Result = new string('a', 300);
        var entry = vm.BuildEntry();
        Assert.True(entry.Subject.Length <= QuickCallViewModel.MaxSubjectLength);
        Assert.Equal(new string('a', 300), entry.Details);
    }
}

public class EditorNewStatusTests
{
    [Fact]
    public async Task New_status_entry_asks_for_the_form_and_creating_selects_the_status()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var statuses = await env.Statuses.ListAsync();
        var editor = new ContactEditorViewModel(new Contact { Kind = ContactKinds.Person, StatusCode = statuses[0].Code }, statuses, env.Contacts, null, env.Statuses);
        Assert.Equal(statuses.Count + 2, editor.StatusOptions.Count);   // "No status" first, "New status …" last
        Assert.Equal(ContactEditorViewModel.NewStatusCode, editor.StatusOptions[^1].Code);

        var requested = 0;
        editor.NewStatusRequested += (_, _) => requested++;
        editor.StatusCode = ContactEditorViewModel.NewStatusCode;     // the user picks "Neuer Status …"
        Assert.Equal(1, requested);
        Assert.Equal(statuses[0].Code, editor.StatusCode);            // the pseudo entry is never kept

        var version = StatusChanges.Version;
        Assert.Null(await editor.CreateStatusAsync("neu", "Neukunde", "#00838F"));
        Assert.Equal("NEU", editor.StatusCode);
        Assert.Equal(version + 1, StatusChanges.Version);
        Assert.Equal("Neukunde", editor.StatusOptions[^2].Label);
        Assert.Contains(await env.Statuses.ListAsync(), s => s.Code == "NEU" && s.Color == "#00838F");
    }

    [Fact]
    public async Task Creating_reports_unknown_rules_and_duplicates_without_changing_anything()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var statuses = await env.Statuses.ListAsync();
        var editor = new ContactEditorViewModel(new Contact(), statuses, env.Contacts, null, env.Statuses);
        Assert.NotNull(await editor.CreateStatusAsync("", "Ohne Code", "#00838F"));
        Assert.NotNull(await editor.CreateStatusAsync("TOOLONGCODE", "Zu lang", "#00838F"));
        Assert.NotNull(await editor.CreateStatusAsync("XYZ", "", "#00838F"));
        Assert.NotNull(await editor.CreateStatusAsync("XYZ", "Farbe", "rot"));
        Assert.Contains("gibt es schon", await editor.CreateStatusAsync(statuses[0].Code, "Doppelt", "#00838F"));
        Assert.Equal(statuses.Count + 2, editor.StatusOptions.Count);   // "No status" first, "New status …" last
        Assert.Null(editor.StatusCode);
    }

    [Fact]
    public async Task Without_a_status_service_there_is_no_new_status_entry()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var statuses = await env.Statuses.ListAsync();
        var editor = new ContactEditorViewModel(new Contact(), statuses, env.Contacts);
        Assert.Equal(statuses.Count + 1, editor.StatusOptions.Count);   // "No status" first
    }

    [Fact]
    public async Task Code_is_suggested_from_the_label_and_made_unique()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var statuses = await env.Statuses.ListAsync();
        var editor = new ContactEditorViewModel(new Contact(), statuses, env.Contacts, null, env.Statuses);
        Assert.Equal("NEU", editor.SuggestStatusCode("Neukunde"));
        Assert.Equal("", editor.SuggestStatusCode("  "));
        var taken = statuses[0].Code;
        var other = editor.SuggestStatusCode(taken);
        Assert.NotEqual(taken, other);
    }
}

public class BackupMemoryTests
{
    [Theory]
    [InlineData(0, "heute")]
    [InlineData(1, "gestern")]
    [InlineData(9, "vor 9 Tagen")]
    public void Relative_days(int days, string expected) => Assert.Equal(expected, SettingsViewModel.DaysAgo(days));
}

public class QualityPageTests
{
    [Fact]
    public async Task Quality_view_model_shows_score_counts_issues_and_duplicates_of_the_demo_data()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = new QualityViewModel(new DataQualityService(env.Db), new ContactFileService(env.Db));
        await vm.LoadAsync();
        Assert.True(vm.Loaded);
        Assert.InRange(vm.Score, 0, 100);
        Assert.True(vm.ContactCount > 100);
        Assert.NotEmpty(vm.Kinds);
        Assert.All(vm.Kinds, k => Assert.True(k.Count > 0));
        Assert.True(vm.Issues.Count <= QualityViewModel.MaxIssueRows);
        Assert.Equal(L10nScore(vm.Score), vm.ScoreText);
        Assert.NotEqual("", vm.ScoreMeaning);

        var kind = vm.Kinds[0];
        vm.ToggleKind(kind);
        Assert.All(vm.Issues, i => Assert.Equal(kind.Label, i.KindLabel));
        vm.ToggleKind(kind);   // again: no filter
        Assert.DoesNotContain(vm.Kinds, k => k.IsSelected);
    }

    private static string L10nScore(int score) => $"{score} von 100";

    [Fact]
    public async Task Empty_database_has_nothing_to_check()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = new QualityViewModel(new DataQualityService(env.Db), new ContactFileService(env.Db));
        await vm.LoadAsync();
        Assert.True(vm.NoContacts);
        Assert.Equal(100, vm.Score);
        Assert.False(vm.HasIssues);
        Assert.True(vm.NoDuplicates);
    }

    [Fact]
    public async Task Duplicates_are_listed_with_names_and_merge_moves_everything_to_the_kept_contact()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var a = await env.Contacts.CreateAsync(new Contact { Company = "Kessler Werkzeugbau GmbH", LastName = "Kessler", Addresses = { new Address { Zip = "79100", City = "Freiburg" } }, Phones = { new Phone { Number = "0761 111" } } });
        var b = await env.Contacts.CreateAsync(new Contact { Company = "Kessler Werkzeugbau", FirstName = "Anna", LastName = "Kessler", StatusCode = "CUS", Addresses = { new Address { Zip = "79100", City = "Freiburg" } }, Emails = { new Email { Address = "anna@kessler.example.org" } } });
        var quality = new DataQualityService(env.Db);
        var labels = new ContactFileService(env.Db);
        var vm = new QualityViewModel(quality, labels);
        await vm.LoadAsync();
        var group = Assert.Single(vm.Duplicates);
        Assert.Equal(2, group.Contacts.Count);
        Assert.Contains("Firma", group.Reason);
        Assert.Equal("wahrscheinlich", group.ConfidenceText);            // words, not a percentage
        Assert.DoesNotContain("%", group.Header + group.ConfidenceLine);
        Assert.Contains("Gleiche Firma und PLZ bei ", group.Header);     // the reason in plain words, with the names
        Assert.Contains("Anna Kessler", group.Header);
        Assert.True(vm.HasDuplicates);

        var merge = new MergeViewModel(new ContactMergeService(env.Db));
        await merge.InitializeAsync(group.Contacts);
        Assert.Equal(group.Contacts[0].Id, merge.KeepId);
        var firstName = merge.Fields.Single(f => f.Name == "FirstName");
        Assert.False(firstName.IsChoice);                   // only one contact has a first name
        var company = merge.Fields.Single(f => f.Name == "Company");
        Assert.True(company.IsChoice);                      // two different spellings: a real choice
        Assert.Single(company.Cells, c => c.IsSelected);
        var keep = merge.KeepId;
        var other = group.Contacts.First(c => c.Id != keep).Id;
        merge.Choose("Company", other);
        Assert.Single(company.Cells, c => c.IsSelected && c.ContactId == other);

        Assert.True(await merge.MergeAsync());
        var kept = await env.Contacts.GetAsync(keep);
        Assert.Equal("Kessler Werkzeugbau", kept!.Company);          // the chosen spelling
        Assert.Equal("Anna", kept.FirstName);                         // filled from the other contact
        Assert.Single(kept.Emails);                                   // moved over
        Assert.Single(kept.Phones);
        Assert.NotNull((await env.Contacts.GetAsync(other))?.DeletedAt);   // in the recycle bin

        await vm.LoadAsync();
        Assert.True(vm.NoDuplicates);
    }

    [Fact]
    public async Task Merge_refuses_a_plan_without_contacts_and_reports_the_error()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Contact { Company = "Solo AG" });
        var merge = new MergeViewModel(new ContactMergeService(env.Db));
        await merge.InitializeAsync([new ContactLabel(id, "Solo AG", null), new ContactLabel(987654, "Gibt es nicht", null)]);
        Assert.True(merge.HasError);
        Assert.False(await merge.MergeAsync());
        Assert.True(merge.HasError);
    }
}
