using System.Text;
using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// Builds <c>mailto:</c> URIs (RFC 6068) for "write an email to this contact": one or more recipients, optional subject, body, cc and bcc.
/// Addresses and header values are percent-encoded; an address with a line break or another character that could add a header or a
/// second recipient is rejected, never "cleaned". The app opens the result with the default mail program, the CLI prints or opens it.
/// </summary>
public static class MailtoBuilder
{
    private const string Unreserved = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    // allowed unencoded in the local part (RFC 6068 "addr-spec" with the "to" characters that need no encoding)
    private const string LocalPartSafe = Unreserved + "!$'()*+;:@&=/";

    /// <summary>True when <paramref name="address"/> is a plain <c>local@domain</c> address that is safe to put into a mailto URI.</summary>
    public static bool IsValidAddress(string? address) => Problem(address) == null;

    /// <summary>The mailto URI for one recipient.</summary>
    /// <exception cref="RegardValidationException">The address is empty or not a plain address.</exception>
    public static string Build(string address, string? subject = null, string? body = null) =>
        Build([address], subject, body);

    /// <summary>The mailto URI for several recipients (to), optionally with cc and bcc.</summary>
    /// <exception cref="RegardValidationException">No recipient, or an address is not a plain address (line breaks, commas, spaces, ...).</exception>
    public static string Build(IEnumerable<string> to, string? subject = null, string? body = null,
        IEnumerable<string>? cc = null, IEnumerable<string>? bcc = null)
    {
        var recipients = Clean(to);
        if (recipients.Count == 0) throw RegardValidationException.Of("Mail.Error.NoAddress");

        var sb = new StringBuilder("mailto:");
        sb.Append(string.Join(",", recipients.Select(EncodeAddress)));
        var query = new List<string>();
        if (cc != null && Clean(cc) is { Count: > 0 } c) query.Add("cc=" + string.Join(",", c.Select(EncodeAddress)));
        if (bcc != null && Clean(bcc) is { Count: > 0 } b) query.Add("bcc=" + string.Join(",", b.Select(EncodeAddress)));
        if (!string.IsNullOrWhiteSpace(subject)) query.Add("subject=" + Encode(OneLine(subject)));
        if (!string.IsNullOrEmpty(body)) query.Add("body=" + Encode(NormalizeBreaks(body)));
        if (query.Count > 0) sb.Append('?').Append(string.Join("&", query));
        return sb.ToString();
    }

    private static List<string> Clean(IEnumerable<string> addresses)
    {
        var list = new List<string>();
        foreach (var raw in addresses)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (Problem(raw) is { } problem) throw RegardValidationException.Of(problem, raw.Replace("\r", "\\r").Replace("\n", "\\n"));
            list.Add(raw.Trim());
        }
        return list;
    }

    /// <summary>The resource key of the problem, or null when the address is fine.</summary>
    private static string? Problem(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return "Mail.Error.NoAddress";
        var a = address.Trim();
        foreach (var ch in a)
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch is ',' or ';' or '<' or '>' or '"' or '\\' or '%' or '#' or '?')
                return "Mail.Error.BadAddress";
        var at = a.IndexOf('@');
        if (at <= 0 || at != a.LastIndexOf('@') || at == a.Length - 1) return "Mail.Error.BadAddress";
        return null;
    }

    private static string EncodeAddress(string address)
    {
        var a = address.Trim();
        var at = a.IndexOf('@');
        return Encode(a[..at], LocalPartSafe) + "@" + Encode(a[(at + 1)..], Unreserved);
    }

    private static string OneLine(string text) =>
        string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string NormalizeBreaks(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

    private static string Encode(string text, string safe = Unreserved)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            if (b < 0x80 && safe.Contains((char)b)) sb.Append((char)b);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}
