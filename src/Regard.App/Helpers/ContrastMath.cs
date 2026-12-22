namespace Regard.App.Helpers;

/// <summary>
/// WCAG contrast math on <c>#RRGGBB</c> strings (UI-free, so the tests can use it). A status badge is filled with the status color and gets
/// black or white text, whichever contrasts more; <see cref="IsReadable"/> tells whether even that best choice reaches 4.5:1.
/// </summary>
public static class ContrastMath
{
    /// <summary>WCAG AA for normal text.</summary>
    public const double MinRatio = 4.5;

    public const string Black = "#000000";
    public const string White = "#FFFFFF";

    /// <summary>Parses <c>#RRGGBB</c> (the # is optional); anything else gives mid gray, like the badge colors do.</summary>
    public static (byte R, byte G, byte B) Parse(string? hex)
    {
        var h = (hex ?? "").Trim().TrimStart('#');
        if (h.Length != 6) return (0x80, 0x80, 0x80);
        try
        {
            return (Convert.ToByte(h[..2], 16), Convert.ToByte(h.Substring(2, 2), 16), Convert.ToByte(h.Substring(4, 2), 16));
        }
        catch (FormatException)
        {
            return (0x80, 0x80, 0x80);
        }
    }

    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>Relative luminance (0 black .. 1 white).</summary>
    public static double Luminance(string? hex)
    {
        var (r, g, b) = Parse(hex);
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    /// <summary>Contrast ratio of two colors, 1 (equal) .. 21 (black on white).</summary>
    public static double Ratio(string? a, string? b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>Black or white, whichever has the higher contrast on <paramref name="background"/>.</summary>
    public static string BestTextHex(string? background) =>
        Ratio(background, White) >= Ratio(background, Black) ? White : Black;

    /// <summary>Contrast of the better of black and white on <paramref name="background"/>.</summary>
    public static double BestRatio(string? background) => Math.Max(Ratio(background, White), Ratio(background, Black));

    /// <summary>
    /// True when text on <paramref name="background"/> reaches 4.5:1: with <paramref name="text"/> null, for the better of black and white
    /// (which is always the case: the worst background, mid gray, still gives 4.58:1), else for that fixed text color.
    /// </summary>
    public static bool IsReadable(string? background, string? text = null) =>
        (text is null ? BestRatio(background) : Ratio(background, text)) >= MinRatio;
}
