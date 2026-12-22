using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>Fixed local clock: Monday 2026-12-21 10:00 (+01:00).</summary>
public sealed class FixedTime : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.FromHours(1));
    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");
}

/// <summary>Real Core services on a database in a temp folder (never real data), plus the view models of package P-B.</summary>
public sealed class PbEnv : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "regard-app-pb-" + Guid.NewGuid().ToString("N"));
    public TimeProvider Time { get; } = new FixedTime();
    public RegardDatabase Db { get; }
    public ContactService Contacts { get; }
    public ContactSearch Search { get; }
    public ActivityService Activities { get; }
    public HistoryService History { get; }
    public AttachmentService Attachments { get; }
    public ContactFileService Lookup { get; }

    public PbEnv()
    {
        Db = RegardDatabase.Open(Dir);
        Contacts = new ContactService(Db, Time);
        Search = new ContactSearch(Db);
        Activities = new ActivityService(Db, Time);
        History = new HistoryService(Db, Time);
        Attachments = new AttachmentService(Db, Time);
        Lookup = new ContactFileService(Db);
    }

    public CalendarViewModel Calendar() => new(Activities, Lookup, Time);
    public TasksViewModel Tasks() => new(Activities, Lookup);
    public ActivityEditorViewModel Editor() => new(Activities, Attachments, Search, Lookup, Time);
    public ActivityCompleteViewModel Complete() => new(Activities);
    public HistoryTabViewModel HistoryTab() => new(History, Attachments);
    public HistoryEntryEditorViewModel HistoryEditor() => new(History, Attachments, Time);
    public ActivityTabViewModel ActivityTab() => new(Activities, Lookup);
    public ContactFilesViewModel Files() => new(Lookup, Attachments);

    public static DateTimeOffset At(int month, int day, int hour = 9, int minute = 0, int year = 2026) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(1));

    public Task<long> Contact(string last, string? company = null) => Contacts.CreateAsync(new Contact { LastName = last, Company = company });

    public async Task<long> Activity(string subject, DateTimeOffset start, DateTimeOffset? end = null, string type = ActivityTypes.Meeting,
        bool allDay = false, params long[] contacts)
    {
        var a = new Activity { Subject = subject, Start = start, End = end, Type = type, AllDay = allDay };
        a.ContactIds.AddRange(contacts);
        return await Activities.CreateAsync(a);
    }

    public string File(string name, string content = "x")
    {
        var path = Path.Combine(Dir, "src-" + Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch (IOException) { }
    }
}

public class CalendarMathTests
{
    private static readonly DateTime Today = new(2026, 12, 21);   // a Monday

    [Fact]
    public void Month_range_covers_full_weeks_starting_on_monday()
    {
        var (start, days) = CalendarMath.Range(CalendarViewMode.Month, Today);
        Assert.Equal(new DateTime(2026, 11, 30), start);
        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.Equal(35, days);
    }

    [Fact]
    public void Week_and_day_ranges_and_shifting()
    {
        Assert.Equal((new DateTime(2026, 12, 21), 7), CalendarMath.Range(CalendarViewMode.Week, new DateTime(2026, 12, 27)));
        Assert.Equal((new DateTime(2026, 12, 23), 1), CalendarMath.Range(CalendarViewMode.Day, new DateTime(2026, 12, 23, 15, 0, 0)));
        Assert.Equal(new DateTime(2027, 1, 1), CalendarMath.Shift(CalendarViewMode.Month, Today, 1));
        Assert.Equal(new DateTime(2026, 12, 14), CalendarMath.Shift(CalendarViewMode.Week, Today, -1));
    }

    [Fact]
    public void Titles_are_german()
    {
        Assert.Equal("Dezember 2026", CalendarMath.Title(CalendarViewMode.Month, Today));
        Assert.Equal("Montag, 21. Dezember 2026", CalendarMath.Title(CalendarViewMode.Day, Today));
        Assert.StartsWith("KW 52:", CalendarMath.Title(CalendarViewMode.Week, Today));
    }
}

public class TimeGridLayoutTests
{
    private static ActivityRow Row(string subject, int startHour, int startMin, int endHour, int endMin) =>
        new(new Activity
        {
            Id = 1, Subject = subject, Start = PbEnv.At(12, 21, startHour, startMin), End = PbEnv.At(12, 21, endHour, endMin),
        }, new Dictionary<long, ContactLabel>());

