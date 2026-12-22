using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Regard.App.Helpers;

/// <summary>
/// Hosts the user controls that package P-B owns (<c>HistoryTab</c>, <c>ContactActivitiesTab</c>, <c>ContactFilesTab</c> in
/// <c>Regard.App.Views.Parts</c>, each with a <c>ContactId</c> dependency property). They are looked up by name, so the contact page
/// builds before and after P-B added them; until a control exists a placeholder text is shown.
/// </summary>
public static class PartHost
{
    private const string Namespace = "Regard.App.Views.Parts.";

    /// <summary>Creates the part (once) and shows it in <paramref name="host"/>; a placeholder text when it does not exist yet.</summary>
    public static void Show(ContentControl host, string typeName, string placeholderKey)
    {
        if (host.Content is not null) return;
        host.Content = TryCreate(typeName) ?? new TextBlock
        {
            Text = L10n.Get(placeholderKey),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };
    }

    /// <summary>Hands the contact to the hosted part (sets its <c>ContactId</c> property when it has one).</summary>
    public static void SetContact(ContentControl host, long? contactId)
    {
        if (host.Content is not FrameworkElement part) return;
        var property = part.GetType().GetProperty("ContactId");
        if (property is null) return;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        object? value = contactId is null ? (type == typeof(long) && Nullable.GetUnderlyingType(property.PropertyType) is null ? 0L : null) : Convert.ChangeType(contactId.Value, type);
        property.SetValue(part, value);
    }

    private static FrameworkElement? TryCreate(string typeName)
    {
        try
        {
            var type = typeof(PartHost).Assembly.GetType(Namespace + typeName);
            return type is null ? null : Activator.CreateInstance(type) as FrameworkElement;
        }
        catch (Exception ex)
        {
            App.LogCrash("Part " + typeName + ": " + ex);
            return null;
        }
    }
}
