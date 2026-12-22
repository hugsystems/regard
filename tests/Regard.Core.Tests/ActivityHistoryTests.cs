namespace Regard.Core.Tests;

public class ActivityServiceTests
{
    // Test clock: 2026-06-10 10:00 +02:00 (Wednesday)
    private static DateTimeOffset At(int month, int day, int hour = 9) => new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(2));

    private static async Task<long> Add(TestEnv env, string subject, DateTimeOffset start, string type = ActivityTypes.Task, bool allDay = false, params long[] contacts)
    {
        var a = new Activity { Type = type, Subject = subject, Start = start, End = start.AddHours(1), AllDay = allDay };
        a.ContactIds.AddRange(contacts);
        return await env.Activities.CreateAsync(a);
    }

    [Fact]
    public async Task Crud_with_linked_contacts()
    {
        using var env = new TestEnv();
        var c1 = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var c2 = await env.Contacts.CreateAsync(new Contact { LastName = "B" });
        var id = await env.Activities.CreateAsync(new Activity
        {
            Type = ActivityTypes.Meeting, Subject = "Vor-Ort-Termin", Details = "d", Location = "Werk", Priority = Priorities.High,
            Start = At(6, 12), End = At(6, 12, 11), ContactIds = { c1, c2 },
        });
        var a = (await env.Activities.GetAsync(id))!;
        Assert.Equal("Vor-Ort-Termin", a.Subject);
        Assert.Equal(Priorities.High, a.Priority);
        Assert.Equal(At(6, 12), a.Start);
        Assert.Equal(new[] { c1, c2 }, a.ContactIds.OrderBy(x => x).ToArray());
        Assert.Null(a.DoneAt);

        a.Subject = "Geändert";
        a.ContactIds.Remove(c2);
        await env.Activities.UpdateAsync(a);
        var b = (await env.Activities.GetAsync(id))!;
        Assert.Equal("Geändert", b.Subject);
        Assert.Equal(new[] { c1 }, b.ContactIds.ToArray());

        Assert.Single(await env.Activities.GetForContactAsync(c1));
        Assert.Empty(await env.Activities.GetForContactAsync(c2));

        await env.Activities.DeleteAsync(id);
        Assert.Null(await env.Activities.GetAsync(id));
    }

    [Fact]
    public async Task Range_query_returns_overlapping_activities_in_start_order()
    {
        using var env = new TestEnv();
        await Add(env, "before", At(5, 30));
        await Add(env, "in2", At(6, 3, 15));
        await Add(env, "in1", At(6, 2));
        await Add(env, "after", At(6, 20));
        // starts before the range but ends inside it
        await env.Activities.CreateAsync(new Activity { Subject = "overlap", Start = At(5, 31, 22), End = At(6, 1, 3) });
        var list = await env.Activities.GetRangeAsync(At(6, 1, 0), At(6, 8, 0));
        Assert.Equal(new[] { "overlap", "in1", "in2" }, list.Select(a => a.Subject).ToArray());
    }

    [Fact]
    public async Task Task_buckets_overdue_today_next7_later_exclude_done()
    {
        using var env = new TestEnv(); // now = 2026-06-10 10:00
        var contact = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        await Add(env, "yesterday", At(6, 9));
        await Add(env, "today-early", At(6, 10, 8));        // earlier today: counts as today, not overdue
        await Add(env, "today-allday", At(6, 10, 0), allDay: true);
        await Add(env, "tomorrow", At(6, 11));
        await Add(env, "in7", At(6, 17, 23));
        await Add(env, "in8", At(6, 18));
        var done = await Add(env, "done-yesterday", At(6, 8), contacts: contact);
        await env.Activities.CompleteAsync(done, "ok");

        string[] Names(IReadOnlyList<Activity> l) => l.Select(a => a.Subject).ToArray();
        Assert.Equal(new[] { "yesterday" }, Names(await env.Activities.GetTasksAsync(TaskBucket.Overdue)));
        Assert.Equal(new[] { "today-allday", "today-early" }, Names(await env.Activities.GetTasksAsync(TaskBucket.Today)));
        Assert.Equal(new[] { "tomorrow", "in7" }, Names(await env.Activities.GetTasksAsync(TaskBucket.Next7Days)));
        Assert.Equal(new[] { "in8" }, Names(await env.Activities.GetTasksAsync(TaskBucket.Later)));
        Assert.Equal(6, (await env.Activities.GetTasksAsync(TaskBucket.Open)).Count);
    }

    [Fact]
    public async Task Complete_creates_history_per_contact_and_carries_attachments()
    {
        using var env = new TestEnv();
        var c1 = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var c2 = await env.Contacts.CreateAsync(new Contact { LastName = "B" });
        var actId = await Add(env, "Angebot besprechen", At(6, 10, 9), ActivityTypes.Meeting, false, c1, c2);
        var att = await env.Attachments.AddAsync(OwnerTypes.Activity, actId, env.WriteFile("Angebot.pdf", "pdf"));

        await env.Activities.CompleteAsync(actId, "Angebot angenommen");

        var a = (await env.Activities.GetAsync(actId))!;
        Assert.Equal(env.Time.GetLocalNow(), a.DoneAt);
        Assert.Equal("Angebot angenommen", a.Result);
        Assert.True(a.IsDone);

        foreach (var cid in new[] { c1, c2 })
        {
            var h = Assert.Single(await env.History.GetForContactAsync(cid));
            Assert.Equal(HistoryTypes.Meeting, h.Type);
            Assert.Equal("Angebot besprechen", h.Subject);
            Assert.Equal("Angebot angenommen", h.Details);
            Assert.Equal(actId, h.ActivityId);
            Assert.Equal(env.Time.GetLocalNow(), h.OccurredAt);
            var atts = await env.Attachments.ListAsync(OwnerTypes.History, h.Id);
            var copy = Assert.Single(atts);
            Assert.Equal("Angebot.pdf", copy.FileName);
            Assert.Equal(att.Sha256, copy.Sha256);
            Assert.True(File.Exists(env.Attachments.GetFullPath(copy)));
        }
        Assert.Equal("Angebot angenommen", (await env.Contacts.GetAsync(c1))!.LastResult);
        // completed activity leaves the open lists
        Assert.Empty(await env.Activities.GetTasksAsync(TaskBucket.Open));
        // completing twice is an error
        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Activities.CompleteAsync(actId, "again"));
    }

    [Fact]
    public async Task Task_type_maps_to_history_type_aufgabe()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var id = await Add(env, "Unterlagen senden", At(6, 10), ActivityTypes.Task, false, c);
        await env.Activities.CompleteAsync(id, "gesendet");
        Assert.Equal(HistoryTypes.Task, (await env.History.GetForContactAsync(c)).Single().Type);
    }

    [Fact]
    public async Task Shared_attachment_file_is_kept_until_last_reference_is_removed()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var actId = await Add(env, "x", At(6, 10), ActivityTypes.Task, false, c);
        var att = await env.Attachments.AddAsync(OwnerTypes.Activity, actId, env.WriteFile("f.txt", "data"));
        await env.Activities.CompleteAsync(actId, "r");
        var hist = (await env.History.GetForContactAsync(c)).Single();
        var copy = (await env.Attachments.ListAsync(OwnerTypes.History, hist.Id)).Single();
        var path = env.Attachments.GetFullPath(att);

        await env.Attachments.DeleteAsync(att.Id);
        Assert.True(File.Exists(path)); // still referenced by the history copy
        await env.Attachments.DeleteAsync(copy.Id);
        Assert.False(File.Exists(path));
    }
}

