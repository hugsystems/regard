using System.Globalization;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>
/// Option values such as field, sort and column names have one canonical English spelling. The string tables list the words of
/// each language as aliases (<c>alias=canonical;alias=canonical</c>), so "plz", "firma" or "ort" keep working, whatever the output language is.
/// </summary>
internal static class CliAliases
{
    private static readonly CultureInfo[] Languages = [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de")];

    /// <summary>The words of a table entry (<c>a;b;c</c>) in every language, lower case.</summary>
    public static HashSet<string> Words(string key) =>
        Languages.SelectMany(l => Loc.Get(key, l).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(w => w.ToLowerInvariant()).ToHashSet();

    public static bool TryGet<T>(Dictionary<string, T> canonical, string aliasKey, string name, out T value)
    {
        if (canonical.TryGetValue(name, out value!)) return true;
        foreach (var language in Languages)
            foreach (var pair in Loc.Get(aliasKey, language).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && string.Equals(pair[..eq], name, StringComparison.OrdinalIgnoreCase) && canonical.TryGetValue(pair[(eq + 1)..], out value!))
                    return true;
            }
        value = default!;
        return false;
    }
}
