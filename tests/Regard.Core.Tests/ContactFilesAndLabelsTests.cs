namespace Regard.Core.Tests;

/// <summary>The cross-table read helpers used by the history, activity and file tabs.</summary>
public class ContactFilesAndLabelsTests
{
    private static DateTimeOffset At(int month, int day, int hour = 9) => new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(2));

    [Fact]
    public async Task Contact_files_list_history_and_activity_attachments_newest_first()
    {
        using var env = new TestEnv();
        var files = new ContactFileService(env.Db);
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "Muster" });
        var other = await env.Contacts.CreateAsync(new Contact { LastName = "Andere" });

        var h1 = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Letter, OccurredAt = At(6, 1), Subject = "Brief" });
        await env.Attachments.AddAsync(OwnerTypes.History, h1, env.WriteFile("brief.txt", "x"));
        var a1 = await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Meeting, Subject = "Termin", Start = At(6, 20), ContactIds = { c } });
        await env.Attachments.AddAsync(OwnerTypes.Activity, a1, env.WriteFile("agenda.txt", "y"));
        var h2 = await env.History.AddAsync(new HistoryEntry { ContactId = other, Type = HistoryTypes.Note, OccurredAt = At(6, 2), Subject = "Fremd" });
        await env.Attachments.AddAsync(OwnerTypes.History, h2, env.WriteFile("fremd.txt", "z"));

        var list = await files.ListForContactAsync(c);
        Assert.Equal(new[] { "agenda.txt", "brief.txt" }, list.Select(f => f.Attachment.FileName).ToArray());
        Assert.Equal(new[] { "Termin", "Brief" }, list.Select(f => f.OwnerSubject).ToArray());
        Assert.Empty(await files.ListForContactAsync(999));
    }

    [Fact]
    public async Task A_file_shared_by_a_completed_activity_and_its_history_entry_is_listed_once()
    {
        using var env = new TestEnv();
        var files = new ContactFileService(env.Db);
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "Muster" });
        var a = await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Call, Subject = "Rückruf", Start = At(6, 9), ContactIds = { c } });
        await env.Attachments.AddAsync(OwnerTypes.Activity, a, env.WriteFile("angebot.txt", "x"));
        await env.Activities.CompleteAsync(a, "erledigt");

        var list = await files.ListForContactAsync(c);
        var file = Assert.Single(list);
        Assert.True(file.IsFromHistory);
        Assert.Equal("Rückruf", file.OwnerSubject);
    }

    [Fact]
    public async Task Contact_labels_show_name_and_company_and_skip_unknown_ids()
    {
        using var env = new TestEnv();
        var files = new ContactFileService(env.Db);
        var a = await env.Contacts.CreateAsync(new Contact { FirstName = "Eva", LastName = "Beispiel", Company = "Beispiel GmbH" });
        var b = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Nur Firma AG" });

        var labels = await files.GetLabelsAsync(new[] { a, b, 12345L, a });
        Assert.Equal(2, labels.Count);
        Assert.Equal("Beispiel, Eva (Beispiel GmbH)", labels[a].Text);
        Assert.Equal("Nur Firma AG", labels[b].Text);
        Assert.Empty(await files.GetLabelsAsync(Array.Empty<long>()));
    }

    [Fact]
    public async Task Contact_labels_work_for_more_ids_than_one_sql_chunk()
    {
        using var env = new TestEnv();
        var files = new ContactFileService(env.Db);
        var ids = new List<long>();
        for (var i = 0; i < 520; i++) ids.Add(await env.Contacts.CreateAsync(new Contact { LastName = "N" + i }));
        Assert.Equal(520, (await files.GetLabelsAsync(ids)).Count);
    }
}
