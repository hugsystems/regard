using Regard.App.Helpers;
using Regard.App.Services;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Models;
using Regard.Core.Quality;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>The scheduler of the automatic backup: first check after a delay, then repeating, once more at shutdown (bounded).</summary>
public class AutoBackupSchedulerTests
{
    [Fact]
    public async Task First_check_makes_a_backup_the_next_ones_find_nothing_due()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        using var scheduler = new AutoBackupScheduler(env.Auto, TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(30));
        var runs = new List<AutoBackupRun>();
        scheduler.Checked += r => { lock (runs) runs.Add(r); };
        scheduler.Start();
        await ContactTestEnv.WaitForAsync(() => { lock (runs) return runs.Count >= 3; });
        lock (runs)
        {
            Assert.True(runs[0].Ran && runs[0].Ok);
            Assert.All(runs.Skip(1), r => Assert.False(r.Ran));   // daily: not due again within the test
        }
        Assert.Single(BackupRotation.List(env.AutoTarget));
    }

    [Fact]
    public async Task Disabled_scheduler_checks_but_never_backs_up()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        await env.Auto.UpdateAsync(enabled: false);
        using var scheduler = new AutoBackupScheduler(env.Auto, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20));
        var count = 0;
        scheduler.Checked += _ => Interlocked.Increment(ref count);
        scheduler.Start();
        await ContactTestEnv.WaitForAsync(() => Volatile.Read(ref count) >= 2);
        Assert.False(Directory.Exists(env.AutoTarget));
    }

    [Fact]
    public async Task Shutdown_backs_up_when_due_and_does_nothing_when_not()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        using var scheduler = new AutoBackupScheduler(env.Auto, TimeSpan.FromHours(1));   // the timer never fires in this test
        var first = await scheduler.RunAtShutdownAsync();
        Assert.True(first.Ran && first.Ok, first.Message);
        Assert.Single(BackupRotation.List(env.AutoTarget));
        var second = await scheduler.RunAtShutdownAsync();
        Assert.False(second.Ran);
        Assert.Single(BackupRotation.List(env.AutoTarget));
    }

    [Fact]
    public async Task Shutdown_is_bounded_and_never_throws()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        using var scheduler = new AutoBackupScheduler(env.Auto, TimeSpan.FromHours(1));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var run = await scheduler.RunAtShutdownAsync(TimeSpan.Zero);   // no time at all: cancelled at once
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.False(run.Ok);
        // no half-written zip is left behind
        if (Directory.Exists(env.AutoTarget)) Assert.Empty(Directory.EnumerateFiles(env.AutoTarget, "*.tmp"));
    }

    [Fact]
    public async Task Failed_backup_is_reported_to_the_listener_not_thrown()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var blocker = env.OutFile("blocker.txt");
        File.WriteAllText(blocker, "file");
        var broken = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, defaultTarget: Path.Combine(blocker, "sub"));
        using var scheduler = new AutoBackupScheduler(broken, TimeSpan.FromMilliseconds(10), TimeSpan.FromHours(1));
        var tcs = new TaskCompletionSource<AutoBackupRun>();
        scheduler.Checked += r => tcs.TrySetResult(r);
        scheduler.Start();
        var run = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(run.Ran);
        Assert.False(run.Ok);
    }
}