    [Fact]
    public void Single_item_is_placed_by_time_and_length()
    {
        var p = Assert.Single(TimeGridLayout.Place(new[] { Row("a", 9, 30, 11, 0) }));
        Assert.Equal((9.5 - 6) * 60, p.TopMinutes);
        Assert.Equal(90, p.HeightMinutes);
        Assert.Equal((0, 1), (p.Column, p.Columns));
    }

    [Fact]
    public void Overlapping_items_stand_side_by_side_and_later_ones_use_the_full_width_again()
    {
        var placed = TimeGridLayout.Place(new[]
        {
            Row("a", 9, 0, 10, 30), Row("b", 10, 0, 11, 0), Row("c", 9, 20, 10, 0), Row("later", 13, 0, 14, 0),
        });
        var by = placed.ToDictionary(p => p.Row.Subject);
        // a (9:00-10:30) overlaps c (9:20-10:00, 40 minutes: the minimum height) and b (10:00-11:00); c and b do not overlap each other: two columns are enough
        Assert.Equal(2, by["a"].Columns);
        Assert.Equal(0, by["a"].Column);
        Assert.Equal(1, by["c"].Column);
        Assert.Equal(1, by["b"].Column);
        Assert.Equal((0, 1), (by["later"].Column, by["later"].Columns));
    }

    [Fact]
    public void Items_outside_the_visible_hours_are_clamped_and_short_items_get_a_minimum_height()
    {
        var early = Assert.Single(TimeGridLayout.Place(new[] { Row("early", 4, 0, 5, 0) }));
        Assert.Equal(0, early.TopMinutes);
        Assert.Equal(TimeGridLayout.MinHeightMinutes, early.HeightMinutes);
        var late = Assert.Single(TimeGridLayout.Place(new[] { Row("late", 21, 0, 22, 0) }));
        Assert.Equal((TimeGridLayout.LastHour - TimeGridLayout.FirstHour) * 60 - TimeGridLayout.MinHeightMinutes, late.TopMinutes);
        var tiny = Assert.Single(TimeGridLayout.Place(new[] { Row("tiny", 9, 0, 9, 5) }));
        Assert.Equal(TimeGridLayout.MinHeightMinutes, tiny.HeightMinutes);
    }
}

public class ActivityRowTests
{
    private static ActivityRow Row(DateTimeOffset start, DateTimeOffset? end, bool allDay = false) =>
        new(new Activity { Subject = "x", Start = start, End = end, AllDay = allDay }, new Dictionary<long, ContactLabel>());

    [Fact]
    public void An_end_at_midnight_belongs_to_the_previous_day()
    {
        var overnight = Row(PbEnv.At(12, 21, 22), PbEnv.At(12, 22, 0));
        Assert.Equal(new DateTime(2026, 12, 21), overnight.LastDay);
        Assert.False(overnight.CoversDay(new DateTime(2026, 12, 22)));

        var multi = Row(PbEnv.At(12, 21, 8), PbEnv.At(12, 23, 17));
        Assert.True(multi.CoversDay(new DateTime(2026, 12, 22)));
        Assert.True(multi.CoversDay(new DateTime(2026, 12, 23)));
        Assert.False(multi.CoversDay(new DateTime(2026, 12, 24)));
        Assert.False(multi.CoversDay(new DateTime(2026, 12, 20)));
    }

    [Fact]
    public void Texts_are_german_and_all_day_has_no_time()
    {
        var timed = Row(PbEnv.At(12, 21, 9, 30), PbEnv.At(12, 21, 10, 30));
        Assert.Equal("09:30", timed.TimeText);
        Assert.Equal("Mo 21.12.2026, 09:30", timed.DateTimeText);
        var allDay = Row(PbEnv.At(12, 21, 0), PbEnv.At(12, 21, 23, 59), allDay: true);
        Assert.Equal("Ganztägig", allDay.TimeText);
        Assert.Equal("Mo 21.12.2026", allDay.DateTimeText);
    }
}

