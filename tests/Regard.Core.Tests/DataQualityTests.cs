using Regard.Core.Quality;

namespace Regard.Core.Tests;

public class DataQualityTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private static Contact Person(string last, string? first = "Anna", string? company = null, string? zip = "79100", string? city = "Freiburg",
        string? email = "anna@example.com", string? phone = "0761 123456", string status = "CUS")
    {
        var c = new Contact { LastName = last, FirstName = first, Company = company, StatusCode = status };
        if (zip != null || city != null) c.Addresses.Add(new Address { Street = "Weg 1", Zip = zip, City = city });
        if (email != null) c.Emails.Add(new Email { Address = email });
        if (phone != null) c.Phones.Add(new Phone { Number = phone });
        return c;
    }

    private static async Task<IReadOnlyList<QualityIssue>> IssuesOf(TestEnv env, long id)
    {
        var report = await new DataQualityService(env.Db, env.Time).AnalyzeAsync();
        return report.Issues.Where(i => i.ContactId == id).ToList();
    }

    [Fact]
    public async Task Complete_contact_has_no_issues_and_empty_database_scores_100()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var empty = await service.AnalyzeAsync();
        Assert.Equal(0, empty.ContactCount);
        Assert.Equal(100, empty.Score);

        var id = await env.Contacts.CreateAsync(Person("Meier"));
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow().AddDays(-3), Subject = "Rückruf" });
        var report = await service.AnalyzeAsync();
        Assert.Equal(1, report.ContactCount);
        Assert.Equal(0, report.ContactsWithIssues);
        Assert.Empty(report.Issues);
        Assert.Equal(100, report.Score);
    }

    [Fact]
    public async Task Missing_values_are_reported_per_kind()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Leer" });
        var kinds = (await IssuesOf(env, id)).Select(i => i.Kind).ToHashSet();
        Assert.Contains(QualityIssueKind.MissingFirstName, kinds);
        Assert.Contains(QualityIssueKind.MissingPhone, kinds);
        Assert.Contains(QualityIssueKind.MissingEmail, kinds);
        Assert.Contains(QualityIssueKind.MissingAddress, kinds);
        Assert.Contains(QualityIssueKind.NoStatus, kinds);
        Assert.DoesNotContain(QualityIssueKind.MissingZipOrCity, kinds);
        Assert.DoesNotContain(QualityIssueKind.InvalidEmail, kinds);
    }

    [Fact]
    public async Task Company_without_person_name_needs_no_first_name()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Muster GmbH", StatusCode = "CUS" });
        Assert.DoesNotContain(await IssuesOf(env, id), i => i.Kind == QualityIssueKind.MissingFirstName);
    }

    [Fact]
    public async Task Invalid_email_phone_and_incomplete_address_are_reported_with_detail()
    {
        using var env = new TestEnv();
        var c = Person("Falsch", zip: null, city: "Köln", email: "kein-at-zeichen", phone: "abc");
        var id = await env.Contacts.CreateAsync(c);
        var issues = await IssuesOf(env, id);
        Assert.Contains(issues, i => i.Kind == QualityIssueKind.InvalidEmail && i.Detail.Contains("kein-at-zeichen"));
        Assert.Contains(issues, i => i.Kind == QualityIssueKind.InvalidPhone && i.Detail.Contains("abc"));
        Assert.Contains(issues, i => i.Kind == QualityIssueKind.MissingZipOrCity && i.Detail.Contains("PLZ"));
    }

    [Theory]
    [InlineData("+49 (761) 12 34-56", false)]
    [InlineData("0761/123456", false)]
    [InlineData("12", true)]
    [InlineData("0761 abc", true)]
    [InlineData("1234567890123456789", true)]
    public async Task Phone_validity(string number, bool invalid)
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Person("Tel", phone: number));
        Assert.Equal(invalid, (await IssuesOf(env, id)).Any(i => i.Kind == QualityIssueKind.InvalidPhone));
    }

    [Fact]
    public async Task Contact_without_last_name_and_company_is_reported()
    {
        using var env = new TestEnv();
        long id;
        await using (var conn = await env.Db.OpenConnectionAsync())
            id = await TestSeed.InsertContactAsync(conn, "x", null, "79100", "Freiburg", "CUS", "0761111", "a@b.example.org");
        await using (var conn = await env.Db.OpenConnectionAsync())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE contact SET last_name=NULL WHERE id=$i";
            cmd.Parameters.AddWithValue("$i", id);
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Contains(await IssuesOf(env, id), i => i.Kind == QualityIssueKind.MissingLastNameAndCompany);
    }

    [Fact]
    public async Task History_older_than_two_years_or_missing_is_reported_but_contact_changed_entries_do_not_count()
    {
        using var env = new TestEnv(); // now = 2026-06-10
        var old = await env.Contacts.CreateAsync(Person("Alt"));
        await env.History.AddAsync(new HistoryEntry { ContactId = old, Type = HistoryTypes.Call, OccurredAt = new DateTimeOffset(2023, 3, 1, 9, 0, 0, TimeSpan.FromHours(1)), Subject = "alt" });
        var recent = await env.Contacts.CreateAsync(Person("Neu"));
        await env.History.AddAsync(new HistoryEntry { ContactId = recent, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow().AddMonths(-2), Subject = "neu" });
        var edited = await env.Contacts.CreateAsync(Person("Geaendert")); // the "Kontakt geändert" entry of an edit is not contact history
        await env.Contacts.UpdateAsync((await env.Contacts.GetAsync(edited))!);

        Assert.Contains(await IssuesOf(env, old), i => i.Kind == QualityIssueKind.NoHistoryForYears && i.Detail.Contains("2023"));
        Assert.DoesNotContain(await IssuesOf(env, recent), i => i.Kind == QualityIssueKind.NoHistoryForYears);
        Assert.DoesNotContain(await IssuesOf(env, edited), i => i.Kind == QualityIssueKind.NoHistoryForYears); // created today: too young to flag
    }

    [Fact]
    public async Task Open_activity_in_the_past_is_overdue_done_or_future_is_not()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(Person("Termin"));
        var now = env.Time.GetLocalNow();
        await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "Angebot nachfassen", Start = now.AddDays(-5), ContactIds = { id } });
        await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "Zukunft", Start = now.AddDays(5), ContactIds = { id } });
        var done = await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "Erledigt", Start = now.AddDays(-9), ContactIds = { id } });
        await env.Activities.CompleteAsync(done, "ok");

        var overdue = (await IssuesOf(env, id)).Where(i => i.Kind == QualityIssueKind.OverdueOpenActivity).ToList();
        Assert.Single(overdue);
        Assert.Contains("Angebot nachfassen", overdue[0].Detail);
    }

    [Fact]
    public async Task Deleted_contacts_are_ignored_and_score_reflects_the_share_of_bad_contacts()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var good = await env.Contacts.CreateAsync(Person("Gut"));
        await env.History.AddAsync(new HistoryEntry { ContactId = good, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });
        var bad = await env.Contacts.CreateAsync(new Contact { LastName = "Schlecht" });
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Weg" });
        await env.Contacts.DeleteAsync(gone);

        var report = await service.AnalyzeAsync();
        Assert.Equal(2, report.ContactCount);
        Assert.Equal(1, report.ContactsWithIssues);
        Assert.DoesNotContain(report.Issues, i => i.ContactId == gone);
        Assert.InRange(report.Score, 1, 99);
        Assert.Equal(report.Issues.GroupBy(i => i.Kind).ToDictionary(g => g.Key, g => g.Count()), report.Counts.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value));
        Assert.All(report.Issues, i => Assert.Equal(bad, i.ContactId));
        Assert.True(report.Counts.ContainsKey(QualityIssueKind.InvalidPhone)); // every kind is present, also with 0
    }

    // ---- duplicates ----

    [Fact]
    public async Task Same_company_and_zip_ignoring_legal_form_are_a_group_but_different_people_are_not()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Müller Maschinenbau GmbH",
            Addresses = { new Address { Zip = "79100", City = "Freiburg" } } });
        var b = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Mueller Maschinenbau GmbH & Co. KG",
            Addresses = { new Address { Zip = "79100", City = "Freiburg" } } });
        var other = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Müller Maschinenbau",
            Addresses = { new Address { Zip = "80331", City = "München" } } });
        // two colleagues of one company are not duplicates of each other
        var p1 = await env.Contacts.CreateAsync(new Contact { LastName = "Schmid", FirstName = "Kai", Company = "Beispiel AG", Addresses = { new Address { Zip = "10115", City = "Berlin" } } });
        var p2 = await env.Contacts.CreateAsync(new Contact { LastName = "Weber", FirstName = "Eva", Company = "Beispiel AG", Addresses = { new Address { Zip = "10115", City = "Berlin" } } });

        var groups = await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync();
        var g = Assert.Single(groups);
        Assert.Equal(new[] { a, b }, g.ContactIds);
        Assert.Equal("Gleiche Firma und PLZ", g.Reason);
        Assert.InRange(g.Confidence, 1, 100);
        Assert.DoesNotContain(groups, x => x.ContactIds.Contains(other) || x.ContactIds.Contains(p1) || x.ContactIds.Contains(p2));
    }

    [Fact]
    public async Task Same_email_phone_or_name_and_city_group_and_groups_merge_transitively()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(Person("Kern", "Uwe", email: "UWE@Example.com", phone: "0761 111", city: "Freiburg"));
        var b = await env.Contacts.CreateAsync(Person("Kern", "Uwe", email: "uwe@example.com ", phone: "+49 761 22222", city: "Basel"));   // same person: same email
        var c = await env.Contacts.CreateAsync(Person("Kern", "Uwe", email: "max@x.example.org", phone: "0761 22222", city: "Bern"));   // same phone as b
        var d = await env.Contacts.CreateAsync(Person("Kern", "Uwe", email: "u2@example.com", phone: "0000 55555", city: "Freiburg")); // same name + city as a
        var lone = await env.Contacts.CreateAsync(Person("Allein", "Ida", email: "ida@x.example.org", phone: "0761 99999", city: "Ulm"));

        var groups = await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync();
        var g = Assert.Single(groups); // a-b (email), b-c (phone), a-d (name+city) -> one group
        Assert.Equal(new[] { a, b, c, d }, g.ContactIds);
        Assert.DoesNotContain(lone, g.ContactIds);
        Assert.Equal(90, g.Confidence); // the best rule that links the group (same email)
        Assert.Contains("E-Mail", g.Reason);
        Assert.Contains("Telefon", g.Reason);
    }

    [Fact]
    public async Task Deleted_contacts_and_one_contact_with_the_same_value_twice_are_no_duplicates()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(Person("Doppelt", email: "x@y.example.org", phone: "0761 55555"));
        var twice = await env.Contacts.GetAsync(a);
        twice!.Emails.Add(new Email { Address = "x@y.example.org" });
        await env.Contacts.UpdateAsync(twice);
        var gone = await env.Contacts.CreateAsync(Person("Geloescht", email: "x@y.example.org", phone: "0761 55555"));
        await env.Contacts.DeleteAsync(gone);
        Assert.Empty(await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync());
    }

    [Fact]
    public async Task Short_phone_numbers_do_not_make_duplicates()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(Person("A", email: "a@x.example.org", phone: "112"));
        await env.Contacts.CreateAsync(Person("B", email: "b@x.example.org", phone: "112"));
        Assert.Empty(await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync());
    }

    [Fact]
    public async Task FindExisting_matches_company_zip_or_name_and_email()
    {
        using var env = new TestEnv();
        var firm = await env.Contacts.CreateAsync(new Contact { Kind = ContactKinds.Company, Company = "Beispiel GmbH", Addresses = { new Address { Zip = "79100" } } });
        var person = await env.Contacts.CreateAsync(Person("Kessler", "Jan", email: "jan@kessler.example.org"));
        var service = new DataQualityService(env.Db, env.Time);

        Assert.Equal(firm, await service.FindExistingAsync(new Contact { Company = "beispiel gmbh", Addresses = { new Address { Zip = "79100" } } }));
        Assert.Null(await service.FindExistingAsync(new Contact { Company = "Beispiel GmbH", Addresses = { new Address { Zip = "11111" } } }));
        Assert.Equal(person, await service.FindExistingAsync(new Contact { LastName = "KESSLER", FirstName = "jan", Emails = { new Email { Address = "Jan@Kessler.example.org" } } }));
        Assert.Null(await service.FindExistingAsync(new Contact { LastName = "Kessler", FirstName = "Jan", Emails = { new Email { Address = "anders@kessler.example.org" } } }));
        Assert.Null(await service.FindExistingAsync(new Contact { LastName = "Kessler" })); // a name alone is no match
    }
}
