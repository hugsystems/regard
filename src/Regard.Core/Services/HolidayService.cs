using Regard.Core.Data;
using Regard.Core.Demo;
using Regard.Localization;

namespace Regard.Core.Services;

public sealed record Holiday(DateTime Date, string Name);

/// <summary>
/// Public holidays of the German states (the calendar marks them) and the setting which state is meant (default "BW"). Holiday names follow the language in effect.
/// The holiday rules are static and need no database; only <see cref="GetRegionAsync"/> and <see cref="SetRegionAsync"/> do.
/// </summary>
public sealed class HolidayService
{
    public const string DefaultRegion = "BW";
    private const string MetaKey = "calendar.holidayRegion";

    private static readonly string[] RegionCodes =
        ["BW", "BY", "BE", "BB", "HB", "HH", "HE", "MV", "NI", "NW", "RP", "SL", "SN", "ST", "SH", "TH"];

    private static readonly System.Globalization.CultureInfo[] Languages =
        [System.Globalization.CultureInfo.GetCultureInfo("en"), System.Globalization.CultureInfo.GetCultureInfo("de")];

    /// <summary>The 16 states: code and name in the current language, in the order of the picker.</summary>
    public static IReadOnlyList<(string Code, string Name)> Regions => RegionCodes.Select(c => (c, Loc.Get("Holiday.Region." + c))).ToList();

    private static string Name(string key) => Loc.Get("Holiday." + key);

    private readonly RegardDatabase _db;

    public HolidayService(RegardDatabase db) => _db = db;

    /// <summary>The code ("BW") for a code or a state name in any case ("baden-württemberg"); null when unknown.</summary>
    public static string? NormalizeRegion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        foreach (var code in RegionCodes)
        {
            if (string.Equals(code, t, StringComparison.OrdinalIgnoreCase)) return code;
            foreach (var language in Languages)   // the name in English or German, whichever language is in effect
                if (string.Equals(Loc.Get("Holiday.Region." + code, language), t, StringComparison.OrdinalIgnoreCase)) return code;
        }
        return null;
    }

    public static string RegionName(string code) => RegionCodes.Contains(code) ? Loc.Get("Holiday.Region." + code) : code;

    public async Task<string> GetRegionAsync(CancellationToken ct = default) =>
        NormalizeRegion(await MetaStore.GetAsync(_db, MetaKey, ct)) ?? DefaultRegion;

    public async Task SetRegionAsync(string region, CancellationToken ct = default)
    {
        var code = NormalizeRegion(region)
            ?? throw RegardValidationException.Of("Holidays.Error.Region", region, string.Join(", ", RegionCodes));
        await MetaStore.SetAsync(_db, MetaKey, code, ct);
    }

    /// <summary>The public holidays of <paramref name="year"/> in <paramref name="region"/>, ordered by date.</summary>
    public static IReadOnlyList<Holiday> ForYear(int year, string region = DefaultRegion)
    {
        var code = NormalizeRegion(region) ?? DefaultRegion;
        var easter = DemoCalendar.EasterSunday(year);
        var list = new List<Holiday>
        {
            new(new DateTime(year, 1, 1), Name("NewYear")),
            new(easter.AddDays(-2), Name("GoodFriday")),
            new(easter.AddDays(1), Name("EasterMonday")),
            new(new DateTime(year, 5, 1), Name("LabourDay")),
            new(easter.AddDays(39), Name("Ascension")),
            new(easter.AddDays(50), Name("WhitMonday")),
            new(new DateTime(year, 10, 3), Name("UnityDay")),
            new(new DateTime(year, 12, 25), Name("Christmas1")),
            new(new DateTime(year, 12, 26), Name("Christmas2")),
        };
        void Add(DateTime date, string name, params string[] states)
        {
            if (states.Contains(code)) list.Add(new Holiday(date, name));
        }
        Add(new DateTime(year, 1, 6), Name("Epiphany"), "BW", "BY", "ST");
        if (year >= 2019) Add(new DateTime(year, 3, 8), Name("WomensDay"), "BE");
        if (year >= 2023) Add(new DateTime(year, 3, 8), Name("WomensDay"), "MV");
        Add(easter, Name("EasterSunday"), "BB");
        Add(easter.AddDays(49), Name("WhitSunday"), "BB");
        Add(easter.AddDays(60), Name("CorpusChristi"), "BW", "BY", "HE", "NW", "RP", "SL");
        Add(new DateTime(year, 8, 15), Name("Assumption"), "SL");
        if (year >= 2019) Add(new DateTime(year, 9, 20), Name("ChildrensDay"), "TH");
        Add(new DateTime(year, 10, 31), Name("Reformation"), "BB", "MV", "SN", "ST", "TH");
        if (year >= 2018) Add(new DateTime(year, 10, 31), Name("Reformation"), "HB", "HH", "NI", "SH");
        Add(new DateTime(year, 11, 1), Name("AllSaints"), "BW", "BY", "NW", "RP", "SL");
        Add(BussUndBettag(year), Name("Repentance"), "SN");
        return list.OrderBy(h => h.Date).ToList();
    }

    /// <summary>The Wednesday before 23 November.</summary>
    private static DateTime BussUndBettag(int year)
    {
        var d = new DateTime(year, 11, 22);
        while (d.DayOfWeek != DayOfWeek.Wednesday) d = d.AddDays(-1);
        return d;
    }

    /// <summary>The name of the holiday on <paramref name="date"/> or null.</summary>
    public static string? NameOf(DateTime date, string region = DefaultRegion) =>
        ForYear(date.Year, region).FirstOrDefault(h => h.Date == date.Date)?.Name;

    /// <summary>The holidays in [from, to] (inclusive), ordered by date.</summary>
    public static IReadOnlyList<Holiday> Between(DateTime from, DateTime to, string region = DefaultRegion)
    {
        var result = new List<Holiday>();
        for (var y = from.Year; y <= to.Year; y++)
            result.AddRange(ForYear(y, region).Where(h => h.Date >= from.Date && h.Date <= to.Date));
        return result;
    }
}
