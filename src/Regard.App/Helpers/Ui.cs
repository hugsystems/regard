using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Regard.App.Helpers;

/// <summary>Small helpers for x:Bind functions and code-behind (WinUI types, so not linked into the tests).</summary>
public static class Ui
{
    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;

    public static Windows.UI.Color ParseColor(string? hex, byte alpha = 0xFF)
    {
        // x:Bind passes null while nothing is selected.
        var h = (hex ?? "").TrimStart('#');
        if (h.Length != 6) return Colors.Gray;
        return Windows.UI.Color.FromArgb(alpha,
            Convert.ToByte(h[..2], 16), Convert.ToByte(h.Substring(2, 2), 16), Convert.ToByte(h.Substring(4, 2), 16));
    }

    /// <summary>Text color of a status badge.</summary>
    public static Brush BadgeForeground(string? hex) => new SolidColorBrush(ParseColor(hex));

    /// <summary>Background of a status badge: the status color, light.</summary>
    public static Brush BadgeBackground(string? hex) => new SolidColorBrush(ParseColor(hex, 0x2E));

    public static string TypeGlyph(string type) => type switch
    {
        "Anruf" => "",          // Phone
        "Besprechung" => "",    // People
        _ => "",                // Checkbox (task)
    };
}