/// <summary>The info bar appears only when the automatic backup needs attention; nothing asks for a backup.</summary>
public class BackupNoticeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task No_bar_when_nothing_ran_yet_when_everything_is_fine_or_when_the_feature_is_off()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var time = new ClockW5(T0);
        var auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, time, env.AutoTarget);
        var vm = new AppNoticesViewModel(new UiPrefs(null), env.Dir, auto, time);
        await vm.RefreshAsync();
        Assert.False(vm.ShowBackupProblem);

        await auto.RunNowAsync();
        time.Now = T0.AddDays(2);
        await vm.RefreshAsync();
        Assert.False(vm.ShowBackupProblem);

        time.Now = T0.AddDays(10);
        await auto.UpdateAsync(enabled: false);
        await vm.RefreshAsync();
        Assert.False(vm.ShowBackupProblem);
    }

    [Fact]
    public async Task Bar_shows_the_error_of_a_failed_run_with_the_requested_wording()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var blocker = env.OutFile("blocker.txt");
        File.WriteAllText(blocker, "file");
        var time = new ClockW5(T0);
        var auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, time, Path.Combine(blocker, "sub"));
        await auto.RunIfDueAsync();
        var vm = new AppNoticesViewModel(new UiPrefs(null), env.Dir, auto, time);
        await vm.RefreshAsync();
        Assert.True(vm.ShowBackupProblem);
        Assert.StartsWith("Automatische Sicherung fehlgeschlagen: ", vm.BackupProblemMessage);
        Assert.True(vm.BackupProblemMessage.Length > "Automatische Sicherung fehlgeschlagen: ".Length);
    }

    [Fact]
    public async Task Bar_shows_when_the_last_success_is_older_than_three_days_and_goes_after_a_new_backup()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var time = new ClockW5(T0);
        var auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, time, env.AutoTarget);
        await auto.RunNowAsync();
        var vm = new AppNoticesViewModel(new UiPrefs(null), env.Dir, auto, time);
        time.Now = T0.AddDays(3).AddHours(1);
        await vm.RefreshAsync();
        Assert.True(vm.ShowBackupProblem);
        Assert.Contains("3 Tage", vm.BackupProblemMessage);

        await auto.RunNowAsync();
        await vm.RefreshAsync();
        Assert.False(vm.ShowBackupProblem);
    }

    [Fact]
    public void Old_reminder_texts_and_the_setup_button_are_gone_from_the_resources()
    {
        Assert.DoesNotContain("Notice.BackupNever", L10n.All.Keys);
        Assert.DoesNotContain("Notice_SetupBackup.Content", L10n.All.Keys);
        Assert.DoesNotContain("Notice_Snooze.Content", L10n.All.Keys);
        Assert.DoesNotContain(L10n.All, kv => kv.Value.Contains("Richte eine Sicherung ein"));
    }
}

