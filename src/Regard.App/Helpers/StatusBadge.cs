using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Regard.App.Helpers;

/// <summary>
/// Status badges and small x:Bind helpers of the contact views. A badge is filled with the (solid) status color and gets black or white
/// text, whichever has the better contrast: readable in light and dark mode alike (no tinted text on a tinted background).
/// </summary>
public static class StatusBadge
{
    public static Brush Fill(string? hex) => new SolidColorBrush(Ui.ParseColor(hex));

    public static Brush Text(string? hex) => new SolidColorBrush(TextColor(Ui.ParseColor(hex)));

    public static Visibility HasStatus(string? label) => string.IsNullOrWhiteSpace(label) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility HasNoStatus(string? label) => string.IsNullOrWhiteSpace(label) ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility WhenZero(int count) => count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Black or white, whichever has the higher WCAG contrast ratio on <paramref name="background"/>.</summary>
    public static Windows.UI.Color TextColor(Windows.UI.Color background) =>
        ContrastMath.BestTextHex(ContrastMath.ToHex(background.R, background.G, background.B)) == ContrastMath.White
            ? Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)
            : Windows.UI.Color.FromArgb(0xFF, 0x00, 0x00, 0x00);
}