public class CalendarViewModelTests
{
    [Fact]
    public async Task Month_view_marks_today_and_places_activities_on_their_days()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster", "Muster GmbH");
        await env.Activity("Besprechung", PbEnv.At(12, 21, 14), PbEnv.At(12, 21, 15), contacts: c);
        await env.Activity("Früh", PbEnv.At(12, 21, 9, 30), PbEnv.At(12, 21, 10), ActivityTypes.Call);
        await env.Activity("Messe", PbEnv.At(12, 22, 0), PbEnv.At(12, 24, 23, 59), allDay: true);
        await env.Activity("Nächster Monat", PbEnv.At(1, 5, 9, year: 2027), PbEnv.At(1, 5, 10, year: 2027));

        var vm = env.Calendar();
        await vm.InitializeAsync();
        Assert.Equal("Dezember 2026", vm.Title);
        Assert.Equal(35, vm.Days.Count);
        var today = Assert.Single(vm.Days, d => d.IsToday);
        Assert.Equal(new DateTime(2026, 12, 21), today.Date);
        Assert.Equal(new[] { "09:30", "14:00" }, today.Items.Select(i => i.TimeText));
        Assert.Equal("Muster, Muster GmbH", today.Items[1].ContactText.Replace(" (", ", ").TrimEnd(')'));
        Assert.All(vm.Days.Where(d => d.Date.Month == 11), d => Assert.False(d.InPeriod));

        // the all-day item spanning three days shows on each of them, first in the list
        foreach (var day in new[] { 22, 23, 24 })
            Assert.Contains(vm.Days.Single(d => d.Date == new DateTime(2026, 12, day)).Items, i => i.Subject == "Messe");
        Assert.DoesNotContain(vm.Days.Single(d => d.Date == new DateTime(2026, 12, 25)).Items, i => i.Subject == "Messe");
        Assert.DoesNotContain(vm.Days.SelectMany(d => d.Items), i => i.Subject == "Nächster Monat");
    }

    [Fact]
    public async Task Week_and_day_views_split_banner_and_timed_items_and_navigation_works()
    {
        using var env = new PbEnv();
        await env.Activity("Messe", PbEnv.At(12, 22, 0), PbEnv.At(12, 23, 23, 59), allDay: true);
        await env.Activity("Termin", PbEnv.At(12, 22, 11), PbEnv.At(12, 22, 12));

        var vm = env.Calendar();
        await vm.SetModeAsync(CalendarViewMode.Week);
        Assert.Equal(7, vm.Days.Count);
        var tuesday = vm.Days.Single(d => d.Date == new DateTime(2026, 12, 22));
        Assert.Equal(new[] { "Messe" }, tuesday.BannerItems.Select(i => i.Subject));
        Assert.Equal(new[] { "Termin" }, tuesday.TimedItems.Select(i => i.Subject));

        await vm.NextAsync();
        Assert.Equal(new DateTime(2026, 12, 28), vm.Anchor);
        await vm.ShowTodayAsync();
        Assert.Equal(new DateTime(2026, 12, 21), vm.Anchor);

        await vm.ShowDayAsync(new DateTime(2026, 12, 22));
        Assert.Equal(CalendarViewMode.Day, vm.Mode);
        Assert.Single(vm.Days);
        Assert.Equal(2, vm.Days[0].Items.Count);
        Assert.Equal("Dienstag, 22. Dezember 2026", vm.Title);
    }

    [Fact]
    public async Task Reload_shows_changes_made_after_the_first_load()
    {
        using var env = new PbEnv();
        var vm = env.Calendar();
        await vm.InitializeAsync();
        Assert.All(vm.Days, d => Assert.Empty(d.Items));
        await env.Activity("Neu", PbEnv.At(12, 30, 9), PbEnv.At(12, 30, 10));
        await vm.ReloadAsync();
        Assert.Single(vm.Days.SelectMany(d => d.Items));
    }
}

