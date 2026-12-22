using Regard.Core.Search;

namespace Regard.Core.Tests;

/// <summary>Consistency of the demo people: job title and salutation agree, person-name fields never carry a company.</summary>
public class DemoPeopleConsistencyTests : IClassFixture<DemoFixture>
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // the demo data of these tests is German

    private readonly DemoFixture _f;
    public DemoPeopleConsistencyTests(DemoFixture f) => _f = f;

    private static bool IsFeminine(string title) =>
        DemoDataGenerator.JobTitles.Any(t => t.Female == title && t.Female != t.Male);

    private static bool IsMasculine(string title) =>
        DemoDataGenerator.JobTitles.Any(t => t.Male == title && t.Female != t.Male);

    [Fact]
    public async Task Job_title_gender_follows_the_salutation()
    {
        var rows = await _f.Column("SELECT salutation || '|' || job_title FROM contact WHERE job_title IS NOT NULL AND salutation IS NOT NULL");
        Assert.True(rows.Count > 300);
        foreach (var r in rows)
        {
            var (salutation, title) = (r!.Split('|')[0], r.Split('|')[1]);
            Assert.True(DemoDataGenerator.JobTitles.Any(t => t.Male == title || t.Female == title), $"unknown title {title}");
            if (salutation == "Frau") Assert.False(IsMasculine(title), $"Frau with masculine title {title}");
            if (salutation == "Herr") Assert.False(IsFeminine(title), $"Herr with feminine title {title}");
        }
        Assert.Contains(rows, r => r!.StartsWith("Frau|") && IsFeminine(r.Split('|')[1]));   // the feminine forms are really used
    }

    [Fact]
    public async Task No_title_in_the_demo_is_a_masculine_form_for_a_woman_by_name()
    {
        // contact persons have no salutation: the first name tells the gender
        var women = new HashSet<string>(["Anna", "Petra", "Sabine", "Monika", "Claudia", "Katrin", "Susanne", "Birgit", "Andrea", "Heike", "Julia", "Nicole", "Martina", "Silke", "Ute", "Carina", "Verena", "Daniela"]);
        var rows = await _f.Column("SELECT name || '|' || job_title FROM contact_person WHERE job_title IS NOT NULL");
        Assert.NotEmpty(rows);
        foreach (var r in rows)
        {
            var parts = r!.Split('|');
            var first = parts[0].Split(' ')[0];
            if (women.Contains(first)) Assert.False(IsMasculine(parts[1]), $"{parts[0]}: {parts[1]}");
            else Assert.False(IsFeminine(parts[1]), $"{parts[0]}: {parts[1]}");
        }
    }

    [Fact]
    public async Task Person_name_fields_never_contain_a_company_name_or_legal_form()
    {
        var legal = new[] { "GmbH", "KG", "AG", "OHG", "e.K.", "& Co." };
        var names = await _f.Column("SELECT COALESCE(first_name,'') || ' ' || COALESCE(last_name,'') FROM contact");
        names.AddRange(await _f.Column("SELECT name FROM contact_person"));
        foreach (var n in names)
            foreach (var l in legal) Assert.DoesNotContain(l, n!);

        // a company contact without a person has no first or last name at all
        var companyOnly = await _f.Column("SELECT COUNT(*) FROM contact WHERE kind='company' AND (first_name IS NOT NULL OR last_name IS NOT NULL)");
        Assert.Equal("0", companyOnly[0]);

        // and no person name equals the company's name
        var same = await _f.Column("SELECT COUNT(*) FROM contact WHERE company IS NOT NULL AND (last_name = company OR first_name = company)");
        Assert.Equal("0", same[0]);
    }

    [Fact]
    public async Task Company_only_contacts_have_an_empty_person_name_in_the_list_but_a_display_name()
    {
        var rows = await new ContactSearch(_f.Db).SearchAsync(new ContactQuery());
        var companyOnly = rows.Where(r => r.PersonName == "").ToList();
        Assert.NotEmpty(companyOnly);
        Assert.All(companyOnly, r => Assert.Equal(r.Company, r.DisplayName));
        Assert.All(rows.Where(r => r.PersonName != ""), r => Assert.DoesNotContain("GmbH", r.PersonName));
    }
}
