using System.Globalization;
using System.Xml.Linq;
using Regard.Localization;

namespace Regard.App.Helpers;

/// <summary>
/// Typed access to the UI texts (<c>Strings\en-US\Resources.resw</c> and <c>Strings\de-DE\Resources.resw</c>). XAML uses them through <c>x:Uid</c>
/// (MRT Core, language set by <c>App.ApplyLanguage</c>); code reads the same embedded files through this class, which keeps view models and
/// their tests free of WinUI types. An unknown key shows as "[key]"; a key missing in German falls back to English.
/// The language is fixed when the process starts (<see cref="Apply"/>): changing it in the settings needs a restart.
/// </summary>
public static class L10n
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.Ordinal);

    /// <summary>The culture of texts, dates, times and numbers: de-DE or en-US (<see cref="Apply"/>, else the Windows display language). Shared with Core and the CLI texts (<see cref="Loc"/>).</summary>
    public static CultureInfo Culture => Loc.Culture;

    public static bool IsGerman => Loc.IsGerman;

    public const string FollowSystem = UiLanguage.System;

    /// <summary>Normalises a setting to "system", "en" or "de".</summary>
    public static string Normalize(string? setting) => UiLanguage.Normalize(setting);

    /// <summary>Sets the language for the rest of the process (call once, first thing at start). Returns the culture in use.</summary>
    public static CultureInfo Apply(string? setting)
    {
        Loc.Apply(setting);
        return Loc.Culture;
    }

    public static string Get(string key) => Get(key, IsGerman ? UiLanguage.German : UiLanguage.English);

    /// <summary>The text of <paramref name="key"/> in a given language ("en" or "de"); German falls back to English, then to "[key]".</summary>
    public static string Get(string key, string language)
    {
        if (Table(language).TryGetValue(key, out var text)) return text;
        if (language != UiLanguage.English && Table(UiLanguage.English).TryGetValue(key, out var fallback)) return fallback;
        return "[" + key + "]";
    }

    public static string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    /// <summary>All keys of the language in use.</summary>
    public static IReadOnlyDictionary<string, string> All => Table(IsGerman ? UiLanguage.German : UiLanguage.English);

    /// <summary>The table of one language ("en" or "de"), for the localisation tests.</summary>
    public static IReadOnlyDictionary<string, string> Table(string language)
    {
        var code = language == UiLanguage.German ? "de-DE" : "en-US";
        lock (Gate)
        {
            if (!Tables.TryGetValue(code, out var table)) Tables[code] = table = Load(code);
            return table;
        }
    }

    private static Dictionary<string, string> Load(string code)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(L10n).Assembly.GetManifestResourceStream($"Strings.{code}.Resources.resw");
        if (stream is null) return table;
        foreach (var data in XDocument.Load(stream).Root!.Elements("data"))
            table[(string)data.Attribute("name")!] = (string?)data.Element("value") ?? "";
        return table;
    }

    // ------------------------------------------------------------------ formats that follow the language

    /// <summary>Short date of the language: 21.12.2026 (de) or 12/21/2026 (en).</summary>
    public static string Date(DateTime d) => d.ToString("d", Culture);

    /// <summary>Short time of the language: 14:30 (de) or 2:30 PM (en).</summary>
    public static string Time(DateTime d) => d.ToString("t", Culture);

    public static string DateTime(DateTime d) => Date(d) + ", " + Time(d);

    /// <summary>"Mon 12/21/2026" (en) / "Mo. 21.12.2026" (de): weekday and short date.</summary>
    public static string WeekdayDate(DateTime d) => d.ToString("ddd", Culture) + " " + d.ToString("d", Culture);

    /// <summary>"21. Dec" / "Dec 21", with the year when asked.</summary>
    public static string DayMonthShort(DateTime d, bool withYear = false) =>
        d.ToString(IsGerman ? (withYear ? "d. MMM yyyy" : "d. MMM") : (withYear ? "MMM d, yyyy" : "MMM d"), Culture);

    /// <summary>"Montag, 21.12." / "Monday, 12/21": weekday and day with month, no year.</summary>
    public static string WeekdayDayMonth(DateTime d) => d.ToString(IsGerman ? "dddd, dd.MM." : "dddd, M/d", Culture);

    /// <summary>"Mo 21." / "Mon 21": short weekday and day of the month.</summary>
    public static string ShortWeekdayDay(DateTime d) => d.ToString(IsGerman ? "ddd d." : "ddd d", Culture);

    /// <summary>Format string of the WinUI date pickers (<c>CalendarDatePicker.DateFormat</c>): 21.12.2026 (de) or 12/21/2026 (en).</summary>
    public static string PickerDateFormat => IsGerman ? "{day.integer(2)}.{month.integer(2)}.{year.full}" : "{month.integer}/{day.integer}/{year.full}";

    /// <summary>"24HourClock" for German, "12HourClock" for English (<c>TimePicker.ClockIdentifier</c>).</summary>
    public static string PickerClock => Culture.DateTimeFormat.ShortTimePattern.Contains("tt", StringComparison.Ordinal) ? "12HourClock" : "24HourClock";
}