public class TasksViewModelTests
{
    [Fact]
    public async Task Open_activities_are_grouped_overdue_today_next_7_days_later_and_done_ones_are_left_out()
    {
        using var env = new PbEnv();
        await env.Activity("alt", PbEnv.At(12, 18, 9), type: ActivityTypes.Task);
        await env.Activity("heute früh", PbEnv.At(12, 21, 8), type: ActivityTypes.Task);
        await env.Activity("heute spät", PbEnv.At(12, 21, 17), type: ActivityTypes.Task);
        await env.Activity("morgen", PbEnv.At(12, 22, 9), type: ActivityTypes.Call);
        await env.Activity("in 7 Tagen", PbEnv.At(12, 28, 20));
        await env.Activity("in 8 Tagen", PbEnv.At(12, 29, 9));
        var done = await env.Activity("erledigt", PbEnv.At(12, 21, 9), type: ActivityTypes.Task);
        await env.Activities.CompleteAsync(done, "fertig");

        var vm = env.Tasks();
        await vm.InitializeAsync();
        Assert.Equal(new[] { "Überfällig", "Heute", "Nächste 7 Tage", "Später" }, vm.Groups.Select(g => g.Title));
        Assert.Equal(new[] { 1, 2, 2, 1 }, vm.Groups.Select(g => g.Items.Count));
        Assert.Equal(new[] { "heute früh", "heute spät" }, vm.Groups[1].Items.Select(i => i.Subject));
        Assert.Equal("Heute (2)", vm.Groups[1].Header);
        Assert.Equal(6, vm.OpenCount);
        Assert.Equal("6 offene Termine und Aufgaben", vm.OpenText);
        Assert.False(vm.IsEmpty);
    }

    [Fact]
    public async Task Empty_groups_are_left_out_and_the_page_reports_empty()
    {
        using var env = new PbEnv();
        var vm = env.Tasks();
        await vm.InitializeAsync();
        Assert.Empty(vm.Groups);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Completing_removes_the_task_from_the_list_and_writes_history()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var id = await env.Activity("Rückruf", PbEnv.At(12, 21, 9), type: ActivityTypes.Call, contacts: c);
        var tasks = env.Tasks();
        await tasks.InitializeAsync();
        var row = tasks.Groups.Single().Items.Single();

        var complete = env.Complete();
        complete.Initialize(row);
        Assert.Equal(HistoryTypes.Call, complete.HistoryType);
        Assert.Contains("Anruf", complete.InfoText);
        complete.ResultText = "Angebot kommt Freitag";
        await complete.CompleteAsync();

        await tasks.InitializeAsync();
        Assert.True(tasks.IsEmpty);
        var entry = Assert.Single(await env.History.GetForContactAsync(c));
        Assert.Equal((HistoryTypes.Call, "Rückruf", "Angebot kommt Freitag"), (entry.Type, entry.Subject, entry.Details));
        Assert.Equal(id, entry.ActivityId);
    }

    [Theory]
    [InlineData(ActivityTypes.Call, HistoryTypes.Call)]
    [InlineData(ActivityTypes.Meeting, HistoryTypes.Meeting)]
    [InlineData(ActivityTypes.Task, HistoryTypes.Task)]
    public void History_type_is_preselected_from_the_activity_type(string activityType, string historyType) =>
        Assert.Equal(historyType, ActivityCompleteViewModel.HistoryTypeFor(activityType));
}

public class ActivityEditorViewModelTests
{
    [Fact]
    public async Task New_activity_needs_a_subject_and_an_end_after_the_start()
    {
        using var env = new PbEnv();
        var vm = env.Editor();
        vm.InitializeNew(new DateTime(2026, 12, 22, 9, 0, 0));
        Assert.False(vm.IsEdit);
        Assert.Equal("Neuer Termin", vm.DialogTitle);
        Assert.Equal(new DateTime(2026, 12, 22, 10, 0, 0), vm.EndDate + vm.EndTime);

        Assert.False(await vm.SaveAsync());
        Assert.Equal("Bitte gib einen Betreff ein.", vm.Error);
        Assert.True(vm.HasError);

        vm.Subject = "Test";
        vm.EndTime = TimeSpan.FromHours(8);
        Assert.False(await vm.SaveAsync());
        Assert.Equal("Das Ende darf nicht vor dem Beginn liegen.", vm.Error); // the message comes from ActivityService
        Assert.Empty(await env.Activities.GetRangeAsync(PbEnv.At(12, 1), PbEnv.At(12, 31)));
    }

