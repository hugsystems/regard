namespace Regard.Core.Tests;

/// <summary>Lookups used by the CLI: lookup by id for attachments and notes, all attachments of a contact.</summary>
public class LookupHelpersTests
{
    private static string TempFile(TestEnv env, string name)
    {
        var path = Path.Combine(env.Dir, "src-" + name);
        File.WriteAllText(path, "content " + name);
        return path;
    }

    [Fact]
    public async Task Attachment_GetAsync_returns_the_row_or_null()
    {
        using var env = new TestEnv();
        var cid = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var hid = await env.History.AddAsync(new HistoryEntry { ContactId = cid, Type = HistoryTypes.Note, Subject = "s", OccurredAt = env.Time.GetLocalNow() });
        var att = await env.Attachments.AddAsync(OwnerTypes.History, hid, TempFile(env, "a.txt"));

        var got = await env.Attachments.GetAsync(att.Id);
        Assert.NotNull(got);
        Assert.Equal("src-a.txt", got!.FileName);
        Assert.Equal(att.StoredName, got.StoredName);
        Assert.Equal(hid, got.OwnerId);
        Assert.Null(await env.Attachments.GetAsync(att.Id + 100));
    }

    [Fact]
    public async Task Attachment_ListForContact_covers_history_and_activities_of_that_contact_only()
    {
        using var env = new TestEnv();
        var c1 = await env.Contacts.CreateAsync(new Contact { LastName = "Eins" });
        var c2 = await env.Contacts.CreateAsync(new Contact { LastName = "Zwei" });
        var h1 = await env.History.AddAsync(new HistoryEntry { ContactId = c1, Type = HistoryTypes.Letter, Subject = "Brief", OccurredAt = env.Time.GetLocalNow() });
        var h2 = await env.History.AddAsync(new HistoryEntry { ContactId = c2, Type = HistoryTypes.Letter, Subject = "Brief", OccurredAt = env.Time.GetLocalNow() });
        var act = await env.Activities.CreateAsync(new Activity { Subject = "T", Start = env.Time.GetLocalNow(), ContactIds = { c1 } });

        await env.Attachments.AddAsync(OwnerTypes.History, h1, TempFile(env, "h1.txt"));
        await env.Attachments.AddAsync(OwnerTypes.Activity, act, TempFile(env, "act.txt"));
        await env.Attachments.AddAsync(OwnerTypes.History, h2, TempFile(env, "h2.txt"));

        var list = await env.Attachments.ListForContactAsync(c1);
        Assert.Equal(new[] { "src-h1.txt", "src-act.txt" }, list.Select(a => a.FileName).ToArray());
        Assert.Equal(new[] { "src-h2.txt" }, (await env.Attachments.ListForContactAsync(c2)).Select(a => a.FileName).ToArray());
    }

    [Fact]
    public async Task Note_GetAsync_returns_the_note_or_null()
    {
        using var env = new TestEnv();
        var cid = await env.Contacts.CreateAsync(new Contact { LastName = "N" });
        var id = await env.Notes.AddAsync(cid, "Hallo");
        var note = await env.Notes.GetAsync(id);
        Assert.Equal("Hallo", note!.Text);
        Assert.Equal(cid, note.ContactId);
        Assert.Null(await env.Notes.GetAsync(id + 1));
    }
}