public class HistoryServiceTests
{
    [Fact]
    public async Task Per_contact_newest_first_with_type_filter()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var other = await env.Contacts.CreateAsync(new Contact { LastName = "B" });
        DateTimeOffset T(int d) => new(2026, 1, d, 10, 0, 0, TimeSpan.FromHours(1));
        await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Call, OccurredAt = T(1), Subject = "old call" });
        await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Letter, OccurredAt = T(5), Subject = "letter" });
        await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Call, OccurredAt = T(9), Subject = "new call" });
        await env.History.AddAsync(new HistoryEntry { ContactId = other, Type = HistoryTypes.Call, OccurredAt = T(3), Subject = "other" });

        var all = await env.History.GetForContactAsync(c);
        Assert.Equal(new[] { "new call", "letter", "old call" }, all.Select(h => h.Subject).ToArray());
        var calls = await env.History.GetForContactAsync(c, HistoryTypes.Call);
        Assert.Equal(new[] { "new call", "old call" }, calls.Select(h => h.Subject).ToArray());
    }

    [Fact]
    public async Task Update_and_delete_remove_attachments_too()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var id = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Note, OccurredAt = env.Time.GetLocalNow(), Subject = "s" });
        var h = (await env.History.GetAsync(id))!;
        h.Subject = "s2";
        await env.History.UpdateAsync(h);
        Assert.Equal("s2", (await env.History.GetAsync(id))!.Subject);
        var att = await env.Attachments.AddAsync(OwnerTypes.History, id, env.WriteFile("a.txt", "x"));
        var path = env.Attachments.GetFullPath(att);
        await env.History.DeleteAsync(id);
        Assert.Null(await env.History.GetAsync(id));
        Assert.False(File.Exists(path));
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.History, id));
    }
}