    [Fact]
    public void Moving_the_start_keeps_the_duration()
    {
        using var env = new PbEnv();
        var vm = env.Editor();
        vm.InitializeNew(new DateTime(2026, 12, 22, 9, 0, 0));
        vm.EndTime = new TimeSpan(10, 30, 0);          // 90 minutes
        vm.StartTime = new TimeSpan(14, 0, 0);
        Assert.Equal(new TimeSpan(15, 30, 0), vm.EndTime);
        vm.StartDate = new DateTime(2026, 12, 24);
        Assert.Equal(new DateTime(2026, 12, 24), vm.EndDate);
        vm.StartTime = new TimeSpan(23, 0, 0);          // pushes the end over midnight
        Assert.Equal(new DateTime(2026, 12, 25), vm.EndDate);
        Assert.Equal(new TimeSpan(0, 30, 0), vm.EndTime);
    }

    [Fact]
    public async Task Saving_creates_the_activity_with_contacts_and_attachments_and_notifies()
    {
        using var env = new PbEnv();
        var c1 = await env.Contact("Muster", "Muster GmbH");
        var c2 = await env.Contact("Beispiel");
        var notified = 0;
        void Handler() => notified++;
        ActivityChanges.Changed += Handler;
        try
        {
            var vm = env.Editor();
            vm.InitializeNew(new DateTime(2026, 12, 22, 9, 0, 0));
            vm.Subject = "  Vor-Ort-Termin ";
            vm.Type = ActivityTypes.Meeting;
            vm.Priority = Priorities.High;
            vm.Location = "Werk 2";
            vm.Details = "Maschine prüfen";

            var found = await vm.SuggestContactsAsync("muster");
            var muster = Assert.Single(found);
            Assert.Equal(c1, muster.Id);
            vm.AddContact(muster);
            vm.AddContact(muster);   // twice: still one link
            Assert.Empty(await vm.SuggestContactsAsync("muster"));   // already linked
            vm.AddContact((await vm.SuggestContactsAsync("beispiel")).Single());

            Assert.True(vm.Attachments.AddFile(env.File("plan.txt", "abc")));
            Assert.False(vm.Attachments.AddFile(Path.Combine(env.Dir, "missing.txt")));

            Assert.True(await vm.SaveAsync());
            Assert.True(notified >= 1);   // static event: other tests running in parallel may raise it too
            Assert.True(vm.IsEdit);

            var saved = (await env.Activities.GetRangeAsync(PbEnv.At(12, 22, 0), PbEnv.At(12, 23, 0))).Single();
            Assert.Equal(("Vor-Ort-Termin", Priorities.High, "Werk 2", "Maschine prüfen"), (saved.Subject, saved.Priority, saved.Location, saved.Details));
            Assert.Equal(new[] { c1, c2 }, saved.ContactIds.OrderBy(x => x).ToArray());
            Assert.Equal(PbEnv.At(12, 22, 9), saved.Start);
            Assert.Equal(PbEnv.At(12, 22, 10), saved.End);
            var file = Assert.Single(await env.Attachments.ListAsync(OwnerTypes.Activity, saved.Id));
            Assert.Equal("plan.txt", file.FileName);
            Assert.True(File.Exists(env.Attachments.GetFullPath(file)));
        }
        finally { ActivityChanges.Changed -= Handler; }
    }

    [Fact]
    public async Task Editing_loads_everything_and_saves_changes_including_attachment_removal()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var id = await env.Activity("Alt", PbEnv.At(12, 22, 9), PbEnv.At(12, 22, 10), contacts: c);
        var kept = await env.Attachments.AddAsync(OwnerTypes.Activity, id, env.File("a.txt"));
        var removed = await env.Attachments.AddAsync(OwnerTypes.Activity, id, env.File("b.txt"));

        var vm = env.Editor();
        Assert.True(await vm.InitializeEditAsync(id));
        Assert.True(vm.IsEdit);
        Assert.Equal("Termin bearbeiten", vm.DialogTitle);
        Assert.Equal("Alt", vm.Subject);
        Assert.Equal("Muster", Assert.Single(vm.Contacts).Text);
        Assert.Equal(2, vm.Attachments.Items.Count);

        vm.Subject = "Neu";
        vm.RemoveContact(vm.Contacts[0]);
        vm.Attachments.Remove(vm.Attachments.Items.Single(i => i.Existing!.Id == removed.Id));
        // nothing happens before saving
        Assert.Equal(2, (await env.Attachments.ListAsync(OwnerTypes.Activity, id)).Count);
        Assert.True(await vm.SaveAsync());