public class SettingsAutoBackupTests
{
    [Fact]
    public async Task Defaults_are_on_ten_and_the_suggested_folder_and_load_shows_the_last_result()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        await vm.LoadAsync();
        Assert.True(vm.AutoEnabled);
        Assert.Equal(10, vm.AutoKeep);
        Assert.Equal(env.AutoTarget, vm.AutoTarget);
        Assert.Equal("Noch keine Sicherung erstellt.", vm.LastBackupText);
        Assert.False(vm.HasLastResult);
        Assert.Equal("BW", vm.HolidayRegion);
    }

    [Fact]
    public async Task Toggle_target_and_keep_are_stored()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        var changed = 0;
        vm.AutoBackupChanged += () => changed++;
        Assert.True(await vm.SetAutoEnabledAsync(false));
        Assert.True(await vm.SetAutoKeepAsync(3));
        var other = env.OutFile("woanders");
        Assert.True(await vm.SetAutoTargetAsync(other));
        Assert.Equal(3, changed);

        var s = await env.Auto.GetSettingsAsync();
        Assert.False(s.Enabled);
        Assert.Equal(3, s.Keep);
        Assert.Equal(Path.GetFullPath(other), s.Target);
    }

    [Fact]
    public async Task A_target_inside_the_data_folder_or_a_wrong_number_shows_an_error_and_keeps_the_old_value()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        await vm.LoadAsync();
        Assert.False(await vm.SetAutoTargetAsync(Path.Combine(env.Dir, "sicherungen")));
        Assert.True(vm.MessageIsError);
        Assert.Contains("Datenordner", vm.Message);
        Assert.Equal(env.AutoTarget, vm.AutoTarget);

        Assert.False(await vm.SetAutoKeepAsync(0));
        Assert.Equal(10, vm.AutoKeep);
        Assert.False(await vm.SetAutoKeepAsync(101));
        Assert.Equal(10, vm.AutoKeep);
    }

    [Fact]
    public async Task Backup_now_goes_to_the_target_rotates_and_shows_date_and_result()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var time = new ClockW5(new DateTimeOffset(2026, 12, 21, 10, 5, 0, TimeSpan.Zero));
        var auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, time, env.AutoTarget);
        var vm = new SettingsViewModel(DataLocation.FromDirectory(env.Dir), env.Backup, auto, env.Holidays, "9.9.9", time);
        await vm.SetAutoKeepAsync(2);

        for (var i = 0; i < 3; i++)
        {
            Assert.True(await vm.BackupNowAsync());
            time.Now = time.Now.AddMinutes(1);
        }
        Assert.Equal(2, BackupRotation.List(env.AutoTarget).Count);
        Assert.Contains("heute", vm.LastBackupText);
        Assert.Contains("regard-backup-2026-12-21_100700.zip", vm.LastResultText);   // new names carry the seconds
        Assert.False(vm.LastResultIsError);
        Assert.NotNull(vm.LastBackupFile);
    }

    [Fact]
    public async Task Backup_now_into_an_unwritable_target_shows_the_error_in_the_page_and_in_the_result()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var blocker = env.OutFile("blocker.txt");
        File.WriteAllText(blocker, "file");
        var auto = new AutoBackupService(env.Db, DataLocation.FromDirectory(env.Dir), env.Backup, defaultTarget: Path.Combine(blocker, "sub"));
        var vm = new SettingsViewModel(DataLocation.FromDirectory(env.Dir), env.Backup, auto, env.Holidays);
        Assert.False(await vm.BackupNowAsync());
        Assert.True(vm.MessageIsError);
        Assert.StartsWith("Die Sicherung ist fehlgeschlagen", vm.Message);
        Assert.True(vm.LastResultIsError);
        Assert.StartsWith("Letztes Ergebnis: fehlgeschlagen", vm.LastResultText);
    }

    [Fact]
    public async Task Holiday_region_is_stored_and_unknown_codes_are_refused()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        await vm.SetHolidayRegionAsync("NW");
        Assert.Equal("NW", vm.HolidayRegion);
        Assert.Equal("NW", await env.Holidays.GetRegionAsync());
        await Assert.ThrowsAsync<RegardValidationException>(() => vm.SetHolidayRegionAsync("XX"));
        Assert.Equal(16, SettingsViewModel.HolidayRegions.Count);
        Assert.Equal("Baden-Württemberg", SettingsViewModel.HolidayRegions[0].Name);
    }
}

public class QualityIgnoreAndCategoryTests
{
    private static async Task<(ContactTestEnv Env, QualityViewModel Vm)> Prepared()
    {
        var env = await ContactTestEnv.CreateAsync(demo: false);
        // one wrong value (invalid email), one incomplete (no email), one with only care hints
        await env.Contacts.CreateAsync(new Contact { LastName = "Falsch", FirstName = "A", StatusCode = "CUS", Company = "Falsch GmbH",
            Emails = { new Email { Address = "kaputt" } }, Phones = { new Phone { Number = "0761 111222" } }, Addresses = { new Address { Zip = "79100", City = "Freiburg" } } });
        await env.Contacts.CreateAsync(new Contact { LastName = "Ohne", FirstName = "B", StatusCode = "CUS",
            Phones = { new Phone { Number = "0761 333444" } }, Addresses = { new Address { Zip = "79100", City = "Freiburg" } } });
        var vm = new QualityViewModel(new DataQualityService(env.Db), new ContactFileService(env.Db));
        return (env, vm);
    }

