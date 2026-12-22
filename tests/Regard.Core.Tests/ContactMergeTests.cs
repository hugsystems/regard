using Regard.Core.Quality;

namespace Regard.Core.Tests;

public class ContactMergeTests
{
    private static async Task<(long Keep, long Other)> TwoContactsAsync(TestEnv env)
    {
        var keep = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "Kessler", FirstName = null, Company = "Kessler GmbH", StatusCode = "PRO", JobTitle = "Leiter",
            Phones = { new Phone { Number = "0761 111111" } },
            Emails = { new Email { Address = "info@kessler.example.org" } },
            Addresses = { new Address { Street = "Weg 1", Zip = "79100", City = "Freiburg" } },
            ContactPersons = { new ContactPerson { Name = "Eva Weber", Email = "eva@kessler.example.org" } },
            Tags = { "VIP" },
        });
        var other = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "Kessler", FirstName = "Jan", Company = "Kessler GmbH", StatusCode = "CUS", JobTitle = "Chef",
            Phones = { new Phone { Number = "+49 761 111111" }, new Phone { Number = "0171 999999", Kind = PhoneKinds.Mobile } },
            Emails = { new Email { Address = "INFO@kessler.example.org" }, new Email { Address = "jan@kessler.example.org" } },
            Addresses = { new Address { Street = "Weg 1", Zip = "79100", City = "Freiburg" }, new Address { Street = "Hafen 2", Zip = "79098", City = "Freiburg", Kind = AddressKinds.Delivery } },
            ContactPersons = { new ContactPerson { Name = "eva weber" }, new ContactPerson { Name = "Tom Lang" } },
            Tags = { "vip", "Vertrieb" },
        });
        return (keep, other);
    }

    [Fact]
    public async Task Preview_lists_every_field_with_all_values_and_fills_a_blank_keep_value_from_the_other_contact()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var preview = await new ContactMergeService(env.Db, env.Time).PreviewAsync(new MergePlan(keep, [other], new Dictionary<string, long>()));

        var first = preview.Fields.Single(f => f.Name == MergeFields.FirstName);
        Assert.Equal("First name", first.Label);
        Assert.Null(first.Values[keep]);
        Assert.Equal("Jan", first.Values[other]);
        Assert.Equal(other, first.SelectedSource); // keep is blank, the other has a value

        var job = preview.Fields.Single(f => f.Name == MergeFields.JobTitle);
        Assert.Equal(keep, job.SelectedSource);   // both set: missing = keep
        Assert.Equal("Leiter", job.Values[keep]);
        Assert.Equal("Chef", job.Values[other]);
        Assert.Equal(MergeFields.All.Count, preview.Fields.Count);
    }

    [Fact]
    public async Task Merge_moves_children_deduplicated_and_applies_chosen_fields()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var service = new ContactMergeService(env.Db, env.Time);
        await service.MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long> { [MergeFields.JobTitle] = other, [MergeFields.Status] = other }));

        var c = (await env.Contacts.GetAsync(keep))!;
        Assert.Equal("Chef", c.JobTitle);            // explicit choice
        Assert.Equal("CUS", c.StatusCode);
        Assert.Equal("Jan", c.FirstName);            // blank filled
        Assert.Equal("Kessler GmbH", c.Company);
        Assert.Equal(new[] { "0761 111111", "0171 999999" }, c.Phones.Select(p => p.Number).ToArray()); // +49 761 111111 is the same number
        Assert.Equal(new[] { "info@kessler.example.org", "jan@kessler.example.org" }, c.Emails.Select(e => e.Address).ToArray());
        Assert.Equal(2, c.Addresses.Count);
        Assert.Equal(new[] { "Eva Weber", "Tom Lang" }, c.ContactPersons.Select(p => p.Name).ToArray());
        Assert.Equal(new[] { "Vertrieb", "VIP" }, c.Tags.OrderBy(t => t).ToArray());

        var gone = (await env.Contacts.GetAsync(other))!;
        Assert.NotNull(gone.DeletedAt);             // recycle bin
        Assert.Empty(gone.Phones); Assert.Empty(gone.Emails); Assert.Empty(gone.Addresses); Assert.Empty(gone.ContactPersons); Assert.Empty(gone.Tags);
    }

    [Fact]
    public async Task Merge_moves_history_notes_activities_and_attachments_and_writes_one_history_entry()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var third = await env.Contacts.CreateAsync(new Contact { LastName = "Dritte" });

        await env.History.AddAsync(new HistoryEntry { ContactId = keep, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow().AddDays(-1), Subject = "von keep" });
        var historyId = await env.History.AddAsync(new HistoryEntry { ContactId = other, Type = HistoryTypes.Meeting, OccurredAt = env.Time.GetLocalNow().AddDays(-2), Subject = "von other" });
        var attachment = await env.Attachments.AddAsync(OwnerTypes.History, historyId, env.WriteFile("angebot.txt", "inhalt"));
        await env.Notes.AddAsync(other, "Notiz von other");
        var shared = await env.Activities.CreateAsync(new Activity { Subject = "Gemeinsam", Start = env.Time.GetLocalNow().AddDays(3), ContactIds = { keep, other, third } });
        var solo = await env.Activities.CreateAsync(new Activity { Subject = "Nur other", Start = env.Time.GetLocalNow().AddDays(4), ContactIds = { other } });

        await new ContactMergeService(env.Db, env.Time).MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long>()));

        var history = await env.History.GetForContactAsync(keep);
        Assert.Contains(history, h => h.Subject == "von other");
        Assert.Single(history, h => h.Subject == HistoryTexts.ContactsMerged);
        var entry = history.Single(h => h.Subject == HistoryTexts.ContactsMerged);
        Assert.Contains("Kessler", entry.Details);
        Assert.Empty(await env.History.GetForContactAsync(other));
        Assert.Single(await env.Notes.GetForContactAsync(keep));
        Assert.Empty(await env.Notes.GetForContactAsync(other));
        Assert.Equal(new[] { keep, third }.OrderBy(x => x), (await env.Activities.GetAsync(shared))!.ContactIds.OrderBy(x => x));
        Assert.Equal(new[] { keep }, (await env.Activities.GetAsync(solo))!.ContactIds);
        var files = await env.Attachments.ListForContactAsync(keep);
        Assert.Equal(attachment.Id, Assert.Single(files).Id);
        Assert.True(File.Exists(env.Attachments.GetFullPath(files[0])));
    }

    [Fact]
    public async Task Merged_contact_can_be_found_via_keep_in_search_and_not_via_its_old_text_as_active()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        await env.Notes.AddAsync(other, "Spezialwort Zebrafink");
        await new ContactMergeService(env.Db, env.Time).MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long>()));
        var hits = await env.Search.SearchAsync(new ContactQuery { QuickText = "Zebrafink" });
        Assert.Equal(new[] { keep }, hits.Select(h => h.Id).ToArray());
    }

    [Fact]
    public async Task Merge_with_several_contacts_in_one_step()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var third = await env.Contacts.CreateAsync(new Contact { LastName = "Kessler", Emails = { new Email { Address = "dritte@kessler.example.org" } }, Tags = { "Neu" } });
        await new ContactMergeService(env.Db, env.Time).MergeAsync(new MergePlan(keep, [other, third], new Dictionary<string, long>()));
        var c = (await env.Contacts.GetAsync(keep))!;
        Assert.Contains(c.Emails, e => e.Address == "dritte@kessler.example.org");
        Assert.Contains("Neu", c.Tags);
        Assert.NotNull((await env.Contacts.GetAsync(third))!.DeletedAt);
        Assert.Single((await env.History.GetForContactAsync(keep)), h => h.Subject == HistoryTexts.ContactsMerged);
    }

    [Fact]
    public async Task Invalid_plans_are_rejected_and_change_nothing()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Geloescht" });
        await env.Contacts.DeleteAsync(gone);
        var service = new ContactMergeService(env.Db, env.Time);
        var none = new Dictionary<string, long>();

        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [keep], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [other, other], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [9999], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [gone], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(9999, [other], none)));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long> { ["Nonsense"] = keep })));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long> { [MergeFields.Company] = gone })));

        Assert.Null((await env.Contacts.GetAsync(other))!.DeletedAt);
        Assert.Single((await env.Contacts.GetAsync(keep))!.Phones);
        Assert.DoesNotContain(await env.History.GetForContactAsync(keep), h => h.Subject == HistoryTexts.ContactsMerged);
    }

    [Fact]
    public async Task Merged_contact_can_be_purged_afterwards_without_touching_moved_data()
    {
        using var env = new TestEnv();
        var (keep, other) = await TwoContactsAsync(env);
        var historyId = await env.History.AddAsync(new HistoryEntry { ContactId = other, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = "bleibt" });
        var attachment = await env.Attachments.AddAsync(OwnerTypes.History, historyId, env.WriteFile("bleibt.txt", "x"));
        await new ContactMergeService(env.Db, env.Time).MergeAsync(new MergePlan(keep, [other], new Dictionary<string, long>()));
        await env.Contacts.PurgeAsync(other);
        Assert.Null(await env.Contacts.GetAsync(other));
        Assert.Contains(await env.History.GetForContactAsync(keep), h => h.Subject == "bleibt");
        Assert.True(File.Exists(env.Attachments.GetFullPath(attachment)));
    }
}
