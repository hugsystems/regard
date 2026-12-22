namespace Regard.Core.Tests;

public class RecycleBinTests
{
    private static readonly DateTimeOffset Day = new(2026, 6, 12, 10, 0, 0, TimeSpan.FromHours(2));

    private static Task<long> NewActivity(TestEnv env, string subject, DateTimeOffset start, params long[] contacts) =>
        env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Meeting, Subject = subject, Start = start, End = start.AddHours(1), ContactIds = contacts.ToList() });

    [Fact]
    public async Task Activities_are_hidden_when_all_linked_contacts_are_deleted_but_not_otherwise()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var b = await env.Contacts.CreateAsync(new Contact { LastName = "B" });
        await NewActivity(env, "nur A", Day, a);
        await NewActivity(env, "A und B", Day, a, b);
        await NewActivity(env, "ohne Kontakt", Day);
        var from = Day.AddDays(-1);
        var to = Day.AddDays(1);

        Assert.Equal(3, (await env.Activities.GetRangeAsync(from, to)).Count);

        await env.Contacts.DeleteAsync(a);
        Assert.Equal(new[] { "A und B", "ohne Kontakt" }, (await env.Activities.GetRangeAsync(from, to)).Select(x => x.Subject).Order().ToArray());
        Assert.Equal(2, (await env.Activities.GetTasksAsync(TaskBucket.Open)).Count);
        Assert.Equal(2, (await env.Activities.GetTasksAsync(TaskBucket.Next7Days)).Count); // clock is 10.06., the items are on 12.06.
    }

    [Fact]
    public async Task Hidden_activities_come_back_with_the_contact_and_stay_readable_by_id()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var id = await NewActivity(env, "nur A", Day, a);
        await env.Contacts.DeleteAsync(a);

        Assert.Empty(await env.Activities.GetRangeAsync(Day.AddDays(-1), Day.AddDays(1)));
        Assert.Empty(await env.Activities.GetForContactAsync(a));
        Assert.NotNull(await env.Activities.GetAsync(id)); // needed for purge, show and edit by id

        await env.Contacts.RestoreAsync(a);
        Assert.Single(await env.Activities.GetRangeAsync(Day.AddDays(-1), Day.AddDays(1)));
        Assert.Single(await env.Activities.GetForContactAsync(a));
    }

    [Fact]
    public async Task Complete_writes_history_only_for_contacts_that_are_not_deleted()
    {
        using var env = new TestEnv();
        var live = await env.Contacts.CreateAsync(new Contact { LastName = "Live" });
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Gone" });
        var id = await NewActivity(env, "Termin", Day, live, gone);
        await env.Contacts.DeleteAsync(gone);

        await env.Activities.CompleteAsync(id, "erledigt");

        Assert.Single(await env.History.GetForContactAsync(live));
        Assert.Empty(await env.History.GetForContactAsync(gone));
        Assert.Equal("erledigt", (await env.Contacts.GetAsync(live))!.LastResult);
        Assert.Null((await env.Contacts.GetAsync(gone))!.LastResult);
        Assert.True((await env.Activities.GetAsync(id))!.IsDone);
    }

    [Fact]
    public async Task Complete_with_only_deleted_contacts_still_completes_without_history()
    {
        using var env = new TestEnv();
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Gone" });
        var id = await NewActivity(env, "Termin", Day, gone);
        await env.Contacts.DeleteAsync(gone);
        await env.Activities.CompleteAsync(id, "x");
        Assert.True((await env.Activities.GetAsync(id))!.IsDone);
        Assert.Empty(await env.History.GetForContactAsync(gone));
    }

    [Fact]
    public async Task Purge_removes_contact_children_history_notes_sole_activities_and_unreferenced_files()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "Purge", Tags = { "NurHier" },
            Phones = { new Phone { Number = "0761 1" } }, Emails = { new Email { Address = "a@example.com" } },
            Addresses = { new Address { City = "Freiburg" } }, ContactPersons = { new ContactPerson { Name = "Person" } },
        });
        var b = await env.Contacts.CreateAsync(new Contact { LastName = "Bleibt", Tags = { "Gemeinsam" } });
        await env.Notes.AddAsync(a, "Notiz");
        var hist = await env.History.AddAsync(new HistoryEntry { ContactId = a, Type = HistoryTypes.Note, OccurredAt = Day, Subject = "h" });
        var histFile = await env.Attachments.AddAsync(OwnerTypes.History, hist, env.WriteFile("h.txt", "history file"));
        var soleActivity = await NewActivity(env, "nur Purge", Day, a);
        var soleFile = await env.Attachments.AddAsync(OwnerTypes.Activity, soleActivity, env.WriteFile("s.txt", "sole file"));
        var shared = await NewActivity(env, "geteilt", Day, a, b);
        var sharedFile = await env.Attachments.AddAsync(OwnerTypes.Activity, shared, env.WriteFile("g.txt", "shared file"));

        await env.Contacts.DeleteAsync(a);
        await env.Contacts.PurgeAsync(a);

        Assert.Null(await env.Contacts.GetAsync(a));
        Assert.Empty(await env.History.GetForContactAsync(a));
        Assert.Empty(await env.Notes.GetForContactAsync(a));
        Assert.Null(await env.Activities.GetAsync(soleActivity));
        Assert.False(File.Exists(env.Attachments.GetFullPath(histFile)));
        Assert.False(File.Exists(env.Attachments.GetFullPath(soleFile)));
        Assert.Empty(await env.Attachments.ListAsync(OwnerTypes.Activity, soleActivity));

        // the activity shared with a live contact stays, with its file
        var kept = (await env.Activities.GetAsync(shared))!;
        Assert.Equal(new[] { b }, kept.ContactIds);
        Assert.True(File.Exists(env.Attachments.GetFullPath(sharedFile)));
        Assert.Single(await env.Attachments.ListAsync(OwnerTypes.Activity, shared));
        Assert.NotNull(await env.Contacts.GetAsync(b));

        // the tag only the purged contact used is gone, the shared tag stays
        var tags = (await env.Contacts.GetTagsAsync()).Select(t => t.Name).ToArray();
        Assert.Equal(new[] { "Gemeinsam" }, tags);
        // search index entry is gone too
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "purge", DeletedOnly = true }));
    }

    [Fact]
    public async Task Purge_keeps_a_file_that_a_surviving_history_entry_still_uses()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var b = await env.Contacts.CreateAsync(new Contact { LastName = "B" });
        var id = await NewActivity(env, "Beide", Day, a, b);
        var file = await env.Attachments.AddAsync(OwnerTypes.Activity, id, env.WriteFile("x.txt", "shared bytes"));
        await env.Activities.CompleteAsync(id, "fertig"); // history entries for a and b share the stored file

        await env.Contacts.DeleteAsync(a);
        await env.Contacts.PurgeAsync(a);

        Assert.True(File.Exists(env.Attachments.GetFullPath(file)), "b's history entry still references the file");
        var bFiles = await env.Attachments.ListForContactAsync(b);
        Assert.NotEmpty(bFiles);
    }

    [Fact]
    public async Task PurgeAllDeleted_empties_the_recycle_bin_and_returns_the_count()
    {
        using var env = new TestEnv();
        var live = await env.Contacts.CreateAsync(new Contact { LastName = "Live" });
        var d1 = await env.Contacts.CreateAsync(new Contact { LastName = "D1" });
        var d2 = await env.Contacts.CreateAsync(new Contact { LastName = "D2" });
        var both = await NewActivity(env, "nur Gelöschte", Day, d1, d2);
        await env.Contacts.DeleteAsync(d1);
        await env.Contacts.DeleteAsync(d2);

        Assert.Equal(2, await env.Contacts.PurgeAllDeletedAsync());
        Assert.Empty(await env.Contacts.ListDeletedAsync());
        Assert.Null(await env.Activities.GetAsync(both));
        Assert.NotNull(await env.Contacts.GetAsync(live));
        Assert.Equal(0, await env.Contacts.PurgeAllDeletedAsync());
    }

    [Fact]
    public async Task Unused_tags_are_removed_when_a_contact_is_saved()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "A", Tags = { "Alt", "Bleibt" } });
        var c = (await env.Contacts.GetAsync(id))!;
        c.Tags.Remove("Alt");
        await env.Contacts.UpdateAsync(c);
        Assert.Equal(new[] { "Bleibt" }, (await env.Contacts.GetTagsAsync()).Select(t => t.Name).ToArray());
    }
}