    [Fact]
    public async Task Data_quality_and_care_hints_are_two_lists_and_the_rows_sort_by_severity_then_name()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        Assert.All(vm.Issues, i => Assert.False(i.IsCareHint));
        Assert.Equal(["Falsch", "Ohne"], vm.Issues.Select(i => i.DisplayName.Split(',')[0]).Distinct().ToArray());   // "falsch" (3) before "unvollständig" (2)
        Assert.Equal(3, vm.Issues[0].Weight);
        Assert.Equal("falsch", vm.Issues[0].SeverityLabel);
        Assert.Equal(vm.Issues.Select(i => i.Weight).OrderByDescending(w => w), vm.Issues.Select(i => i.Weight));
        Assert.StartsWith("Datenqualität (", vm.IssuesTabText);
        Assert.StartsWith("Pflegehinweise (", vm.CareTabText);
        Assert.Equal(vm.IssueTotal, vm.Issues.Count);
    }

    [Fact]
    public async Task Detail_column_shows_company_and_phone_not_the_issue_text_again()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        var row = vm.Issues.First(i => i.Kind == QualityIssueKind.InvalidEmail);
        Assert.Equal("Falsch GmbH · 0761 111222", row.ContactInfo);
        Assert.DoesNotContain("kaputt", row.ContactInfo);
        Assert.Contains("kaputt", row.Detail);                                  // the tooltip keeps the issue text
        var noCompany = vm.Issues.First(i => i.Kind == QualityIssueKind.MissingEmail);
        Assert.Equal("0761 333444", noCompany.ContactInfo);

        // the second line under the kind never repeats the kind; it only shows what the kind does not say
        Assert.Equal("", noCompany.SubText);
        Assert.False(noCompany.HasSubText);
        Assert.Contains("kaputt", row.SubText);
        Assert.DoesNotContain(vm.Issues, i => i.SubText.Equals(i.KindLabel, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(vm.Issues, i => i.SubText is "unvollständig" or "falsch" or "Schönheitsfehler");
    }

    [Fact]
    public void Company_equal_to_the_display_name_is_not_repeated()
    {
        var row = new IssueRow(1, "Muster GmbH", QualityIssueKind.MissingEmail, "E-Mail fehlt", "Keine E-Mail-Adresse", "Muster GmbH", "0761 1", 2, false, false);
        Assert.Equal("0761 1", row.ContactInfo);
        Assert.Equal("–", (row with { Phone = null }).ContactInfo);
        Assert.Equal("Diesen Hinweis für diesen Kontakt nicht mehr anzeigen", row.IgnoreTip);
        Assert.Equal("Diesen Hinweis für diesen Kontakt wieder anzeigen", (row with { Ignored = true }).IgnoreTip);
    }

    [Fact]
    public async Task Ignore_removes_the_row_lifts_the_score_offers_undo_and_can_be_shown_again()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        var before = vm.Score;
        var row = vm.Issues.First(i => i.Kind == QualityIssueKind.InvalidEmail);

        await vm.IgnoreAsync(row);
        Assert.DoesNotContain(vm.Issues, i => i.Kind == QualityIssueKind.InvalidEmail);
        Assert.True(vm.Score > before);
        Assert.True(vm.HasUndo);
        Assert.Contains("wird ignoriert", vm.UndoMessage);
        Assert.True(vm.HasIgnored);
        Assert.Equal("Ignorierte anzeigen (1)", vm.IgnoredText);

        vm.ShowIgnored = true;
        await vm.LoadAsync();
        var ignored = Assert.Single(vm.Issues, i => i.Ignored);
        Assert.Contains("(ignoriert)", ignored.KindText);
        Assert.Equal("Wieder anzeigen", ignored.IgnoreText);
        Assert.Equal(vm.Issues.Count(i => !i.Ignored), vm.Issues.Count - 1);
        Assert.Equal(ignored, vm.Issues[^1]);   // ignored rows come last

        await vm.UnignoreAsync(ignored);
        Assert.False(vm.HasIgnored);
        Assert.Equal(before, vm.Score);
        Assert.Contains(vm.Issues, i => i.Kind == QualityIssueKind.InvalidEmail && !i.Ignored);
    }

    [Fact]
    public async Task Undo_takes_the_ignore_back()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        var before = vm.Score;
        await vm.IgnoreAsync(vm.Issues.First(i => i.Kind == QualityIssueKind.MissingEmail));
        await vm.UndoIgnoreAsync();
        Assert.False(vm.HasUndo);
        Assert.Equal(before, vm.Score);
        Assert.Contains(vm.Issues, i => i.Kind == QualityIssueKind.MissingEmail);
    }

    [Fact]
    public async Task Filter_chips_have_an_all_state_and_clicking_the_selected_chip_returns_to_all()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        Assert.True(vm.AllSelected);
        var chip = vm.Kinds.First(k => k.Kind == QualityIssueKind.InvalidEmail);
        vm.ToggleKind(chip);
        Assert.True(chip.IsSelected);
        Assert.False(vm.AllSelected);
        Assert.All(vm.Issues, i => Assert.Equal(QualityIssueKind.InvalidEmail, i.Kind));
        vm.ToggleKind(chip);
        Assert.False(chip.IsSelected);
        Assert.True(vm.AllSelected);
        vm.ToggleKind(chip);
        vm.SelectAll();
        Assert.True(vm.AllSelected);
        Assert.DoesNotContain(vm.Kinds, k => k.IsSelected);
        Assert.Contains("(", chip.ChipText);
    }

    [Fact]
    public async Task Explanation_names_weights_bands_and_the_numbers_and_the_checked_time_is_shown()
    {
        var (env, vm) = await Prepared();
        using var _ = env;
        await vm.LoadAsync();
        // plain words: no weights, no division, no bands; the numbers of this check are in it
        Assert.Contains("ein fehlendes Telefon zählt mehr als eine fehlende E-Mail", vm.ScoreExplanation);
        Assert.DoesNotContain("durch 4", vm.ScoreExplanation);
        Assert.DoesNotContain("Gewicht", vm.ScoreExplanation);
        Assert.DoesNotContain("ab 95", vm.ScoreExplanation);
        Assert.Contains("2 von", vm.ScoreExplanation);
        Assert.StartsWith("Zuletzt geprüft: ", vm.CheckedText);
        var now = new DateTimeOffset(2026, 12, 21, 14, 32, 0, TimeSpan.Zero);
        Assert.Equal("Zuletzt geprüft: 14:32", QualityViewModel.CheckedAtText(now, now.AddHours(1)));
        Assert.Equal("Zuletzt geprüft: 20.12.2026 14:32", QualityViewModel.CheckedAtText(now.AddDays(-1), now));
    }

    [Fact]
    public async Task Demo_data_with_a_quarter_of_the_contacts_incomplete_is_not_very_good()
    {
        using var env = await ContactTestEnv.CreateAsync();   // the fictional demo data
        var vm = new QualityViewModel(new DataQualityService(env.Db), new ContactFileService(env.Db));
        await vm.LoadAsync();
        Assert.True(vm.ContactsWithIssues > 0);
        var share = vm.ContactsWithIssues / (double)vm.ContactCount;
        if (share > 0.05) Assert.NotEqual(QualityBand.VeryGood, QualityKinds.BandOf(vm.Score));
        Assert.Equal(QualityViewModel.MeaningOf(vm.Score), vm.ScoreMeaning);
    }
}

