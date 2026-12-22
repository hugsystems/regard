using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core.Quality;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>Clarity and restore: plain words in the data-care page, the welcome line, backup list and restart arguments.</summary>
public class DataCareWordingTests
{
    [Theory]
    [InlineData(95, "sehr wahrscheinlich")]
    [InlineData(90, "sehr wahrscheinlich")]
    [InlineData(80, "wahrscheinlich")]
    [InlineData(70, "wahrscheinlich")]
    [InlineData(60, "möglich")]
    public void Confidence_is_said_in_words(int confidence, string words) => Assert.Equal(words, DuplicateRow.ConfidenceWords(confidence));

    [Fact]
    public void Duplicate_header_names_the_people_and_turns_the_name_around()
    {
        var group = new DuplicateRow("Gleiche E-Mail-Adresse", 90,
            [new ContactLabel(1, "Maier, Anna", null), new ContactLabel(2, "Meier, Anna", "Meier GmbH")]);
        Assert.Equal("Gleiche E-Mail-Adresse bei Anna Maier und Anna Meier", group.Header);
        Assert.Equal("Doppelt: sehr wahrscheinlich", group.ConfidenceLine);
    }

    [Fact]
    public void Combined_reasons_read_as_one_sentence_and_long_groups_are_shortened()
    {
        var many = new DuplicateRow("Gleiche E-Mail-Adresse + Gleiche Telefonnummer", 90,
            [new ContactLabel(1, "A, Anna", null), new ContactLabel(2, "B, Ben", null), new ContactLabel(3, "C, Cora", null), new ContactLabel(4, "D, Dan", null), new ContactLabel(5, "E, Eva", null)]);
        Assert.Equal("Gleiche E-Mail-Adresse und gleiche Telefonnummer bei Anna A, Ben B und 3 weitere", many.Header);
        Assert.Equal("Firma Müller", DuplicateRow.NaturalName("Firma Müller"));   // no comma: a company name stays
    }

    [Fact]
    public void The_info_lines_of_a_quality_row_never_repeat_the_kind_or_the_severity()
    {
        var missing = new IssueRow(1, "Muster", QualityIssueKind.MissingEmail, "E-Mail fehlt", "Keine E-Mail-Adresse", null, null, 2, false, false);
        Assert.False(missing.HasSubText);
        Assert.DoesNotContain("unvollständig", missing.RowName);
        Assert.DoesNotContain("Keine E-Mail-Adresse", missing.RowName);
        var invalid = new IssueRow(1, "Muster", QualityIssueKind.InvalidPhone, "Telefonnummer ungültig", "Telefonnummer „12“ ist nicht plausibel", null, null, 3, false, false);
        Assert.Equal("Telefonnummer „12“ ist nicht plausibel", invalid.SubText);
        var care = new IssueRow(1, "Muster", QualityIssueKind.NoHistoryForYears, "Seit Jahren kein Verlauf", "Letzter Verlaufseintrag: 03.2019", null, null, 1, false, true);
        Assert.Equal("Letzter Verlaufseintrag: 03.2019", care.SubText);
    }
}

public class WelcomeLineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_welcome_line_is_short_has_no_path_and_shows_only_on_the_contacts_page_until_closed()
    {
        var vm = new AppNoticesViewModel(new UiPrefs(null), @"C:\Users\Anna\AppData\Local\Regard\Daten", null, new ClockW5(T0));
        Assert.Equal("Deine Daten liegen auf diesem PC. Regard sichert sie jeden Tag automatisch.", vm.FirstStartMessage);
        Assert.DoesNotContain("Users", vm.FirstStartMessage);
        Assert.Contains(@"C:\Users\Anna\AppData\Local\Regard\Daten", vm.FirstStartTooltip);

        Assert.True(vm.ShowFirstStartBar);
        vm.OnContactsPage = false;
        Assert.False(vm.ShowFirstStartBar);       // other pages never show it
        vm.OnContactsPage = true;
        Assert.True(vm.ShowFirstStartBar);
        vm.DismissFirstStart();
        Assert.False(vm.ShowFirstStartBar);       // gone for good
        vm.OnContactsPage = false;
        vm.OnContactsPage = true;
        Assert.False(vm.ShowFirstStartBar);
    }

    [Fact]
    public void A_closed_welcome_stays_closed_after_a_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), "regard-welcome-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = new AppNoticesViewModel(new UiPrefs(path), "x", null, new ClockW5(T0));
            Assert.True(first.ShowFirstStartBar);
            first.DismissFirstStart();
            Assert.False(new AppNoticesViewModel(new UiPrefs(path), "x", null, new ClockW5(T0)).ShowFirstStartBar);
        }
        finally { File.Delete(path); }
    }
}

