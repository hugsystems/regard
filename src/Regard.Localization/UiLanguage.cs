using System.Globalization;

namespace Regard.Localization;

/// <summary>
/// Which language the texts use. A setting is "system" (default), "en" or "de"; culture names such as "en-US" or "de-AT" count as
/// "en" and "de". "system" follows the Windows display language: German for every <c>de-*</c> culture, English for everything else.
/// </summary>
public static class UiLanguage
{
    public const string System = "system";
    public const string English = "en";
    public const string German = "de";

    /// <summary>Maps an unknown or empty setting to "system".</summary>
    public static string Normalize(string? setting)
    {
        var s = (setting ?? "").Trim().ToLowerInvariant();
        if (s == English || s.StartsWith(English + "-", StringComparison.Ordinal)) return English;
        if (s == German || s.StartsWith(German + "-", StringComparison.Ordinal)) return German;
        return System;
    }

    /// <summary>True for "en", "de" and their culture names; false for "system", empty and everything unknown.</summary>
    public static bool IsExplicit(string? setting) => Normalize(setting) != System;

    /// <summary>
    /// The first explicit language of <paramref name="candidates"/> in priority order (command line, environment variable, setting),
    /// or "system" when none of them names a language. Unknown values are skipped, so a typo in an environment variable never breaks a run.
    /// </summary>
    public static string Choose(params string?[] candidates)
    {
        foreach (var c in candidates)
            if (IsExplicit(c)) return Normalize(c);
        return System;
    }

    /// <summary>
    /// The culture of texts and of number and date formats. An explicit "en" or "de" wins over the system language. With "system" a
    /// German system culture (de-AT, de-CH, ...) is kept, an English one too, and every other language falls back to English (en-US).
    /// </summary>
    public static CultureInfo Resolve(string? setting, CultureInfo? systemUi = null)
    {
        switch (Normalize(setting))
        {
            case English: return CultureInfo.GetCultureInfo("en-US");
            case German: return CultureInfo.GetCultureInfo("de-DE");
        }
        var system = systemUi ?? CultureInfo.CurrentUICulture;
        var language = system.TwoLetterISOLanguageName;
        if (language is "de" or "en")
            return system.IsNeutralCulture ? CultureInfo.GetCultureInfo(language == "de" ? "de-DE" : "en-US") : system;
        return CultureInfo.GetCultureInfo("en-US");
    }

    public static bool IsGerman(CultureInfo culture) => culture.TwoLetterISOLanguageName == "de";

}