public class CalendarHolidayTests
{
    [Fact]
    public async Task Days_know_weekends_and_the_holidays_of_the_chosen_state()
    {
        using var env = new PbEnv();
        var holidays = new HolidayService(env.Db);
        var vm = new CalendarViewModel(env.Activities, env.Lookup, env.Time, holidays);
        await vm.SetModeAsync(CalendarViewMode.Week);
        await vm.ShowDayAsync(new DateTime(2026, 12, 24));
        await vm.SetModeAsync(CalendarViewMode.Week);

        var week = vm.Days;   // Mon 21.12. .. Sun 27.12.2026
        Assert.Equal(7, week.Count);
        Assert.Null(week[0].HolidayName);
        Assert.Equal("1. Weihnachtstag", week[4].HolidayName);       // Fri 25.12.
        Assert.Equal("2. Weihnachtstag", week[5].HolidayName);       // Sat 26.12.: holiday and weekend
        Assert.True(week[5].IsWeekend && week[5].IsHoliday && week[5].IsOffDay);
        Assert.True(week[6].IsWeekend && !week[6].IsHoliday);
        Assert.False(week[1].IsOffDay);
    }

    [Fact]
    public async Task Changing_the_state_changes_the_marked_days_after_a_reload()
    {
        using var env = new PbEnv();
        var holidays = new HolidayService(env.Db);
        var vm = new CalendarViewModel(env.Activities, env.Lookup, env.Time, holidays);
        await vm.ShowDayAsync(new DateTime(2026, 6, 4));
        Assert.Equal("Fronleichnam", vm.Days.Single().HolidayName);   // Baden-Württemberg by default
        await holidays.SetRegionAsync("NI");
        await vm.ReloadAsync();
        Assert.Null(vm.Days.Single().HolidayName);
    }

