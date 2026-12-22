namespace Regard.Core.Tests;

public class ContactServiceTests
{
    private static Contact Full() => new()
    {
        Kind = ContactKinds.Person,
        Salutation = "Herr",
        FirstName = "Hans",
        LastName = "Müller",
        Company = "Kessler Logistics GmbH",
        JobTitle = "Einkauf",
        StatusCode = "CUS",
        Phones = { new Phone { Kind = PhoneKinds.Business, Number = "+49 7832 555-120" }, new Phone { Kind = PhoneKinds.Mobile, Number = "0171 5551234" } },
        Emails = { new Email { Kind = EmailKinds.Business, Address = "h.mueller@example.com" } },
        Addresses = { new Address { Kind = AddressKinds.Business, Street = "Hauptweg 1", Zip = "78713", City = "Schramberg", Country = "Deutschland" } },
        ContactPersons = { new ContactPerson { Name = "Eva Beispiel", JobTitle = "Assistenz", Phone = "07832 555-121", Email = "eva@mail.example.org" } },
        Tags = { "Premium", "Messe-Interesse" },
    };

    [Fact]
    public async Task Create_and_get_roundtrip_with_children()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Full());
        var c = await env.Contacts.GetAsync(id);
        Assert.NotNull(c);
        Assert.Equal("Müller", c!.LastName);
        Assert.Equal(2, c.Phones.Count);
        Assert.Equal("07832555120", c.Phones[0].Normalized);
        Assert.Single(c.Emails);
        Assert.Equal("78713", c.Addresses[0].Zip);
        Assert.Equal("Eva Beispiel", c.ContactPersons[0].Name);
        Assert.Equal(new[] { "Messe-Interesse", "Premium" }, c.Tags.OrderBy(t => t).ToArray());
        Assert.Equal(env.Time.GetLocalNow(), c.CreatedAt);
        Assert.Null(c.DeletedAt);
    }

    [Fact]
    public async Task Phone_number_is_normalized()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "N", Phones = { new Phone { Number = "+49 (7832) 555-120" } } });
        var c = await env.Contacts.GetAsync(id);
        Assert.Equal("07832555120", c!.Phones[0].Normalized);
    }

    [Fact]
    public async Task Create_requires_one_filled_field()
    {
        using var env = new TestEnv();
        await Assert.ThrowsAsync<RegardValidationException>(() => env.Contacts.CreateAsync(new Contact { JobTitle = "Only" }));
        await env.Contacts.CreateAsync(new Contact { Company = "Only Co" });
    }

    [Fact]
    public async Task Update_replaces_children_and_writes_one_history_entry()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Full());
        var c = (await env.Contacts.GetAsync(id))!;
        c.LastName = "Meier";
        c.Phones.Clear();
        c.Phones.Add(new Phone { Number = "0711 555-9" });
        c.Tags.Clear();
        c.Tags.Add("Standard");
        env.Time.Set(env.Time.GetLocalNow().AddHours(1));
        await env.Contacts.UpdateAsync(c);

        var again = (await env.Contacts.GetAsync(id))!;
        Assert.Equal("Meier", again.LastName);
        Assert.Single(again.Phones);
        Assert.Equal(new[] { "Standard" }, again.Tags.ToArray());
        Assert.True(again.UpdatedAt > again.CreatedAt);
        var hist = await env.History.GetForContactAsync(id);
        Assert.Single(hist);
        Assert.Equal(HistoryTypes.Other, hist[0].Type);
        Assert.Equal(HistoryTexts.ContactChanged, hist[0].Subject);
    }

    [Fact]
    public async Task Update_can_skip_history()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Full());
        var c = (await env.Contacts.GetAsync(id))!;
        await env.Contacts.UpdateAsync(c, recordHistory: false);
        Assert.Empty(await env.History.GetForContactAsync(id));
    }

    [Fact]
    public async Task Soft_delete_restore_and_list_deleted()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Full());
        await env.Contacts.DeleteAsync(id);
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery()));
        var deleted = await env.Contacts.ListDeletedAsync();
        Assert.Single(deleted);
        Assert.NotNull((await env.Contacts.GetAsync(id))!.DeletedAt);
        // deleted contacts are not found by quick search either
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "Müller" }));

        await env.Contacts.RestoreAsync(id);
        Assert.Single(await env.Search.SearchAsync(new ContactQuery()));
        Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = "Müller" }));
        Assert.Empty(await env.Contacts.ListDeletedAsync());
    }

    [Fact]
    public async Task Tags_listing_counts_usage()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "A", Tags = { "X", "Y" } });
        await env.Contacts.CreateAsync(new Contact { LastName = "B", Tags = { "X" } });
        var tags = await env.Contacts.GetTagsAsync();
        Assert.Equal(2, tags.Single(t => t.Name == "X").Count);
        Assert.Equal(1, tags.Single(t => t.Name == "Y").Count);
    }
}

public class StatusServiceTests
{
    [Fact]
    public async Task Save_and_delete_unused_status()
    {
        using var env = new TestEnv();
        await env.Statuses.SaveAsync(new Status { Code = "XYZ", Label = "Test", Color = "#123456", Sort = 99 });
        Assert.Equal("Test", (await env.Statuses.GetAsync("XYZ"))!.Label);
        await env.Statuses.DeleteAsync("XYZ");
        Assert.Null(await env.Statuses.GetAsync("XYZ"));
    }

    [Fact]
    public async Task Delete_refuses_status_in_use()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = "CUS" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Statuses.DeleteAsync("CUS"));
    }
}
