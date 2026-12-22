using Regard.Core.Export;
using Regard.Core.Quality;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Core.Tests;

/// <summary>
/// W8: a contact is valid as soon as one meaningful field is filled (first name, last name, company, phone, email, address line,
/// contact person). Its display name falls back to the email address, then the phone number, then "(no name)".
/// </summary>
public class ContactMinimumFieldsTests
{
    public static IEnumerable<object[]> OneFieldOnly() =>
    [
        [new Contact { FirstName = "Anna" }],
        [new Contact { LastName = "Meier" }],
        [new Contact { Company = "Sample Ltd" }],
        [new Contact { Phones = { new Phone { Number = "0711 5551234" } } }],
        [new Contact { Emails = { new Email { Address = "a@example.org" } } }],
        [new Contact { Addresses = { new Address { City = "Berlin" } } }],
        [new Contact { Addresses = { new Address { Street = "Hauptweg 1" } } }],
        [new Contact { ContactPersons = { new ContactPerson { Name = "Eva Beispiel" } } }],
    ];

    [Theory]
    [MemberData(nameof(OneFieldOnly))]
    public async Task One_filled_field_is_enough(Contact contact)
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(contact);
        Assert.NotNull(await env.Contacts.GetAsync(id));
    }

    [Fact]
    public async Task A_completely_empty_contact_is_refused_with_the_new_message()
    {
        using var env = new TestEnv();
        var ex = await Assert.ThrowsAsync<RegardValidationException>(() => env.Contacts.CreateAsync(new Contact()));
        Assert.Equal("Contact.Error.Empty", ex.Key);
        using (Loc.Scope("en")) Assert.Equal("Fill in at least one field.", RegardValidationException.Of("Contact.Error.Empty").Message);
        using (Loc.Scope("de")) Assert.Equal("Bitte fülle mindestens ein Feld aus.", RegardValidationException.Of("Contact.Error.Empty").Message);
    }

    [Fact]
    public async Task Blank_rows_and_a_status_alone_do_not_count()
    {
        using var env = new TestEnv();
        var onlyBlanks = new Contact
        {
            FirstName = "  ", StatusCode = "CUS", JobTitle = "Buyer",
            Phones = { new Phone { Number = " " } }, Emails = { new Email { Address = "" } }, Addresses = { new Address { Street = " " } },
            ContactPersons = { new ContactPerson { Name = " " } },
        };
        Assert.False(ContactService.HasContent(onlyBlanks));
        await Assert.ThrowsAsync<RegardValidationException>(() => env.Contacts.CreateAsync(onlyBlanks));
    }

    [Fact]
    public async Task Update_to_an_empty_contact_is_refused_too()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Meier" });
        var c = (await env.Contacts.GetAsync(id))!;
        c.LastName = null;
        await Assert.ThrowsAsync<RegardValidationException>(() => env.Contacts.UpdateAsync(c));
    }

    [Fact]
    public void Display_name_falls_back_to_email_then_phone_then_no_name()
    {
        using var _ = Loc.Scope("en");
        Assert.Equal("Meier, Anna", ContactSearch.DisplayName(new Contact { FirstName = "Anna", LastName = "Meier", Company = "X", Emails = { new Email { Address = "a@example.org" } } }));
        Assert.Equal("Sample Ltd", ContactSearch.DisplayName(new Contact { Company = "Sample Ltd" }));
        Assert.Equal("Anna", ContactSearch.DisplayName(new Contact { FirstName = "Anna" }));
        Assert.Equal("a@example.org", ContactSearch.DisplayName(new Contact { Emails = { new Email { Address = " a@example.org " } }, Phones = { new Phone { Number = "0711 1" } } }));
        Assert.Equal("0711 1", ContactSearch.DisplayName(new Contact { Phones = { new Phone { Number = "0711 1" } } }));
        Assert.Equal("(no name)", ContactSearch.DisplayName(new Contact { Addresses = { new Address { City = "Berlin" } } }));
        using (Loc.Scope("de")) Assert.Equal("(ohne Namen)", ContactSearch.DisplayName(new Contact { Addresses = { new Address { City = "Berlin" } } }));
    }

    [Fact]
    public async Task List_rows_search_and_sorting_cope_with_contacts_without_a_name()
    {
        using var env = new TestEnv();
        using var _ = Loc.Scope("en");
        var mailOnly = await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "zoe@example.org" } } });
        var phoneOnly = await env.Contacts.CreateAsync(new Contact { Phones = { new Phone { Number = "0711 5551234" } } });
        var cityOnly = await env.Contacts.CreateAsync(new Contact { Addresses = { new Address { City = "Hamburg" } } });
        await env.Contacts.CreateAsync(new Contact { LastName = "Anders", FirstName = "Anna" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Maier" });

        var rows = await env.Search.SearchAsync(new ContactQuery());
        Assert.Equal(5, rows.Count);
        Assert.Equal("zoe@example.org", rows.Single(r => r.Id == mailOnly).DisplayName);
        Assert.Equal("0711 5551234", rows.Single(r => r.Id == phoneOnly).DisplayName);
        Assert.Equal("(no name)", rows.Single(r => r.Id == cityOnly).DisplayName);
        Assert.Equal("", rows.Single(r => r.Id == mailOnly).PersonName);

        // sorted by what is shown: Anders, (no name) is last as nothing sorts by it... the names with text come in alphabetical order
        var names = rows.Select(r => r.DisplayName).ToList();
        Assert.True(names.IndexOf("Anders, Anna") < names.IndexOf("Maier"));
        Assert.True(names.IndexOf("0711 5551234") < names.IndexOf("Anders, Anna"));   // digits before letters
        Assert.True(names.IndexOf("Maier") < names.IndexOf("zoe@example.org"));

        // quick search finds them by their only field
        Assert.Equal([mailOnly], (await env.Search.SearchAsync(new ContactQuery { QuickText = "zoe@example.org" })).Select(r => r.Id));
        Assert.Equal([phoneOnly], (await env.Search.SearchAsync(new ContactQuery { QuickText = "5551234" })).Select(r => r.Id));
        Assert.Equal([cityOnly], (await env.Search.SearchAsync(new ContactQuery { QuickText = "Hamburg" })).Select(r => r.Id));
    }

    [Fact]
    public async Task Duplicates_and_if_not_exists_cope_with_contacts_that_only_have_an_email()
    {
        using var env = new TestEnv();
        var quality = new DataQualityService(env.Db, env.Time);
        await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "same@example.org" } } });
        await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "SAME@example.org" } } });
        await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "other@example.org" } } });

        var group = Assert.Single(await quality.FindDuplicatesAsync());
        Assert.Equal(2, group.ContactIds.Count);
        var report = await quality.AnalyzeAsync();
        Assert.All(report.Issues.Where(i => i.Kind == QualityIssueKind.MissingLastNameAndCompany),
            i => Assert.EndsWith("@example.org", i.DisplayName, StringComparison.OrdinalIgnoreCase));   // named by the email address
        Assert.Contains(report.Issues, i => i.Kind == QualityIssueKind.MissingLastNameAndCompany);   // still only a hint, never an error

        var candidate = new Contact { Emails = { new Email { Address = "other@example.org" } } };
        Assert.NotNull(await quality.FindExistingAsync(candidate));
        Assert.Null(await quality.FindExistingAsync(new Contact { Emails = { new Email { Address = "new@example.org" } } }));
    }

    [Fact]
    public async Task Merge_and_its_dialog_name_the_contacts_without_a_name_by_their_email()
    {
        using var env = new TestEnv();
        using var _ = Loc.Scope("en");
        var a = await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "same@example.org" } } });
        var b = await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "same@example.org" } }, Phones = { new Phone { Number = "0711 1" } } });
        var merge = new ContactMergeService(env.Db, env.Time);
        var plan = new MergePlan(a, [b], new Dictionary<string, long>());
        var preview = await merge.PreviewAsync(plan);
        Assert.NotEmpty(preview.Fields);
        await merge.MergeAsync(plan);
        var kept = (await env.Contacts.GetAsync(a))!;
        Assert.Single(kept.Emails);
        Assert.Single(kept.Phones);
        var history = await env.History.GetForContactAsync(a);
        Assert.Contains(history, h => h.Details != null && h.Details.Contains("same@example.org"));   // the merged contact is named by its email
    }

    [Fact]
    public async Task Export_writes_the_fallback_name()
    {
        using var env = new TestEnv();
        using var _ = Loc.Scope("en");
        await env.Contacts.CreateAsync(new Contact { Emails = { new Email { Address = "zoe@example.org" } } });
        var path = Path.Combine(env.Dir, "out.xlsx");
        var count = await new Services.ContactExportService(env.Db).ExportAsync(new ContactQuery(), [ExportColumn.Name, ExportColumn.Email], path);
        Assert.Equal(1, count);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Assert.Equal("zoe@example.org", wb.Worksheet(1).Cell(2, 1).GetString());
    }
}
