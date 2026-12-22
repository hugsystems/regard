using System.Text;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Core.Search;

/// <summary>Runs a <see cref="ContactQuery"/> and returns flat list rows.</summary>
public sealed class ContactSearch
{
    private readonly RegardDatabase _db;

    public ContactSearch(RegardDatabase db) => _db = db;

    public async Task<List<ContactListRow>> SearchAsync(ContactQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var args = new List<(string, object?)>();
        var where = new List<string> { query.DeletedOnly ? "c.deleted_at IS NOT NULL" : "c.deleted_at IS NULL" };

        var match = ContactSearchIndex.BuildMatch(query.QuickText);
        if (match != null)
        {
            where.Add("c.id IN (SELECT rowid FROM contact_fts WHERE contact_fts MATCH @fts)");
            args.Add(("fts", match));
        }

        if (query.StatusCodes.Count > 0)
        {
            var names = new List<string>();
            for (var i = 0; i < query.StatusCodes.Count; i++)
            {
                names.Add("@sc" + i);
                args.Add(("sc" + i, query.StatusCodes[i]));
            }
            where.Add($"c.status_code IN ({string.Join(",", names)})");
        }

        for (var i = 0; i < query.Conditions.Count; i++)
        {
            var sql = ConditionSql(query.Conditions[i], i, args);
            if (sql != null) where.Add(sql);
        }

        var hist = string.Join(",", HistoryTypes.Reached.Select(t => "'" + t + "'"));
        var sb = new StringBuilder($"""
            SELECT c.id, c.company, c.first_name, c.last_name,
              (SELECT zip FROM address WHERE contact_id=c.id ORDER BY id LIMIT 1) AS zip,
              (SELECT city FROM address WHERE contact_id=c.id ORDER BY id LIMIT 1) AS city,
              c.status_code, s.label, s.color, s.builtin_key,
              (SELECT number FROM phone WHERE contact_id=c.id ORDER BY id LIMIT 1) AS phone,
              (SELECT address FROM email WHERE contact_id=c.id ORDER BY id LIMIT 1) AS email,
              (SELECT MAX(occurred_at) FROM history h WHERE h.contact_id=c.id AND h.type IN ({hist})) AS last_reached,
              (SELECT kind FROM phone WHERE contact_id=c.id ORDER BY id LIMIT 1) AS phone_kind,
              (SELECT kind FROM email WHERE contact_id=c.id ORDER BY id LIMIT 1) AS email_kind
            FROM contact c LEFT JOIN status s ON s.code = c.status_code
            WHERE {string.Join(" AND ", where)}
            ORDER BY {OrderBy(query)}
            """);

        var rows = new List<ContactListRow>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        var labelNames = await Services.LabelService.DisplayMapAsync(conn, ct);
        await using var cmd = conn.Cmd(sb.ToString(), args.ToArray());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var company = r.Str(1);
            var first = r.Str(2);
            var last = r.Str(3);
            var phoneKind = r.Str(13);
            var emailKind = r.Str(14);
            rows.Add(new ContactListRow
            {
                Id = r.GetInt64(0),
                Company = company,
                DisplayName = DisplayName(first, last, company, r.Str(11), r.Str(10)),
                MainPhoneKind = phoneKind,
                MainEmailKind = emailKind,
                MainPhoneLabel = phoneKind == null ? null : labelNames.GetValueOrDefault((LabelCategories.Phone, phoneKind), phoneKind),
                MainEmailLabel = emailKind == null ? null : labelNames.GetValueOrDefault((LabelCategories.Email, emailKind), emailKind),
                PersonName = PersonName(first, last),
                Zip = r.Str(4),
                City = r.Str(5),
                StatusCode = r.Str(6),
                StatusLabel = r.Str(7) is { } label ? StatusLabels.Display(r.Str(9), label) : null,
                StatusStoredLabel = r.Str(7),
                StatusBuiltinKey = r.Str(9),
                StatusColor = r.Str(8),
                MainPhone = r.Str(10),
                MainEmail = r.Str(11),
                LastReached = r.DateN(12),
            });
        }
        return rows;
    }

    /// <summary>
    /// "Last, First"; the company or the first name when there is no last name; without any name the email address, then the phone number,
    /// then "(no name)". <paramref name="email"/> and <paramref name="phone"/> are only used for that fallback. A contact is valid with a
    /// single field filled, so every list, search result and dialog must be able to name one that has no name.
    /// </summary>
    public static string DisplayName(string? first, string? last, string? company, string? email = null, string? phone = null)
    {
        if (!string.IsNullOrWhiteSpace(last))
            return string.IsNullOrWhiteSpace(first) ? last : $"{last}, {first}";
        if (!string.IsNullOrWhiteSpace(company)) return company;
        if (!string.IsNullOrWhiteSpace(first)) return first;
        if (!string.IsNullOrWhiteSpace(email)) return email.Trim();
        if (!string.IsNullOrWhiteSpace(phone)) return phone.Trim();
        return Loc.Get("Contact.NoName");
    }

    /// <summary>The display name of a loaded contact (see the other overload for the fallback).</summary>
    public static string DisplayName(Contact c) =>
        DisplayName(c.FirstName, c.LastName, c.Company,
            c.Emails.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Address))?.Address,
            c.Phones.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Number))?.Number);

    /// <summary>"Last, First" (or whichever exists); empty for a company without a person. Never the company name.</summary>
    public static string PersonName(string? first, string? last)
    {
        if (!string.IsNullOrWhiteSpace(last))
            return string.IsNullOrWhiteSpace(first) ? last : $"{last}, {first}";
        return first ?? "";
    }

    private static string OrderBy(ContactQuery q)
    {
        var dir = q.Descending ? "DESC" : "ASC";
        // sorted by what the list shows: last name, company, first name, then (for a contact without any name) email address and phone number
        var name = "fold(COALESCE(NULLIF(c.last_name,''), NULLIF(c.company,''), NULLIF(c.first_name,''), NULLIF(email,''), NULLIF(phone,''), '')) {0}, fold(COALESCE(c.first_name,'')) {0}";
        var tail = $"{string.Format(name, dir)}, c.id";
        return q.SortBy switch
        {
            ContactSortColumn.Company => $"fold(COALESCE(c.company,'')) {dir}, {tail}",
            ContactSortColumn.Name => tail,
            ContactSortColumn.Zip => $"COALESCE(zip,'') {dir}, {tail}",
            ContactSortColumn.City => $"fold(COALESCE(city,'')) {dir}, {tail}",
            ContactSortColumn.Status => $"fold(COALESCE(s.label,'')) {dir}, {tail}",
            ContactSortColumn.Phone => $"COALESCE(phone,'') {dir}, {tail}",
            ContactSortColumn.LastReached => $"last_reached {dir}, {tail}",
            _ => tail,
        };
    }

    private static string? ConditionSql(ContactCondition cond, int n, List<(string, object?)> args)
    {
        var isEmpty = cond.Operator == ConditionOperator.IsEmpty;
        var value = TextFold.Fold(cond.Value.Trim());
        if (!isEmpty && value.Length == 0) return null; // an empty value filters nothing

        // Two variants are compared, like the FTS index does: folded ("Müller" -> "muller") and expanded ("Müller" -> "mueller"),
        // so "Muel", "Müll" and "ell" all find "Müller".
        var p = "@cv" + n;
        var px = "@cx" + n;
        if (!isEmpty)
        {
            args.Add(("cv" + n, value));
            args.Add(("cx" + n, TextFold.FoldExpanded(cond.Value.Trim())));
        }

        string Test(string expr) => cond.Operator switch
        {
            ConditionOperator.BeginsWith => $"(instr(fold({expr}), {p}) = 1 OR instr(foldx({expr}), {px}) = 1)",
            ConditionOperator.Contains => $"(instr(fold({expr}), {p}) > 0 OR instr(foldx({expr}), {px}) > 0)",
            _ => $"(fold({expr}) = {p} OR foldx({expr}) = {px})",
        };

        switch (cond.Field)
        {
            case ContactField.Plz:
                return Exists("address a", "a.contact_id", isEmpty, "COALESCE(a.zip,'') <> ''", Test("a.zip"));
            case ContactField.Ort:
                return Exists("address a", "a.contact_id", isEmpty, "COALESCE(a.city,'') <> ''", Test("a.city"));
            case ContactField.Email:
                return Exists("email e", "e.contact_id", isEmpty, "e.address <> ''", Test("e.address"));
            case ContactField.Schlagwort:
                return Exists("contact_tag ct JOIN tag t ON t.id = ct.tag_id", "ct.contact_id", isEmpty, "1", Test("t.name"));
            case ContactField.Telefon:
                {
                    var digits = TextFold.NormalizePhone(cond.Value);
                    var sql = Test("p.number");
                    if (!isEmpty && digits.Length > 0)
                    {
                        args.Add(("cd" + n, digits));
                        var d = "@cd" + n;
                        var byDigits = cond.Operator switch
                        {
                            ConditionOperator.BeginsWith => $"instr(p.normalized, {d}) = 1",
                            ConditionOperator.Contains => $"instr(p.normalized, {d}) > 0",
                            _ => $"p.normalized = {d}",
                        };
                        sql = $"({sql} OR {byDigits})";
                    }
                    return Exists("phone p", "p.contact_id", isEmpty, "p.number <> ''", sql);
                }
            case ContactField.Firma:
                return isEmpty ? "COALESCE(c.company,'') = ''" : Test("c.company");
            case ContactField.Name:
                if (isEmpty) return "COALESCE(c.last_name,'') = '' AND COALESCE(c.first_name,'') = ''";
                return "(" + string.Join(" OR ", new[]
                {
                    Test("COALESCE(c.last_name,'')"),
                    Test("COALESCE(c.first_name,'')"),
                    Test("COALESCE(c.first_name,'') || ' ' || COALESCE(c.last_name,'')"),
                    Test("COALESCE(c.last_name,'') || ' ' || COALESCE(c.first_name,'')"),
                }) + ")";
            case ContactField.Status:
                if (isEmpty) return "COALESCE(c.status_code,'') = ''";
                return $"({Test("c.status_code")} OR {Test("s.label")})";
            default:
                return null;
        }
    }

    private static string Exists(string from, string link, bool isEmpty, string nonEmpty, string test) =>
        isEmpty
            ? $"NOT EXISTS (SELECT 1 FROM {from} WHERE {link} = c.id AND {nonEmpty})"
            : $"EXISTS (SELECT 1 FROM {from} WHERE {link} = c.id AND {test})";
}