    [Fact]
    public async Task Without_the_service_the_default_state_BW_is_used()
    {
        using var env = new PbEnv();
        var vm = new CalendarViewModel(env.Activities, env.Lookup, env.Time);
        await vm.ShowDayAsync(new DateTime(2026, 6, 4));
        Assert.Equal("Fronleichnam", vm.Days.Single().HolidayName);
    }

    [Fact]
    public void Short_items_are_laid_out_forty_minutes_high_so_a_two_line_title_fits_and_neighbours_do_not_overlap()
    {
        Assert.Equal(40, TimeGridLayout.MinHeightMinutes);
        static ActivityRow Row(long id, string subject, int h, int m, int eh, int em) =>
            new(new Activity { Id = id, Subject = subject, Type = ActivityTypes.Call, Start = PbEnv.At(12, 21, h, m), End = PbEnv.At(12, 21, eh, em) },
                new Dictionary<long, ContactLabel>());
        var a = Row(1, "Rückfrage zum Angebot AG-1234 Kessler", 9, 0, 9, 30);
        var b = Row(2, "Nächster", 9, 30, 10, 0);
        var placed = TimeGridLayout.Place([a, b]);
        Assert.All(placed, p => Assert.Equal(40, p.HeightMinutes));
        Assert.Equal(2, placed[0].Columns);   // 09:00-09:40 and 09:30: side by side instead of overlapping
    }
}

public class ContactsListW5bTests
{
    [Fact]
    public async Task Status_chips_show_counts_and_all_is_selected_until_a_chip_is()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        Assert.True(vm.AllStatusSelected);
        Assert.Equal("Alle (400)", vm.AllChipText);
        Assert.Equal(400, vm.Chips.Sum(c => c.Count) + vm.Rows.Count(r => r.StatusCode == null));
        var anw = vm.Chips.First(c => c.Code == "CUS");
        Assert.Equal($"Kunde ({anw.Count})", anw.ChipText);

        anw.IsSelected = true;
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == anw.Count && !vm.AllStatusSelected);
        // the counts of the other chips stay those of the search without the status filter (computed beside the list refresh)
        await ContactTestEnv.WaitForAsync(() => vm.Chips.First(c => c.Code == "PRO").Count > 0 && vm.AllChipText == "Alle (400)");

        vm.SelectAllStatuses();
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 400);
        Assert.True(vm.AllStatusSelected);
    }

    [Fact]
    public async Task Counts_follow_the_search_text()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        vm.SearchText = "kessler";
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count > 0 && vm.Rows.Count < 400 && vm.AllChipText == $"Alle ({vm.Rows.Count})");
        Assert.Equal($"Alle ({vm.Rows.Count})", vm.AllChipText);
        Assert.Equal(vm.Rows.Count, vm.Chips.Sum(c => c.Count) + vm.Rows.Count(r => r.StatusCode == null));
    }

    [Fact]
    public async Task The_person_column_never_shows_the_company_name()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Nur Firma GmbH" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Meier", FirstName = "Anna", Company = "Meier AG" });
        var rows = await env.Search.SearchAsync(new ContactQuery());
        var firmOnly = rows.Single(r => r.Company == "Nur Firma GmbH");
        Assert.Equal("", firmOnly.PersonName);
        Assert.Equal("Nur Firma GmbH", firmOnly.DisplayName);
        Assert.Equal("–", ContactFormat.Dash(firmOnly.PersonName));
        Assert.Equal("Meier, Anna", rows.Single(r => r.Company == "Meier AG").PersonName);
    }
}

