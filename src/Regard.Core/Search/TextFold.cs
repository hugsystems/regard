using System.Globalization;
using System.Text;

namespace Regard.Core.Search;

/// <summary>Case and umlaut folding used by search (structured conditions use <see cref="Fold"/>, the FTS index uses the variants).</summary>
public static class TextFold
{
    /// <summary>
    /// Lower-case, strips diacritics, maps ß to ss and collapses ae/oe/ue to a/o/u,
    /// so "Müller", "Muller" and "Mueller" all become "muller". Applied to both sides of a comparison.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch == 'ß') sb.Append("ss");
            else sb.Append(ch);
        }
        return sb.ToString()
            .Replace("ae", "a", StringComparison.Ordinal)
            .Replace("oe", "o", StringComparison.Ordinal)
            .Replace("ue", "u", StringComparison.Ordinal);
    }

    /// <summary>
    /// The expanded variant used next to <see cref="Fold"/>: lower-case, ä→ae, ö→oe, ü→ue, ß→ss and other diacritics stripped, but
    /// ae/oe/ue are NOT collapsed ("Müller" becomes "mueller"). A typed fragment such as "Muel" or "ell" matches the way people write umlauts.
    /// </summary>
    public static string FoldExpanded(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length + 4);
        foreach (var ch in Expand(text.ToLowerInvariant()).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>ä→ae, ö→oe, ü→ue, ß→ss on lower-cased text.</summary>
    public static string Expand(string lower) => lower
        .Replace("ä", "ae", StringComparison.Ordinal)
        .Replace("ö", "oe", StringComparison.Ordinal)
        .Replace("ü", "ue", StringComparison.Ordinal)
        .Replace("ß", "ss", StringComparison.Ordinal);

    /// <summary>Digits only; a leading +49 / 0049 becomes 0.</summary>
    public static string NormalizePhone(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return "";
        var s = number.Trim();
        var digits = new string(s.Where(char.IsDigit).ToArray());
        if (s.StartsWith("+49", StringComparison.Ordinal)) return "0" + digits[2..].TrimStart('0');
        if (digits.StartsWith("0049", StringComparison.Ordinal)) return "0" + digits[4..].TrimStart('0');
        return digits;
    }

    /// <summary>Splits into words of letters and digits.</summary>
    public static IEnumerable<string> Words(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isWord && start < 0) start = i;
            else if (!isWord && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }
}