public class RestartMechanismTests
{
    [Fact]
    public void The_restart_waits_for_the_old_process_and_drops_one_off_options()
    {
        var args = RestartArguments.ForRestart(["--demo-reset", "--page", "settings", "--capture", "x.png"], 4711);
        Assert.Equal(["--demo", "--page", "settings", "--wait-for-pid", "4711"], args);
        Assert.Equal(4711, RestartArguments.WaitProcessId(args));
        // a restarted instance that restarts again carries no old wait option
        Assert.Equal(["--demo", "--wait-for-pid", "99"], RestartArguments.ForRestart(args.Where(a => a != "--page" && a != "settings"), 99));
        Assert.Null(RestartArguments.WaitProcessId(["--demo"]));
        Assert.Null(RestartArguments.WaitProcessId(["--wait-for-pid", "abc"]));
    }

    [Fact]
    public void Waiting_for_a_process_that_does_not_exist_returns_at_once()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        RestartArguments.WaitForProcess(int.MaxValue - 1, TimeSpan.FromSeconds(20));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Waiting_ends_when_the_process_ends()
    {
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!;
        var wait = Task.Run(() => RestartArguments.WaitForProcess(child.Id, TimeSpan.FromSeconds(20)));
        Assert.True(await Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(15))) == wait);
    }
}

public class BackupListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_size_is_readable()
    {
        Assert.Equal("1 KB", BackupFileRow.FormatSize(10));
        Assert.Equal("340 KB", BackupFileRow.FormatSize(340 * 1024));
        Assert.Equal("2,5 MB", BackupFileRow.FormatSize((long)(2.5 * 1024 * 1024)));
        Assert.Equal("1,50 GB", BackupFileRow.FormatSize((long)(1.5 * 1024 * 1024 * 1024)));
    }

    [Fact]
    public async Task Settings_lists_the_backups_of_the_target_newest_first_with_a_restore_name_per_row()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        Directory.CreateDirectory(env.AutoTarget);
        foreach (var name in new[] { "regard-backup-2026-12-19_0800.zip", "regard-backup-2026-12-21_0900.zip", "regard-backup-2026-12-20_0800.zip" })
            await File.WriteAllBytesAsync(Path.Combine(env.AutoTarget, name), new byte[2048]);
        await File.WriteAllBytesAsync(Path.Combine(env.AutoTarget, "regard-backup-2026-12-21_091500.zip"), new byte[2048]);   // new names carry the seconds
        await File.WriteAllTextAsync(Path.Combine(env.AutoTarget, "notizen.txt"), "x");   // foreign files are not listed

        var vm = env.NewSettings(time: new ClockW5(Now));
        await vm.LoadAsync();

        Assert.True(vm.HasBackups);
        Assert.False(vm.NoBackups);
        Assert.Equal(["regard-backup-2026-12-21_091500.zip", "regard-backup-2026-12-21_0900.zip", "regard-backup-2026-12-20_0800.zip", "regard-backup-2026-12-19_0800.zip"],
            vm.Backups.Select(b => b.Name).ToArray());
        Assert.Equal("heute · 2 KB", vm.Backups[0].InfoText);
        Assert.Equal("gestern · 2 KB", vm.Backups[2].InfoText);
        Assert.Equal("21.12.2026, 09:15 Uhr", vm.Backups[0].DateText);
        Assert.Equal("Sicherung vom 21.12.2026, 09:15 Uhr wiederherstellen", vm.Backups[0].RestoreName);
        Assert.Equal(env.AutoTarget, vm.RestorePickerFolder);
    }

    [Fact]
    public async Task No_backups_yet_means_an_empty_list_and_no_start_folder_for_the_picker()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        await vm.LoadAsync();
        Assert.True(vm.NoBackups);
        Assert.Null(vm.RestorePickerFolder);
    }

    [Fact]
    public async Task A_row_restores_that_backup_and_the_old_data_stay_as_a_copy()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Regard.Core.Models.Contact { Company = "Alt" });
        var vm = env.NewSettings(time: new ClockW5(Now));
        Assert.True(await vm.BackupNowAsync());
        Assert.Single(vm.Backups);
        await env.Contacts.DeleteAsync(id);

        Assert.True(await vm.RestoreBackupAsync(vm.Backups[0].Path));
        var copies = Directory.EnumerateDirectories(Path.GetDirectoryName(env.Dir)!, Path.GetFileName(env.Dir) + ".pre-restore-*").ToList();
        Assert.Single(copies);   // the data before the restore: kept (30 days)
        var reopened = Regard.Core.Data.RegardDatabase.Open(env.Dir);
        Assert.Null((await new ContactService(reopened).GetAsync(id))!.DeletedAt);
    }

    [Fact]
    public async Task Warnings_of_the_core_target_check_are_shown_for_a_cloud_folder_and_the_same_disk()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings();
        await vm.LoadAsync();
        // the test target lies next to the data folder: same disk
        Assert.Contains(vm.TargetWarnings, w => w.StartsWith("Liegt auf derselben Festplatte wie deine Daten"));

        Assert.True(await vm.SetAutoTargetAsync(env.OutFile("OneDrive") + Path.DirectorySeparatorChar + "Regard-Sicherungen"));
        Assert.True(vm.HasTargetWarnings);
        Assert.Contains(vm.TargetWarnings, w => w == "Dieser Ordner wird mit OneDrive synchronisiert. Deine Sicherungen sind unverschlüsselt und landen dann in der Cloud.");
    }
}