public class NoteServiceTests
{
    [Fact]
    public async Task Crud_newest_first()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var n1 = await env.Notes.AddAsync(c, "first");
        env.Time.Set(env.Time.GetLocalNow().AddMinutes(5));
        var n2 = await env.Notes.AddAsync(c, "second");
        Assert.Equal(new[] { "second", "first" }, (await env.Notes.GetForContactAsync(c)).Select(n => n.Text).ToArray());
        await env.Notes.UpdateAsync(n1, "changed");
        Assert.Equal("changed", (await env.Notes.GetForContactAsync(c)).Last().Text);
        await env.Notes.DeleteAsync(n2);
        Assert.Single(await env.Notes.GetForContactAsync(c));
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "second" }));
    }
}

public class AttachmentServiceTests
{
    [Fact]
    public async Task Add_copies_file_with_unique_stored_name_and_sha256()
    {
        using var env = new TestEnv();
        var src = env.WriteFile("Bericht.pdf", "hello");
        var a1 = await env.Attachments.AddAsync(OwnerTypes.History, 1, src);
        var a2 = await env.Attachments.AddAsync(OwnerTypes.History, 1, src);
        Assert.Equal("Bericht.pdf", a1.FileName);
        Assert.NotEqual(a1.StoredName, a2.StoredName);
        Assert.EndsWith(".pdf", a1.StoredName);
        Assert.Equal(5, a1.Size);
        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", a1.Sha256);
        var full = env.Attachments.GetFullPath(a1);
        Assert.StartsWith(Path.Combine(env.Dir, "attachments"), full);
        Assert.Equal("hello", File.ReadAllText(full));
        Assert.True(File.Exists(src)); // copied, not moved or linked
        Assert.Equal(2, (await env.Attachments.ListAsync(OwnerTypes.History, 1)).Count);
    }

    [Fact]
    public async Task Delete_removes_row_and_file()
    {
        using var env = new TestEnv();
        var a = await env.Attachments.AddAsync(OwnerTypes.Activity, 1, env.WriteFile("x.txt", "x"));
        var path = env.Attachments.GetFullPath(a);
        await env.Attachments.DeleteAsync(a.Id);
        Assert.False(File.Exists(path));
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.Activity, 1));
    }

    [Fact]
    public async Task Add_rejects_missing_source_and_bad_owner_type()
    {
        using var env = new TestEnv();
        await Assert.ThrowsAsync<FileNotFoundException>(() => env.Attachments.AddAsync(OwnerTypes.History, 1, Path.Combine(env.Dir, "nope.txt")));
        await Assert.ThrowsAsync<ArgumentException>(() => env.Attachments.AddAsync("bogus", 1, env.WriteFile("a.txt", "a")));
    }
}