public class W5bResourceTests
{
    [Fact]
    public void Every_new_key_exists_and_nothing_reads_as_a_missing_key()
    {
        var keys = new[]
        {
            "Notice.BackupFailed", "Notice.BackupOld", "Notice_OpenSettings.Content", "Settings_AutoHeader.Text", "Settings_AutoToggle.Header", "Settings_AutoTarget.Text",
            "Settings_AutoChange.Content", "Settings_AutoOpen.Content", "Settings_AutoKeep.Header", "Settings_AutoHint.Text", "Settings.AutoResultOk", "Settings.AutoResultError",
            "Settings_CalendarHeader.Text", "Settings_HolidayRegion.Header", "Settings_HolidayHint.Text", "Calendar.Holiday", "Calendar.Legend.OffDay",
            "Quality_Explain.Content", "Quality.ScoreExplanation", "Quality.CheckedAt", "Quality.Ignore", "Quality.Unignore", "Quality_Undo.Content", "Quality.Severity.1",
            "Quality.Severity.2", "Quality.Severity.3", "Contacts_MenuDelete.Text", "Contacts_More.AutomationProperties.Name", "Contacts.AllChip", "Quality_TabCare.Text",
        };
        Assert.All(keys, k => Assert.DoesNotContain("[", L10n.Get(k).Substring(0, 1)));
        Assert.Contains("USB-Stick, ein NAS oder ein Netzlaufwerk", L10n.Get("Settings_AutoHint.Text"));
        Assert.DoesNotContain("Cloud", L10n.Get("Settings_AutoHint.Text"));   // a cloud folder is warned against, not recommended
    }

    private static string Source(string relative, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Regard.App", relative)));

    [Fact]
    public void The_demo_badge_is_not_the_accent_color_and_the_title_bar_row_has_a_top_margin()
    {
        var xaml = Source("MainWindow.xaml");
        Assert.DoesNotContain("AccentFillColorSecondaryBrush", xaml);
        Assert.Contains("SystemFillColorCautionBackgroundBrush", xaml);
        // centred in a 48 px row: the 20 px logo / badge always have at least 8 px above them, whatever the top margin of the window is
        Assert.Contains("x:Name=\"TitleBarGrid\" Grid.Row=\"0\" Height=\"48\"", xaml);
        Assert.Matches(@"Margin=""16,0,0,0"" VerticalAlignment=""Center""", xaml);
    }

    [Fact]
    public void Delete_sits_in_the_overflow_menu_and_the_sort_arrow_is_a_chevron_glyph()
    {
        var xaml = Source(Path.Combine("Views", "ContactsPage.xaml"));
        Assert.DoesNotContain("<Button x:Uid=\"Contacts_Delete\"", xaml);
        Assert.Contains("<MenuFlyoutItem x:Uid=\"Contacts_MenuDelete\"", xaml);
        Assert.Contains("x:Uid=\"Contacts_Edit\"", xaml);
        var code = Source(Path.Combine("Views", "ContactsPage.xaml.cs"));
        Assert.DoesNotContain("▲", code);
        Assert.DoesNotContain("▼", code);
        Assert.Contains(((char)0xE70E).ToString(), code);   // Fluent ChevronUp
    }

    [Fact]
    public void The_calendar_now_line_uses_the_accent_color_so_red_stays_for_overdue()
    {
        var code = Source(Path.Combine("Views", "CalendarPage.xaml.cs"));
        var line = code.Split('\n').First(l => l.Contains("nowLine = new Border"));
        Assert.Contains("AccentFillColorDefaultBrush", line);
        Assert.DoesNotContain("D32F2F", line);
    }
}