        var after = (await env.Activities.GetAsync(id))!;
        Assert.Equal("Neu", after.Subject);
        Assert.Empty(after.ContactIds);
        var files = await env.Attachments.ListAsync(OwnerTypes.Activity, id);
        Assert.Equal(kept.Id, Assert.Single(files).Id);
        Assert.False(File.Exists(env.Attachments.GetFullPath(removed)));
    }

    [Fact]
    public async Task Cancelling_leaves_files_and_rows_untouched()
    {
        using var env = new PbEnv();
        var id = await env.Activity("Alt", PbEnv.At(12, 22, 9), PbEnv.At(12, 22, 10));
        var vm = env.Editor();
        await vm.InitializeEditAsync(id);
        vm.Attachments.AddFile(env.File("neu.txt"));
        Assert.True(vm.Attachments.HasChanges);
        // the dialog is closed without SaveAsync
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.Activity, id));
        Assert.False(Directory.Exists(env.Db.AttachmentsDir) && Directory.GetFiles(env.Db.AttachmentsDir).Length > 0);
    }

    [Fact]
    public async Task All_day_items_are_stored_from_midnight_to_midnight_after_the_last_day_and_keep_completion_state()
    {
        using var env = new PbEnv();
        var vm = env.Editor();
        vm.InitializeNew(new DateTime(2026, 12, 22, 14, 0, 0), allDay: true);
        vm.Subject = "Messe";
        vm.EndDate = new DateTime(2026, 12, 23);
        Assert.True(await vm.SaveAsync());
        var saved = (await env.Activities.GetAsync(vm.Id))!;
        Assert.True(saved.AllDay);
        Assert.Equal(PbEnv.At(12, 22, 0), saved.Start);
        Assert.Equal(PbEnv.At(12, 24, 0), saved.End);   // exclusive end: 00:00 of the day after the last day (23.12.)

        vm.EndDate = new DateTime(2026, 12, 21);
        Assert.False(await vm.SaveAsync());   // end day before start day

        await env.Activities.CompleteAsync(saved.Id, "ok");
        var again = env.Editor();
        await again.InitializeEditAsync(saved.Id);
        Assert.True(again.IsDone);
        Assert.Equal(new DateTime(2026, 12, 23), again.EndDate);   // the editor shows the last day, not the exclusive end
        again.Subject = "Messe 2";
        Assert.True(await again.SaveAsync());
        Assert.True((await env.Activities.GetAsync(saved.Id))!.IsDone);   // editing does not reopen it
    }

    [Fact]
    public async Task Prefilled_contact_and_a_deleted_activity_are_handled()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var labels = await env.Lookup.GetLabelsAsync(new[] { c });
        var vm = env.Editor();
        vm.InitializeNew(new DateTime(2026, 12, 22, 9, 0, 0), contacts: labels.Values);
        Assert.Equal(c, Assert.Single(vm.Contacts).Id);
        Assert.False(await vm.InitializeEditAsync(424242));
    }
}

public class AttachmentListEditorTests
{
    [Fact]
    public async Task Add_rejects_missing_files_folders_and_duplicates_and_apply_copies_the_files()
    {
        using var env = new PbEnv();
        var id = await env.Activity("x", PbEnv.At(12, 22, 9));
        var editor = new AttachmentListEditor();
        var file = env.File("brief.txt", "hello");
        Assert.True(editor.AddFile(file));
        Assert.False(editor.AddFile(file));
        Assert.False(editor.AddFile(Path.GetDirectoryName(file)!));
        Assert.False(editor.AddFile(""));
        Assert.Equal(1, editor.AddFiles(new[] { env.File("zwei.txt"), Path.Combine(env.Dir, "nope.txt") }));
        Assert.Equal(new[] { "brief.txt", "zwei.txt" }, editor.Items.Select(i => i.Name));
        Assert.All(editor.Items, i => Assert.True(i.IsPending));
        Assert.Equal("5 B", editor.Items[0].SizeText);

        Assert.Equal(2, await editor.ApplyAsync(env.Attachments, OwnerTypes.Activity, id));
        Assert.Equal(2, (await env.Attachments.ListAsync(OwnerTypes.Activity, id)).Count);
    }
}

