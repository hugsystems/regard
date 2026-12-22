using System.Diagnostics;

namespace Regard.Core.Tests;

public class SearchTests
{
    private static async Task<long> Add(TestEnv env, string last, string? company = null, string? zip = null, string? city = null,
        string? status = null, string? phone = null, string? email = null, params string[] tags)
    {
        var c = new Contact { LastName = last, Company = company, StatusCode = status };
        if (zip != null || city != null) c.Addresses.Add(new Address { Zip = zip, City = city });
        if (phone != null) c.Phones.Add(new Phone { Number = phone });
        if (email != null) c.Emails.Add(new Email { Address = email });
        foreach (var t in tags) c.Tags.Add(t);
        return await env.Contacts.CreateAsync(c);
    }

    [Theory]
    [InlineData("muller")]
    [InlineData("müller")]
    [InlineData("mueller")]
    [InlineData("MÜLL")]
    [InlineData("muel")]
    public async Task Quick_search_is_umlaut_and_case_tolerant(string text)
    {
        using var env = new TestEnv();
        var id = await Add(env, "Müller");
        await Add(env, "Schmidt");
        var rows = await env.Search.SearchAsync(new ContactQuery { QuickText = text });
        Assert.Equal(id, Assert.Single(rows).Id);
    }

    [Theory]
    [InlineData("strasse")]
    [InlineData("straße")]
    [InlineData("Straße")]
    public async Task Quick_search_handles_eszett(string text)
    {
        using var env = new TestEnv();
        var c = new Contact { LastName = "A", Addresses = { new Address { Street = "Straße des Friedens 5", City = "X" } } };
        var id = await env.Contacts.CreateAsync(c);
        var rows = await env.Search.SearchAsync(new ContactQuery { QuickText = text });
        Assert.Equal(id, Assert.Single(rows).Id);
    }