public class CalendarScrollTests
{
    [Theory]
    [InlineData(true, 14, 13)]    // today in view, 14:xx: starts one hour before
    [InlineData(true, 6, 6)]      // never above the grid
    [InlineData(true, 21, 7)]     // after the grid: 07:00
    [InlineData(true, 3, 7)]      // before the grid: 07:00
    [InlineData(false, 14, 7)]    // another week: 07:00
    public void The_grid_opens_at_the_current_hour_or_at_seven(bool todayInView, int hour, int expected) =>
        Assert.Equal(expected, TimeGridLayout.FirstVisibleHour(todayInView, new DateTime(2026, 12, 21, hour, 30, 0)));
}

public class PurgeDialogNoteTests
{
    private static Regard.Core.Backup.AutoBackupSettings Settings(bool enabled, int keep, int hours) =>
        new(enabled, "x", keep, hours, null, null, null, null);

    [Fact]
    public void The_note_says_how_long_older_backups_still_hold_the_contact()
    {
        Assert.Equal("Ältere Sicherungen enthalten diesen Kontakt noch, bis sie durch neue ersetzt werden (bis zu 10 Tage).", BackupWording.PurgeNote(Settings(true, 10, 24), plural: false));
        Assert.Equal("Ältere Sicherungen enthalten diese Kontakte noch, bis sie durch neue ersetzt werden (bis zu 14 Tage).", BackupWording.PurgeNote(Settings(true, 7, 48), plural: true));
        Assert.Equal(1, BackupWording.DaysUntilReplaced(Settings(true, 1, 6)));   // at least one day
    }

    [Fact]
    public void Without_the_automatic_backup_the_note_does_not_promise_a_time()
    {
        var text = BackupWording.PurgeNote(Settings(false, 10, 24), plural: false);
        Assert.DoesNotContain("Tage", text);
        Assert.Contains("Sicherungen enthalten diesen Kontakt noch", text);
    }
}

public class DuplicateGroupIgnoreTests
{
    private static async Task<(ContactTestEnv Env, QualityViewModel Vm)> TwoLookAlikesAsync()
    {
        var env = await ContactTestEnv.CreateAsync(demo: false);
        await env.Contacts.CreateAsync(new Regard.Core.Models.Contact { Company = "Kessler Werkzeugbau GmbH", LastName = "Kessler", Addresses = { new Regard.Core.Models.Address { Zip = "79100", City = "Freiburg" } } });
        await env.Contacts.CreateAsync(new Regard.Core.Models.Contact { Company = "Kessler Werkzeugbau", FirstName = "Anna", LastName = "Kessler", Addresses = { new Regard.Core.Models.Address { Zip = "79100", City = "Freiburg" } } });
        return (env, new QualityViewModel(new DataQualityService(env.Db), new ContactFileService(env.Db)));
    }

    [Fact]
    public async Task Ignoring_a_group_hides_it_offers_undo_and_it_can_be_shown_and_taken_back()
    {
        var (env, vm) = await TwoLookAlikesAsync();
        using var _ = env;
        await vm.LoadAsync();
        var group = Assert.Single(vm.Duplicates);
        Assert.Equal("Gruppe ignorieren", group.IgnoreText);
        Assert.Equal("Diese Kontakte nicht mehr als mögliche doppelte Kontakte anzeigen", group.IgnoreTip);

        await vm.IgnoreGroupAsync(group);
        Assert.Empty(vm.Duplicates);
        Assert.True(vm.NoDuplicates);
        Assert.True(vm.HasUndo);
        Assert.Contains("nicht mehr als mögliche doppelte Kontakte", vm.UndoMessage);
        Assert.True(vm.HasIgnoredGroups);
        Assert.Equal("Ignorierte Gruppen anzeigen (1)", vm.IgnoredGroupsText);

        vm.ShowIgnored = true;                       // "Ignorierte Gruppen anzeigen"
        await ContactTestEnv.WaitForAsync(() => vm.Duplicates.Count == 1);
        var shown = vm.Duplicates[0];
        Assert.True(shown.Ignored);
        Assert.Equal("Wieder anzeigen", shown.IgnoreText);
        Assert.True(shown.RowOpacity < 1);

        await vm.UnignoreGroupAsync(shown);
        vm.ShowIgnored = false;
        await ContactTestEnv.WaitForAsync(() => vm.Duplicates.Count == 1 && !vm.Duplicates[0].Ignored);
        Assert.False(vm.HasIgnoredGroups);
    }

    [Fact]
    public async Task Undo_after_ignoring_a_group_brings_it_back()
    {
        var (env, vm) = await TwoLookAlikesAsync();
        using var _ = env;
        await vm.LoadAsync();
        await vm.IgnoreGroupAsync(vm.Duplicates[0]);
        Assert.Empty(vm.Duplicates);
        await vm.UndoIgnoreAsync();
        Assert.Single(vm.Duplicates);
        Assert.False(vm.HasUndo);
    }
}
