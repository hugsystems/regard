using Regard.Core;
using Regard.Core.Models;

namespace Regard.App.Helpers;

/// <summary>One address a message can be written to: the address and a short hint (kind of the address, or the name of the contact person).</summary>
public sealed record MailTarget(string Address, string? Hint)
{
    /// <summary>"info@example.org · Business": text of a menu entry.</summary>
    public string MenuText => string.IsNullOrWhiteSpace(Hint) ? Address : Address + " · " + Hint;
}

/// <summary>Result of "write an email": <see cref="Message"/> is the text to show when it did not work (null when the mail program was started).</summary>
public sealed record MailResult(bool Started, string? Message);

/// <summary>
/// UI-free part of "E-Mail schreiben": which addresses a contact offers and how a <c>mailto:</c> link is opened. Core builds the link
/// (<see cref="MailtoBuilder"/>, RFC 6068, rejects line breaks); the launcher (<c>Windows.System.Launcher</c> in the app, a fake in the tests) opens it.
/// The CLI twin is <c>contact mail</c>.
/// </summary>
public static class MailActions
{
    /// <summary>The contact's own addresses first, then those of the other contact persons (duplicates removed, empty ones left out).</summary>
    public static IReadOnlyList<MailTarget> Targets(Contact contact)
    {
        var list = new List<MailTarget>();
        void Add(string? address, string? hint)
        {
            if (string.IsNullOrWhiteSpace(address)) return;
            var a = address.Trim();
            if (list.Any(t => string.Equals(t.Address, a, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(new MailTarget(a, string.IsNullOrWhiteSpace(hint) ? null : hint.Trim()));
        }
        foreach (var e in contact.Emails) Add(e.Address, e.DisplayKind);
        foreach (var p in contact.ContactPersons) Add(p.Email, p.Name);
        return list;
    }

    public static bool HasTargets(Contact? contact) => contact is not null && Targets(contact).Count > 0;

    /// <summary>
    /// Opens the default mail program with a new message to <paramref name="address"/>. A bad address (line break, comma, ...) is refused by Core with its
    /// own message; when Windows has no program for <c>mailto:</c> (or starting it fails) the result says so in plain words.
    /// </summary>
    public static async Task<MailResult> OpenAsync(string address, Func<Uri, Task<bool>> launch)
    {
        string uri;
        try { uri = MailtoBuilder.Build(address); }
        catch (RegardValidationException ex) { return new MailResult(false, UserMessages.Describe(ex)); }
        try
        {
            return await launch(new Uri(uri)) ? new MailResult(true, null) : new MailResult(false, L10n.Get("Mail.NoMailApp"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or UriFormatException)
        {
            return new MailResult(false, L10n.Get("Mail.NoMailApp"));
        }
    }
}