public class HistoryViewModelTests
{
    [Fact]
    public async Task History_is_newest_first_filterable_and_shows_attachments()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var other = await env.Contact("Andere");
        var h1 = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Call, OccurredAt = PbEnv.At(12, 1), Subject = "Anruf alt" });
        await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Note, OccurredAt = PbEnv.At(12, 15), Subject = "Notiz neu", Details = "Details" });
        await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Call, OccurredAt = PbEnv.At(12, 10), Subject = "Anruf mittel" });
        await env.History.AddAsync(new HistoryEntry { ContactId = other, Type = HistoryTypes.Call, OccurredAt = PbEnv.At(12, 20), Subject = "Fremd" });
        await env.Attachments.AddAsync(OwnerTypes.History, h1, env.File("angebot.pdf"));

        var vm = env.HistoryTab();
        Assert.True(vm.IsEmpty);
        await vm.LoadAsync(c);
        Assert.Equal(new[] { "Notiz neu", "Anruf mittel", "Anruf alt" }, vm.Entries.Select(e => e.Subject));
        Assert.False(vm.IsEmpty);
        Assert.True(vm.Entries[0].HasDetails);
        var withFile = vm.Entries[2];
        Assert.True(withFile.HasAttachments);
        Assert.Equal("angebot.pdf", withFile.Attachments.Single().Name);
        Assert.Equal("Anruf · 01.12.2026, 09:00", withFile.MetaText);

        Assert.Equal(9, vm.Filters.Count);   // all + eight types
        vm.SelectedFilter = vm.Filters.Single(f => f.Type == HistoryTypes.Call);
        await vm.ReloadAsync();
        Assert.Equal(new[] { "Anruf mittel", "Anruf alt" }, vm.Entries.Select(e => e.Subject));

        await vm.DeleteAsync(vm.Entries[1]);
        await vm.ReloadAsync();
        Assert.Equal(new[] { "Anruf mittel" }, vm.Entries.Select(e => e.Subject));
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.History, h1));
    }

    [Fact]
    public async Task Entry_editor_validates_saves_edits_and_attaches_files()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var vm = env.HistoryEditor();
        vm.InitializeNew(c, new[] { env.File("mail.eml") });
        Assert.Equal("Eintrag hinzufügen", vm.DialogTitle);
        Assert.Single(vm.Attachments.Items);   // dropped before the dialog opened
        Assert.Equal(new DateTime(2026, 12, 21), vm.Date);
        Assert.Equal(new TimeSpan(10, 0, 0), vm.EntryTime);

        Assert.False(await vm.SaveAsync());
        Assert.Equal("Bitte gib einen Betreff ein.", vm.Error);

        vm.Subject = "Angebot gesendet";
        vm.Type = HistoryTypes.Email;
        vm.Details = "Per Mail";
        Assert.True(await vm.SaveAsync());
        var entry = Assert.Single(await env.History.GetForContactAsync(c));
        Assert.Equal((HistoryTypes.Email, "Angebot gesendet", "Per Mail"), (entry.Type, entry.Subject, entry.Details));
        Assert.Equal(PbEnv.At(12, 21, 10), entry.OccurredAt);
        Assert.Single(await env.Attachments.ListAsync(OwnerTypes.History, entry.Id));

        var edit = env.HistoryEditor();
        Assert.True(await edit.InitializeEditAsync(entry.Id));
        Assert.Equal("Eintrag bearbeiten", edit.DialogTitle);
        Assert.Single(edit.Attachments.Items);
        edit.Subject = "Angebot erneut gesendet";
        edit.Attachments.Remove(edit.Attachments.Items[0]);
        Assert.True(await edit.SaveAsync());
        var changed = (await env.History.GetAsync(entry.Id))!;
        Assert.Equal("Angebot erneut gesendet", changed.Subject);
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.History, entry.Id));
        Assert.False(await env.HistoryEditor().InitializeEditAsync(999999));
    }
}

public class ContactTabsViewModelTests
{
    [Fact]
    public async Task Activity_tab_lists_open_first_by_start_and_done_newest_first()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        await env.Activity("spät", PbEnv.At(12, 30, 9), contacts: c);
        await env.Activity("früh", PbEnv.At(12, 22, 9), contacts: c);
        var d1 = await env.Activity("erledigt 1", PbEnv.At(12, 10, 9), type: ActivityTypes.Task, contacts: c);
        await env.Activities.CompleteAsync(d1, "ok");
        await env.Activity("fremd", PbEnv.At(12, 23, 9));

