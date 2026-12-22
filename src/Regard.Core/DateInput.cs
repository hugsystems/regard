using System.Globalization;
using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// The one parser for dates typed by a person (CLI options, later also text boxes): <c>dd.MM.yy</c>, <c>dd.MM.yyyy</c>, <c>yyyy-MM-dd</c>,
/// each with an optional time <c>HH:mm</c> (after a space or a <c>T</c>), plus the words for today, tomorrow, the day after tomorrow and now
/// (English and German are both accepted whatever the language setting is; see the <c>DateInput.Words.*</c> texts). A word may be followed by a
/// time: <c>tomorrow 14:30</c>.
/// All values are local time of the given clock.
/// </summary>
public static class DateInput
{
    /// <summary>The accepted spellings for help texts, in the current language.</summary>
    public static string Formats => Loc.Get("DateInput.Formats");

    private static readonly CultureInfo[] Languages = [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de")];

    /// <summary>The words of a kind ("Now", "Today", "Tomorrow", "DayAfter") in every language, lower case.</summary>
    private static HashSet<string> Words(string kind) =>
        Languages.SelectMany(l => Loc.Get("DateInput.Words." + kind, l).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(w => w.ToLowerInvariant()).ToHashSet();

    /// <param name="hasTime">False when only a day was given (the value is 00:00 of that day).</param>
    public static bool TryParse(string? text, TimeProvider time, out DateTimeOffset value, out bool hasTime)
    {
        ArgumentNullException.ThrowIfNull(time);
        value = default;
        hasTime = true;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var now = time.GetLocalNow();
        var t = text.Trim();

        // optional time at the end: "HH:mm" or "H:mm", separated by space or T
        TimeSpan? clock = null;
        var cut = t.LastIndexOfAny([' ', 'T', 't']);
        if (cut > 0 && TimeSpan.TryParseExact(t[(cut + 1)..], ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var tod) && tod < TimeSpan.FromDays(1))
        {
            clock = tod;
            t = t[..cut].Trim();
        }
        else if (cut > 0 && t[(cut + 1)..] is { Length: > 0 } secs && TimeSpan.TryParseExact(secs, "hh\\:mm\\:ss", CultureInfo.InvariantCulture, out var withSeconds))
        {
            clock = withSeconds;
            t = t[..cut].Trim();
        }

        DateTime day;
        var word = t.ToLowerInvariant();
        if (clock == null && Words("Now").Contains(word))
        {
            value = now;
            return true;
        }
        if (Words("Today").Contains(word)) day = now.Date;
        else if (Words("Tomorrow").Contains(word)) day = now.Date.AddDays(1);
        else if (Words("DayAfter").Contains(word)) day = now.Date.AddDays(2);
        else if (!TryParseDay(t, out day)) return false;

        hasTime = clock != null;
        var local = day.Date + (clock ?? TimeSpan.Zero);
        value = new DateTimeOffset(local, time.LocalTimeZone.GetUtcOffset(local));
        return true;
    }

    private static bool TryParseDay(string t, out DateTime day)
    {
        // dd.MM.yy: two-digit years are 20yy (a CRM has no customers born before 2000 in a date field)
        string[] formats = ["d.M.yyyy", "dd.MM.yyyy", "yyyy-MM-dd", "yyyy-M-d"];
        if (DateTime.TryParseExact(t, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return true;
        var parts = t.Split('.');
        if (parts.Length == 3 && parts[2].Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var d)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var yy))
        {
            try { day = new DateTime(2000 + yy, m, d); return true; }
            catch (ArgumentOutOfRangeException) { }
        }
        day = default;
        return false;
    }
}
