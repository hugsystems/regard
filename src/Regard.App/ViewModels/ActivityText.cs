using Regard.App.Helpers;
using Regard.Core;

namespace Regard.App.ViewModels;

/// <summary>UI-free text and icon helpers for appointments, history entries and files (Segoe Fluent Icons code points).</summary>
public static class ActivityText
{
    public const string AttachGlyph = "";
    public const string FolderGlyph = "";
    public const string OpenGlyph = "";
    public const string DeleteGlyph = "";
    public const string EditGlyph = "";
    public const string AddGlyph = "";
    public const string MoreGlyph = "";

    public static string ActivityGlyph(string type) => type switch
    {
        ActivityTypes.Call => "",       // Phone
        ActivityTypes.Meeting => "",    // People
        _ => "",                        // Checkbox
    };

    public static string HistoryGlyph(string type) => type switch
    {
        HistoryTypes.Call => "",
        HistoryTypes.Meeting => "",
        HistoryTypes.Letter => "",      // Document
        HistoryTypes.Email => "",       // Mail
        HistoryTypes.Note => "",        // Edit
        HistoryTypes.Task => "",        // Check mark
        _ => "",                        // Page
    };

    /// <summary>Accent color (#RRGGBB) of the left edge of calendar items per activity type.</summary>
    public static string ActivityColor(string type) => type switch
    {
        ActivityTypes.Call => "#2E7D32",
        ActivityTypes.Meeting => "#1565C0",
        _ => "#C25400",
    };

    public static string Size(long bytes)
    {
        var c = L10n.Culture;
        if (bytes < 1024) return bytes.ToString(c) + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", c) + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.#", c) + " MB";
    }

    public static string Date(DateTime d) => L10n.Date(d);
    public static string DateTime(DateTime d) => L10n.DateTime(d);
    public static string Time(DateTime d) => L10n.Time(d);
}