        var vm = env.ActivityTab();
        await vm.LoadAsync(c);
        Assert.Equal(new[] { "früh", "spät" }, vm.Open.Select(r => r.Subject));
        Assert.Equal(new[] { "erledigt 1" }, vm.Done.Select(r => r.Subject));
        Assert.Equal("ok", vm.Done[0].Result);
        Assert.True(vm.HasOpen && vm.HasDone && !vm.IsEmpty);

        await vm.LoadAsync(0);
        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Open);
    }

    [Fact]
    public async Task Files_tab_lists_attachments_of_history_and_activities_with_their_source()
    {
        using var env = new PbEnv();
        var c = await env.Contact("Muster");
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Letter, OccurredAt = PbEnv.At(12, 1), Subject = "Brief" });
        await env.Attachments.AddAsync(OwnerTypes.History, h, env.File("brief.txt", "1234567"));
        var a = await env.Activity("Termin", PbEnv.At(12, 28, 9), contacts: c);
        await env.Attachments.AddAsync(OwnerTypes.Activity, a, env.File("agenda.txt"));

        var vm = env.Files();
        Assert.True(vm.IsEmpty);
        await vm.LoadAsync(c);
        Assert.Equal(new[] { "agenda.txt", "brief.txt" }, vm.Files.Select(f => f.Name));
        Assert.Equal("Termin: Termin", vm.Files[0].OwnerText);
        Assert.Equal("Verlauf: Brief", vm.Files[1].OwnerText);
        Assert.Equal("01.12.2026 · 7 B", vm.Files[1].MetaText);
        Assert.All(vm.Files, f => Assert.True(File.Exists(f.FullPath)));
        Assert.False(vm.IsEmpty);
    }
}

/// <summary>Guards against typos in resource keys of the P-B code and XAML (a missing key shows as "[key]" in the UI).</summary>
public class ResourceKeyTests
{
    private static string RepoRoot([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    private static IEnumerable<string> PbSourceFiles()
    {
        var app = Path.Combine(RepoRoot(), "src", "Regard.App");
        var files = new List<string>();
        string[] viewNames = { "ActivityEditorDialog", "CompleteActivityDialog", "ActivityDialogs", "ActivityMenus", "CalendarPage", "TasksPage" };
        foreach (var n in viewNames) files.AddRange(Directory.GetFiles(Path.Combine(app, "Views"), n + ".*"));
        files.AddRange(Directory.GetFiles(Path.Combine(app, "Views", "Parts"), "*.*").Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml")));
        foreach (var n in new[] { "Activity*", "Attachment*", "History*", "ContactFiles*", "Calendar*", "Tasks*" })
            files.AddRange(Directory.GetFiles(Path.Combine(app, "ViewModels"), n + ".cs"));
        return files.Distinct();
    }

    [Fact]
    public void Every_code_key_exists()
    {
        var missing = new List<string>();
        foreach (var file in PbSourceFiles().Where(f => f.EndsWith(".cs")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "L10n\\.(?:Get|Format)\\(\\s*\"([^\"]+)\"\\s*[,)]"))
                if (!L10n.All.ContainsKey(m.Groups[1].Value)) missing.Add(Path.GetFileName(file) + ": " + m.Groups[1].Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_xaml_uid_has_at_least_one_resource()
    {
        var missing = new List<string>();
        foreach (var file in PbSourceFiles().Where(f => f.EndsWith(".xaml")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "x:Uid=\"([^\"]+)\""))
                if (!L10n.All.Keys.Any(k => k.StartsWith(m.Groups[1].Value + ".", StringComparison.Ordinal))) missing.Add(Path.GetFileName(file) + ": " + m.Groups[1].Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Dynamic_task_group_keys_exist()
    {
        foreach (var bucket in new[] { TaskBucket.Overdue, TaskBucket.Today, TaskBucket.Next7Days, TaskBucket.Later })
            Assert.NotEqual("[Tasks.Group." + bucket + "]", TasksViewModel.TitleOf(bucket));
    }
}
