using Regard.Core.Demo;
using Regard.Core.Services;

namespace Regard.Core.Tests;

public class HolidayTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    [Fact]
    public void Baden_Wuerttemberg_2026_has_the_known_dates()
    {
        var names = HolidayService.ForYear(2026, "BW").ToDictionary(h => h.Date, h => h.Name);
        Assert.Equal("Neujahr", names[new DateTime(2026, 1, 1)]);
        Assert.Equal("Heilige Drei Könige", names[new DateTime(2026, 1, 6)]);
        Assert.Equal("Karfreitag", names[new DateTime(2026, 4, 3)]);
        Assert.Equal("Ostermontag", names[new DateTime(2026, 4, 6)]);
        Assert.Equal("Christi Himmelfahrt", names[new DateTime(2026, 5, 14)]);
        Assert.Equal("Pfingstmontag", names[new DateTime(2026, 5, 25)]);
        Assert.Equal("Fronleichnam", names[new DateTime(2026, 6, 4)]);
        Assert.Equal("Tag der Deutschen Einheit", names[new DateTime(2026, 10, 3)]);
        Assert.Equal("Allerheiligen", names[new DateTime(2026, 11, 1)]);
        Assert.Equal("2. Weihnachtstag", names[new DateTime(2026, 12, 26)]);
        Assert.Equal(12, names.Count);
    }

    [Fact]
    public void Regions_differ()
    {
        Assert.Null(HolidayService.NameOf(new DateTime(2026, 6, 4), "NI"));      // no Fronleichnam in Niedersachsen
        Assert.Equal("Reformationstag", HolidayService.NameOf(new DateTime(2026, 10, 31), "NI"));
        Assert.Null(HolidayService.NameOf(new DateTime(2026, 10, 31), "BW"));
        Assert.Equal("Buß- und Bettag", HolidayService.NameOf(new DateTime(2026, 11, 18), "SN"));
        Assert.Equal("Internationaler Frauentag", HolidayService.NameOf(new DateTime(2026, 3, 8), "BE"));
        Assert.Equal("Weltkindertag", HolidayService.NameOf(new DateTime(2026, 9, 20), "TH"));
    }

    [Fact]
    public void Every_region_has_at_least_the_nine_national_holidays_and_unknown_falls_back_to_BW()
    {
        foreach (var (code, _) in HolidayService.Regions)
            Assert.True(HolidayService.ForYear(2026, code).Count >= 9, code);
        Assert.Equal(16, HolidayService.Regions.Count);
        Assert.Equal(HolidayService.ForYear(2026, "BW").Count, HolidayService.ForYear(2026, "XX").Count);
    }

    [Fact]
    public void Demo_calendar_holidays_of_BW_are_all_known_to_the_service()
    {
        // The demo generator avoids these days (it also avoids 24.12. and 31.12.): every date it treats as a holiday must be a real one.
        for (var d = new DateTime(2025, 1, 1); d.Year <= 2027; d = d.AddDays(1))
            if (DemoCalendar.IsPublicHoliday(d) && !(d.Month == 12 && d.Day is 24 or 31))
                Assert.NotNull(HolidayService.NameOf(d, "BW"));
    }

    [Fact]
    public void Between_spans_a_year_boundary()
    {
        var list = HolidayService.Between(new DateTime(2026, 12, 20), new DateTime(2027, 1, 7), "BW");
        Assert.Equal(["1. Weihnachtstag", "2. Weihnachtstag", "Neujahr", "Heilige Drei Könige"], list.Select(h => h.Name));
    }

    [Fact]
    public void Region_names_and_codes_normalize()
    {
        Assert.Equal("BW", HolidayService.NormalizeRegion("bw"));
        Assert.Equal("NW", HolidayService.NormalizeRegion("Nordrhein-Westfalen"));
        Assert.Null(HolidayService.NormalizeRegion("Atlantis"));
    }

    [Fact]
    public async Task Region_setting_defaults_to_BW_persists_and_rejects_unknown()
    {
        using var env = new TestEnv();
        var svc = new HolidayService(env.Db);
        Assert.Equal("BW", await svc.GetRegionAsync());
        await svc.SetRegionAsync("by");
        Assert.Equal("BY", await new HolidayService(env.Db).GetRegionAsync());
        var ex = await Assert.ThrowsAsync<RegardValidationException>(() => svc.SetRegionAsync("Atlantis"));
        Assert.Equal("Holidays.Error.Region", ex.Key);
        Assert.Equal("BY", await svc.GetRegionAsync());
    }
}
