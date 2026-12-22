using System.Text.RegularExpressions;

namespace Regard.Core.Search;

/// <summary>
/// The normalised keys that duplicate detection compares: the company without its legal form, and "last|first" folded. They are stored in
/// <c>contact_key</c> (kept up to date together with the search index, see <see cref="ContactSearchIndex.RebuildAsync"/>), so that
/// "does this contact exist already?" is an indexed lookup and never a scan over all contacts.
/// The legal-form words are the German and international abbreviations that appear in company names; they are tokens, not prose, and this
/// file is therefore exempt from the "no German literal" test.
/// </summary>
public static class ContactKeys
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.Ordinal)
    {
        "gmbh", "mbh", "ag", "kg", "ohg", "gbr", "ug", "co", "kgaa", "se", "inc", "ltd", "llc", "haftungsbeschrankt", "und", "ek", "ev",
    };

    /// <summary>Folded company name without legal forms ("Müller Maschinenbau GmbH &amp; Co. KG" and "Mueller Maschinenbau" are equal).</summary>
    public static string Company(string? company)
    {
        if (string.IsNullOrWhiteSpace(company)) return "";
        var folded = TextFold.Fold(company);
        folded = Regex.Replace(folded, @"\b(e\.\s?k\.?|e\.\s?v\.?)", m => m.Value.Contains('k') ? " ek " : " ev ", RegexOptions.CultureInvariant);
        var words = TextFold.Words(folded).Where(w => !LegalForms.Contains(w)).ToList();
        return words.Count == 0 ? string.Join(' ', TextFold.Words(folded)) : string.Join(' ', words);
    }

    /// <summary>"last|first" folded; empty unless both parts exist (the name rule needs both).</summary>
    public static string Name(string? first, string? last)
    {
        var l = TextFold.Fold(last).Trim();
        var f = TextFold.Fold(first).Trim();
        return l.Length == 0 || f.Length == 0 ? "" : l + "|" + f;
    }
}
