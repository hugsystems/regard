using Regard.Core.Models;

namespace Regard.App.Helpers;

/// <summary>UI-free text formatting for the contact views (list, overview, editor). Empty values always show as "–".</summary>
public static class ContactFormat
{
    public const string Empty = "–";

    public static string Dash(string? value) => string.IsNullOrWhiteSpace(value) ? Empty : value.Trim();

    public static string Date(DateTimeOffset? value) => value is { } d ? d.ToString("d", L10n.Culture) : Empty;

    public static string DateTime(DateTimeOffset value) => value.ToString("d", L10n.Culture) + " " + value.ToString("t", L10n.Culture);

    /// <summary>Tooltip of a status badge: the label, with the short code (the code is never shown in the list itself).</summary>
    public static string StatusTip(string? label, string? code) =>
        string.IsNullOrWhiteSpace(code) ? Dash(label) : Dash(label) + " (" + code.Trim() + ")";

    /// <summary>Company, or the person's name for a private contact: what identifies the contact in titles.</summary>
    public static string Title(ContactListRow row) => string.IsNullOrWhiteSpace(row.Company) ? Dash(row.DisplayName) : row.Company!;

    /// <summary>The Name column of the list: the person; a contact with neither person nor company shows its fallback name (email address, phone number) instead of a dash.</summary>
    public static string NameCell(string? personName, string? company, string? displayName) =>
        string.IsNullOrWhiteSpace(personName) && string.IsNullOrWhiteSpace(company) ? Dash(displayName) : Dash(personName);

    public static string Title(Contact c) =>
        !string.IsNullOrWhiteSpace(c.Company) ? c.Company! : Dash(PersonName(c));

    /// <summary>"Salutation title first name last name" (empty parts are left out). A built-in salutation shows in the language of the UI ("Frau" / "Ms").</summary>
    public static string PersonName(Contact c) =>
        string.Join(' ', new[] { Regard.Core.Labels.Salutation(c.Salutation), c.Title, c.FirstName, c.LastName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    /// <summary>
    /// What a screen reader says for a list row: company, name, city and the status written out ("Status Anwender"), never only the code.
    /// Empty parts are left out.
    /// </summary>
    public static string AutomationName(ContactListRow row)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(row.Company)) parts.Add(L10n.Format("Contacts.Row.Company", row.Company.Trim()));
        if (!string.IsNullOrWhiteSpace(row.DisplayName)) parts.Add(L10n.Format("Contacts.Row.Person", row.DisplayName.Trim()));
        if (!string.IsNullOrWhiteSpace(row.City)) parts.Add(L10n.Format("Contacts.Row.City", row.City.Trim()));
        parts.Add(string.IsNullOrWhiteSpace(row.StatusLabel) ? L10n.Get("Contacts.Row.NoStatus") : L10n.Format("Contacts.Row.Status", row.StatusLabel.Trim()));
        return string.Join(", ", parts);
    }

    /// <summary>Name of a sortable column header for assistive technology, with the current sort state.</summary>
    public static string HeaderName(string label, bool sorted, bool descending) =>
        sorted ? label + ", " + L10n.Get(descending ? "Contacts.SortDesc" : "Contacts.SortAsc") : label;

    public static string Line(Address a)
    {
        var zipCity = string.Join(' ', new[] { a.Zip, a.City }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        return zipCity;
    }
}