    [Fact]
    public async Task Quick_search_finds_stored_ue_spelling_with_umlaut_query()
    {
        using var env = new TestEnv();
        var id = await Add(env, "Mueller");
        Assert.Equal(id, Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = "Müller" })).Id);
        Assert.Equal(id, Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = "muller" })).Id);
    }

    [Fact]
    public async Task Quick_search_covers_all_fields_and_ands_tokens()
    {
        using var env = new TestEnv();
        var id = await Add(env, "Kessler", "Kessler Logistics GmbH", "78713", "Schramberg", "CUS", "07832 555-120", "k@example.com", "Premium");
        await env.Notes.AddAsync(id, "Wünscht Rückruf wegen Garantie");
        await Add(env, "Anders", "Anders AG", "10115", "Berlin");

        foreach (var q in new[] { "kessler", "logist", "78713", "schramb", "0783255", "555-120", "k@example", "example.com", "premi", "rückruf", "ruckruf", "garantie", "kessler schramberg" })
            Assert.Equal(id, Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = q })).Id);
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "kessler berlin" }));
    }

    [Fact]
    public async Task Quick_search_index_follows_updates()
    {
        using var env = new TestEnv();
        var id = await Add(env, "Alt");
        var c = (await env.Contacts.GetAsync(id))!;
        c.LastName = "Neu";
        await env.Contacts.UpdateAsync(c);
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "alt" }));
        Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = "neu" }));
    }

    [Fact]
    public async Task Quick_search_ignores_fts_syntax_characters()
    {
        using var env = new TestEnv();
        await Add(env, "Test");
        var rows = await env.Search.SearchAsync(new ContactQuery { QuickText = "\"te* OR (st" });
        Assert.NotNull(rows);
        // blank quick text means no text filter
        Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = "   " }));
    }

    [Fact]
    public async Task Zip_begins_with_finds_777xx()
    {
        using var env = new TestEnv();
        await Add(env, "A", zip: "77704", city: "Oberkirch");
        await Add(env, "B", zip: "77933", city: "Lahr");
        await Add(env, "C", zip: "78713", city: "Schramberg");
        await Add(env, "D", zip: "77767", city: "Appenweier");
        var rows = await env.Search.SearchAsync(new ContactQuery
        {
            Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") },
        });
        Assert.Equal(new[] { "A", "D" }, rows.Select(r => r.DisplayName).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Conditions_are_and_combined_across_fields_and_operators()
    {
        using var env = new TestEnv();
        await Add(env, "A", "Alpha GmbH", "77704", "Oberkirch", "CUS", "07802 555-1", "a@example.com", "Premium");
        await Add(env, "B", "Beta GmbH", "77704", "Oberkirch", "SUP", null, null, "Premium");
        await Add(env, "C", "Gamma AG", "77933", "Lahr", "CUS", "0782 555-3", "c@mail.example.org", "Automation");

        async Task<string[]> Run(params ContactCondition[] conds)
        {
            var q = new ContactQuery();
            foreach (var c in conds) q.Conditions.Add(c);
            return (await env.Search.SearchAsync(q)).Select(r => r.DisplayName).OrderBy(x => x).ToArray();
        }

        Assert.Equal(new[] { "A" }, await Run(
            new ContactCondition(ContactField.Status, ConditionOperator.Equals, "CUS"),
            new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777"),
            new ContactCondition(ContactField.Schlagwort, ConditionOperator.Equals, "premium")));
        Assert.Equal(new[] { "A", "B" }, await Run(new ContactCondition(ContactField.Ort, ConditionOperator.Contains, "KIRCH")));
        Assert.Equal(new[] { "C" }, await Run(new ContactCondition(ContactField.Firma, ConditionOperator.BeginsWith, "gam")));
        Assert.Equal(new[] { "A", "C" }, await Run(new ContactCondition(ContactField.Status, ConditionOperator.Equals, "Customer")));
        Assert.Equal(new[] { "B" }, await Run(new ContactCondition(ContactField.Telefon, ConditionOperator.IsEmpty, "")));
        Assert.Equal(new[] { "A" }, await Run(new ContactCondition(ContactField.Telefon, ConditionOperator.Contains, "07802555")));
        Assert.Equal(new[] { "C" }, await Run(new ContactCondition(ContactField.Email, ConditionOperator.Contains, "mail.example")));
        Assert.Equal(new[] { "B" }, await Run(new ContactCondition(ContactField.Email, ConditionOperator.IsEmpty, "")));
        Assert.Equal(new[] { "A" }, await Run(new ContactCondition(ContactField.Name, ConditionOperator.Equals, "a")));
    }

    [Fact]
    public async Task Name_condition_is_umlaut_tolerant_and_matches_first_name()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { FirstName = "Jörg", LastName = "Müller" });
        await env.Contacts.CreateAsync(new Contact { FirstName = "Anna", LastName = "Schmidt" });
        var q = new ContactQuery { Conditions = { new ContactCondition(ContactField.Name, ConditionOperator.BeginsWith, "mueller") } };
        Assert.Single(await env.Search.SearchAsync(q));
        q = new ContactQuery { Conditions = { new ContactCondition(ContactField.Name, ConditionOperator.Contains, "joerg") } };
        Assert.Single(await env.Search.SearchAsync(q));
    }

    [Fact]
    public async Task Status_chips_filter_is_or_combined()
    {
        using var env = new TestEnv();
        await Add(env, "A", status: "CUS");
        await Add(env, "B", status: "SUP");
        await Add(env, "C", status: "PRO");
        var rows = await env.Search.SearchAsync(new ContactQuery { StatusCodes = { "CUS", "PRO" } });
        Assert.Equal(new[] { "A", "C" }, rows.Select(r => r.DisplayName).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Quick_text_and_conditions_combine()
    {
        using var env = new TestEnv();
        await Add(env, "Müller", zip: "77704");
        await Add(env, "Müller", zip: "70173");
        var q = new ContactQuery { QuickText = "mueller", Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") } };
        Assert.Single(await env.Search.SearchAsync(q));
    }

    [Fact]
    public async Task Rows_are_flat_with_status_main_phone_email_and_last_reached()
    {
        using var env = new TestEnv();
        var id = await Add(env, "Kessler", "Kessler Logistics GmbH", "78713", "Schramberg", "CUS", "07832 555-120", "k@example.com");
        var older = new DateTimeOffset(2025, 1, 5, 9, 0, 0, TimeSpan.FromHours(1));
        var newer = new DateTimeOffset(2026, 3, 2, 14, 30, 0, TimeSpan.FromHours(1));
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = older, Subject = "a" });
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Meeting, OccurredAt = newer, Subject = "b" });
        // a note must not count as "reached"
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Note, OccurredAt = newer.AddDays(30), Subject = "c" });

        var row = Assert.Single(await env.Search.SearchAsync(new ContactQuery()));
        Assert.Equal(id, row.Id);
        Assert.Equal("Kessler Logistics GmbH", row.Company);
        Assert.Equal("Kessler", row.DisplayName);
        Assert.Equal("78713", row.Zip);
        Assert.Equal("Schramberg", row.City);
        Assert.Equal("CUS", row.StatusCode);
        Assert.Equal("Customer", row.StatusLabel);
        Assert.StartsWith("#", row.StatusColor);
        Assert.Equal("07832 555-120", row.MainPhone);
        Assert.Equal("k@example.com", row.MainEmail);
        Assert.Equal(newer, row.LastReached);
    }

    [Fact]
    public async Task Display_name_formats_last_first_and_falls_back_to_company()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { FirstName = "Hans", LastName = "Müller", Company = "X" });
        await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Nur Firma AG" });
        var rows = await env.Search.SearchAsync(new ContactQuery { SortBy = ContactSortColumn.Company });
        Assert.Equal(new[] { "Nur Firma AG", "Müller, Hans" }, rows.Select(r => r.DisplayName).OrderByDescending(x => x).ToArray());
    }

    [Fact]
    public async Task Sorting_by_every_column_asc_and_desc()
    {
        using var env = new TestEnv();
        await Add(env, "Zeta", "Bravo", "20000", "Ulm", "SUP", "0300 555-3", "z@example.com");
        await Add(env, "Äpfel", "Alpha", "10000", "Köln", "CUS", "0100 555-1", "a@example.com");
        await Add(env, "Mayer", "Charlie", "30000", "Aalen", "PRO", "0200 555-2", "m@example.com");
        var id = (await env.Search.SearchAsync(new ContactQuery { QuickText = "Mayer" })).Single().Id;
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });

        async Task<string[]> Order(ContactSortColumn col, bool desc) =>
            (await env.Search.SearchAsync(new ContactQuery { SortBy = col, Descending = desc })).Select(r => r.Company!).ToArray();

        Assert.Equal(new[] { "Alpha", "Bravo", "Charlie" }, await Order(ContactSortColumn.Company, false));
        Assert.Equal(new[] { "Charlie", "Bravo", "Alpha" }, await Order(ContactSortColumn.Company, true));
        Assert.Equal(new[] { "Alpha", "Charlie", "Bravo" }, await Order(ContactSortColumn.Name, false)); // Äpfel, Mayer, Zeta
        Assert.Equal(new[] { "Alpha", "Bravo", "Charlie" }, await Order(ContactSortColumn.Zip, false));
        Assert.Equal(new[] { "Charlie", "Alpha", "Bravo" }, await Order(ContactSortColumn.City, false)); // Aalen, Köln, Ulm
        Assert.Equal(new[] { "Alpha", "Charlie", "Bravo" }, await Order(ContactSortColumn.Status, false)); // status label alphabetical: Customer, Interessent, Lieferant
        Assert.Equal(new[] { "Alpha", "Charlie", "Bravo" }, await Order(ContactSortColumn.Phone, false));
        Assert.Equal("Charlie", (await Order(ContactSortColumn.LastReached, true))[0]);
        Assert.Equal("Charlie", (await Order(ContactSortColumn.LastReached, false))[2]); // never reached sorts first when ascending
    }

    [Fact]
    public async Task Search_3000_contacts_is_fast()
    {
        using var env = new TestEnv();
        await using (var conn = await env.Db.OpenConnectionAsync())
        {
            using var tx = conn.BeginTransaction();
            var rnd = new Random(1);
            string[] last = { "Müller", "Schmidt", "Kessler", "Brenner", "Weber", "Fischer", "Maier", "Huber", "Keller", "Roth" };
            for (var i = 0; i < 3000; i++)
            {
                var ln = last[rnd.Next(last.Length)] + (i % 7);
                var id = await TestSeed.InsertContactAsync(conn, ln, $"Firma {i} GmbH", (70000 + rnd.Next(9999)).ToString(), "Stadt" + (i % 40), "CUS", $"07{i % 90:00} 555-{i:0000}", $"c{i}@example.com");
                await ContactSearchIndex.RebuildAsync(conn, id);
            }
            tx.Commit();
        }
        await env.Search.SearchAsync(new ContactQuery { QuickText = "warmup" });

        var sw = Stopwatch.StartNew();
        var rows = await env.Search.SearchAsync(new ContactQuery { QuickText = "muel" });
        sw.Stop();
        Assert.NotEmpty(rows);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"quick search took {sw.ElapsedMilliseconds} ms");

        sw.Restart();
        var all = await env.Search.SearchAsync(new ContactQuery
        {
            Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "7") },
            SortBy = ContactSortColumn.LastReached,
        });
        sw.Stop();
        Assert.Equal(3000, all.Count);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"filter+sort took {sw.ElapsedMilliseconds} ms");
    }
}

