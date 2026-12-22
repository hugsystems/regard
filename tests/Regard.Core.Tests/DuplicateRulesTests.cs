using Regard.Core.Quality;

namespace Regard.Core.Tests;

/// <summary>Duplicate rules after review R3: names decide, shared mailboxes and central phone numbers do not, no groups across companies.</summary>
public class DuplicateRulesTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private static Contact P(string? last, string? first = null, string? company = null, string? email = null, string? phone = null,
        string? zip = null, string? city = null)
    {
        var c = new Contact { LastName = last, FirstName = first, Company = company };
        if (email != null) c.Emails.Add(new Email { Address = email });
        if (phone != null) c.Phones.Add(new Phone { Number = phone });
        if (zip != null || city != null) c.Addresses.Add(new Address { Zip = zip, City = city });
        return c;
    }

    private static Contact Firm(string company, string? email = null, string? phone = null, string? zip = null) =>
        new Contact { Kind = ContactKinds.Company, Company = company }.With(email, phone, zip);

    private static async Task<IReadOnlyList<DuplicateGroup>> Groups(TestEnv env, bool includeIgnored = false) =>
        await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync(includeIgnored);

    [Fact]
    public async Task Colleagues_sharing_the_central_phone_and_the_info_address_are_no_duplicates()
    {
        using var env = new TestEnv();
        foreach (var (last, first) in new[] { ("Schmid", "Kai"), ("Weber", "Eva"), ("Koch", "Tim") })
            await env.Contacts.CreateAsync(P(last, first, "Beispiel AG", "info@beispiel.example.org", "0711 123456", "70173", "Stuttgart"));
        Assert.Empty(await Groups(env));
    }

    [Fact]
    public async Task A_contact_of_another_company_with_the_same_info_address_is_not_pulled_into_the_group()
    {
        using var env = new TestEnv();
        // the review's case: three colleagues share a central number; a person of another firm shares a generic address with one of them
        var a = await env.Contacts.CreateAsync(P("Schmid", "Kai", "Beispiel AG", "info@beispiel.example.org", "0711 123456"));
        await env.Contacts.CreateAsync(P("Weber", "Eva", "Beispiel AG", "kontakt@beispiel.example.org", "0711 123456"));
        await env.Contacts.CreateAsync(P("Koch", "Tim", "Beispiel AG", "tim@beispiel.example.org", "0711 123456"));
        await env.Contacts.CreateAsync(P("Fremd", "Fritz", "Andere GmbH", "info@beispiel.example.org", "0711 999999"));
        Assert.Empty(await Groups(env));
        Assert.True(a > 0);
    }

    [Fact]
    public async Task The_same_email_counts_when_the_names_match_spelling_variants_included()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(P("Maier", "Anna", email: "anna@firma.example.org"));
        var b = await env.Contacts.CreateAsync(P("Meier", "Anna", email: "ANNA@firma.example.org"));
        var g = Assert.Single(await Groups(env));
        Assert.Equal([a, b], g.ContactIds);
        Assert.Equal("Gleiche E-Mail-Adresse", g.Reason);
        Assert.Equal(90, g.Confidence);
    }

    [Fact]
    public async Task The_same_email_with_different_people_does_not_count()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(P("Schulz", "Uwe", email: "schulz@familie.example.org"));
        await env.Contacts.CreateAsync(P("Schulz", "Ute", email: "schulz@familie.example.org"));      // same last name, other first name
        await env.Contacts.CreateAsync(P("Lang", "Julia", email: "lang@familie.example.org"));
        await env.Contacts.CreateAsync(P("Lang", "Jürgen", email: "lang@familie.example.org"));
        await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        await env.Contacts.CreateAsync(P("Anders", "Uwe", email: "uwe@x.example.org"));               // other last name
        Assert.Empty(await Groups(env));
    }

    [Fact]
    public async Task The_same_email_counts_when_one_side_has_no_person_name()
    {
        using var env = new TestEnv();
        var firm = await env.Contacts.CreateAsync(Firm("Müller Maschinenbau", email: "chef@mueller.example.org"));
        var person = await env.Contacts.CreateAsync(P("Müller", "Hans", "Müller Maschinenbau", "chef@mueller.example.org"));
        var g = Assert.Single(await Groups(env));
        Assert.Equal([firm, person], g.ContactIds);
    }

    [Fact]
    public async Task A_generic_address_links_two_company_records_or_the_same_person_but_never_two_people()
    {
        using var env = new TestEnv();
        var f1 = await env.Contacts.CreateAsync(Firm("Alpha GmbH", email: "info@alpha.example.org"));
        var f2 = await env.Contacts.CreateAsync(Firm("Alpha", email: "INFO@alpha.example.org"));
        var same1 = await env.Contacts.CreateAsync(P("Beck", "Rita", "Beta KG", "office@beta.example.org"));
        var same2 = await env.Contacts.CreateAsync(P("Beck", "Rita", "Beta KG", "office@beta.example.org"));
        await env.Contacts.CreateAsync(P("Roth", "Sven", "Gamma", "service@gamma.example.org"));
        await env.Contacts.CreateAsync(P("Wolf", "Lea", "Gamma", "service@gamma.example.org"));
        await env.Contacts.CreateAsync(Firm("Delta", email: "vertrieb@delta.example.org"));
        await env.Contacts.CreateAsync(P("Nagel", "Tom", "Delta", "vertrieb@delta.example.org"));   // a person and the company record: not the same thing

        var groups = await Groups(env);
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.ContactIds.SequenceEqual(new[] { f1, f2 }));
        Assert.Contains(groups, g => g.ContactIds.SequenceEqual(new[] { same1, same2 }));
    }

    [Theory]
    [InlineData("info")]
    [InlineData("office")]
    [InlineData("kontakt")]
    [InlineData("mail")]
    [InlineData("zentrale")]
    [InlineData("vertrieb")]
    [InlineData("service")]
    [InlineData("sales")]
    public async Task Each_listed_generic_mailbox_is_recognised(string box)
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(P("Eins", "Anna", email: $"{box}@x.example.org"));
        await env.Contacts.CreateAsync(P("Zwei", "Berta", email: $"{box.ToUpperInvariant()}@x.example.org"));
        Assert.Empty(await Groups(env));
    }

    [Fact]
    public async Task A_shared_company_phone_links_the_same_person_but_not_colleagues_or_a_person_with_the_company()
    {
        using var env = new TestEnv();
        var a1 = await env.Contacts.CreateAsync(P("Kern", "Uwe", "Zentrale AG", phone: "0761 555000"));
        var a2 = await env.Contacts.CreateAsync(P("Kern", "Uwe", "Zentrale AG", phone: "+49 761 555000"));
        await env.Contacts.CreateAsync(P("Roth", "Sven", "Zentrale AG", phone: "0761 555000"));
        await env.Contacts.CreateAsync(Firm("Zentrale AG", phone: "0761 555000"));
        var g = Assert.Single(await Groups(env));
        Assert.Equal([a1, a2], g.ContactIds);
        Assert.Equal("Gleiche Telefonnummer", g.Reason);
    }

    [Fact]
    public async Task A_group_never_mixes_different_companies_even_when_addresses_link_the_chain()
    {
        using var env = new TestEnv();
        // Anna Mey at two employers with one email: a direct link, but it would put two companies into one group
        await env.Contacts.CreateAsync(P("Mey", "Anna", "Erste GmbH", "anna@mail.example.org", zip: "10115"));
        await env.Contacts.CreateAsync(P("Mey", "Anna", "Zweite AG", "anna@mail.example.org", zip: "80331"));
        Assert.Empty(await Groups(env));

        // within one company the same person is still found
        var c = await env.Contacts.CreateAsync(P("Mey", "Anna", "Erste GmbH", "anna@mail.example.org", zip: "10115"));
        var g = Assert.Single(await Groups(env));
        Assert.Contains(c, g.ContactIds);
        Assert.Equal(2, g.ContactIds.Count);
    }

    [Fact]
    public async Task Company_and_zip_still_groups_two_records_of_one_company_and_keeps_colleagues_apart()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(Firm("Müller Maschinenbau GmbH", zip: "79100"));
        var b = await env.Contacts.CreateAsync(Firm("Mueller Maschinenbau GmbH & Co. KG", zip: "79100"));
        await env.Contacts.CreateAsync(P("Schmid", "Kai", "Beispiel AG", zip: "10115"));
        await env.Contacts.CreateAsync(P("Weber", "Eva", "Beispiel AG", zip: "10115"));
        var g = Assert.Single(await Groups(env));
        Assert.Equal([a, b], g.ContactIds);
    }

    [Fact]
    public async Task LooseName_unifies_the_usual_variants()
    {
        foreach (var name in new[] { "Maier", "Meier", "Mayer", "Meyer" }) Assert.Equal("meier", DataQualityService.LooseName(name));
        Assert.Equal(DataQualityService.LooseName("Schmid"), DataQualityService.LooseName("Schmidt"));
        Assert.NotEqual(DataQualityService.LooseName("Schulz"), DataQualityService.LooseName("Schmid"));
        Assert.Equal("", DataQualityService.LooseName(null));
        await Task.CompletedTask;
    }

    // ---- "Gruppe ignorieren" ----

    [Fact]
    public async Task An_ignored_group_leaves_the_list_comes_back_with_include_ignored_and_can_be_unignored()
    {
        using var env = new TestEnv();
        var q = new DataQualityService(env.Db, env.Time);
        var a = await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        var b = await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        Assert.Single(await q.FindDuplicatesAsync());

        await q.IgnoreDuplicateGroupAsync([b, a]);   // order does not matter
        Assert.Empty(await q.FindDuplicatesAsync());
        var shown = Assert.Single(await q.FindDuplicatesAsync(includeIgnored: true));
        Assert.True(shown.Ignored);
        Assert.Equal([a, b], Assert.Single(await q.ListIgnoredDuplicateGroupsAsync()));

        await q.IgnoreDuplicateGroupAsync([a, b]);   // twice: still one row
        Assert.Single(await q.ListIgnoredDuplicateGroupsAsync());

        Assert.True(await q.UnignoreDuplicateGroupAsync([a, b]));
        Assert.False(await q.UnignoreDuplicateGroupAsync([a, b]));
        var back = Assert.Single(await q.FindDuplicatesAsync());
        Assert.False(back.Ignored);
    }

    [Fact]
    public async Task A_group_that_gets_a_new_member_shows_up_again_and_a_smaller_one_stays_hidden()
    {
        using var env = new TestEnv();
        var q = new DataQualityService(env.Db, env.Time);
        var a = await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        var b = await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        await q.IgnoreDuplicateGroupAsync([a, b]);

        var c = await env.Contacts.CreateAsync(P("Kern", "Uwe", email: "uwe@x.example.org"));
        var again = Assert.Single(await q.FindDuplicatesAsync());
        Assert.Equal([a, b, c], again.ContactIds);

        await q.IgnoreDuplicateGroupAsync([a, b, c]);
        await env.Contacts.DeleteAsync(c);
        Assert.Empty(await q.FindDuplicatesAsync());   // [a,b] is part of the ignored [a,b,c]
    }

    [Fact]
    public async Task Ignoring_needs_two_existing_contacts()
    {
        using var env = new TestEnv();
        var q = new DataQualityService(env.Db, env.Time);
        var a = await env.Contacts.CreateAsync(P("A"));
        var b = await env.Contacts.CreateAsync(P("B"));
        var gone = await env.Contacts.CreateAsync(P("C"));
        await env.Contacts.DeleteAsync(gone);
        await Assert.ThrowsAsync<RegardValidationException>(() => q.IgnoreDuplicateGroupAsync([a]));
        var missing = await Assert.ThrowsAsync<RegardValidationException>(() => q.IgnoreDuplicateGroupAsync([a, 9999]));
        Assert.True(missing.NotFound);
        await Assert.ThrowsAsync<RegardValidationException>(() => q.IgnoreDuplicateGroupAsync([a, gone]));
        Assert.Empty(await q.ListIgnoredDuplicateGroupsAsync());
        Assert.True(b > 0);
    }

    // ---- --if-not-exists uses the same rules ----

    [Fact]
    public async Task FindExisting_creates_a_colleague_but_finds_the_same_person_and_ignores_generic_addresses()
    {
        using var env = new TestEnv();
        var q = new DataQualityService(env.Db, env.Time);
        var anna = await env.Contacts.CreateAsync(P("Schmidt", "Anna", "Müller Maschinenbau GmbH", "anna@mueller.example.org", zip: "70173", city: "Stuttgart"));

        // the review's case: another person of the same company and ZIP is no duplicate
        Assert.Null(await q.FindExistingAsync(P("Fischer", "Hans", "Mueller Maschinenbau", zip: "70173")));
        // the same person again, spelled differently
        Assert.Equal(anna, await q.FindExistingAsync(P("Schmid", "Anna", "Mueller Maschinenbau", zip: "70173")));
        // a company record of the same company and ZIP is found (it has no person name)
        Assert.Equal(anna, await q.FindExistingAsync(Firm("Müller Maschinenbau", zip: "70173")));
        // same address, other person
        Assert.Null(await q.FindExistingAsync(P("Fischer", "Hans", email: "anna@mueller.example.org")));
        // a generic mailbox never makes two people one
        var info = await env.Contacts.CreateAsync(P("Beck", "Rita", "Beta KG", "info@beta.example.org"));
        Assert.Null(await q.FindExistingAsync(P("Roth", "Sven", "Beta KG", "info@beta.example.org")));
        Assert.Equal(info, await q.FindExistingAsync(P("Beck", "Rita", "Beta KG", "info@beta.example.org")));
    }

    [Fact]
    public async Task FindExisting_also_finds_a_person_without_email_by_name_and_city()
    {
        using var env = new TestEnv();
        var q = new DataQualityService(env.Db, env.Time);
        var id = await env.Contacts.CreateAsync(P("Kessler", "Jan", city: "Freiburg"));
        Assert.Equal(id, await q.FindExistingAsync(P("KESSLER", "jan", city: "freiburg")));
        Assert.Null(await q.FindExistingAsync(P("Kessler", "Jan", city: "Ulm")));
        Assert.Null(await q.FindExistingAsync(P("Kessler")));   // a name alone is no match
    }
}

internal static class ContactBuilder
{
    public static Contact With(this Contact c, string? email, string? phone, string? zip)
    {
        if (email != null) c.Emails.Add(new Email { Address = email });
        if (phone != null) c.Phones.Add(new Phone { Number = phone });
        if (zip != null) c.Addresses.Add(new Address { Zip = zip });
        return c;
    }
}