public class SavedSearchTests
{
    [Fact]
    public void Query_json_roundtrip_uses_enum_names()
    {
        var q = new ContactQuery
        {
            QuickText = "müller",
            StatusCodes = { "CUS" },
            Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") },
            SortBy = ContactSortColumn.City,
            Descending = true,
        };
        var json = ContactQuerySerializer.ToJson(q);
        Assert.Contains("\"Plz\"", json);
        Assert.Contains("\"BeginsWith\"", json);
        var back = ContactQuerySerializer.FromJson(json);
        Assert.Equal("müller", back.QuickText);
        Assert.Equal(new[] { "CUS" }, back.StatusCodes.ToArray());
        Assert.Equal(q.Conditions[0], back.Conditions[0]);
        Assert.Equal(ContactSortColumn.City, back.SortBy);
        Assert.True(back.Descending);
    }

    [Fact]
    public async Task Saved_search_persists_across_reopen()
    {
        using var env = new TestEnv();
        var q = new ContactQuery { Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") } };
        var id = await env.SavedSearches.SaveAsync("PLZ 777", q);

        var reopened = new SavedSearchService(RegardDatabase.Open(env.Dir));
        var list = await reopened.ListAsync();
        var s = Assert.Single(list);
        Assert.Equal(id, s.Id);
        Assert.Equal("PLZ 777", s.Name);
        Assert.Equal("777", s.Query.Conditions[0].Value);

        await reopened.SaveAsync("PLZ 777", new ContactQuery { QuickText = "x" }); // same name updates
        Assert.Equal("x", Assert.Single(await reopened.ListAsync()).Query.QuickText);
        await reopened.DeleteAsync(id);
        Assert.Empty(await reopened.ListAsync());
    }
}
