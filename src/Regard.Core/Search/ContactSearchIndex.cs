using System.Text;
using Microsoft.Data.Sqlite;
using Regard.Core.Data;

namespace Regard.Core.Search;

/// <summary>Maintains <c>contact_fts</c>: one row per contact (rowid = contact id), rebuilt when the contact or its notes change.</summary>
public static class ContactSearchIndex
{
    public static async Task RebuildAsync(SqliteConnection conn, long contactId, CancellationToken ct = default)
    {
        var parts = new List<string?>();

        await using (var cmd = conn.Cmd(
            "SELECT salutation,title,first_name,last_name,company,job_title,department,referred_by FROM contact WHERE id=@id", ("id", contactId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
            {
                await conn.ExecAsync("DELETE FROM contact_fts WHERE rowid=@id", ("id", contactId));
                await conn.ExecAsync("DELETE FROM contact_key WHERE contact_id=@id", ("id", contactId));
                return;
            }
            for (var i = 0; i < r.FieldCount; i++) parts.Add(r.Str(i));
        }

        await Collect(conn, "SELECT street,zip,city,country FROM address WHERE contact_id=@id", contactId, parts, ct);
        await Collect(conn, "SELECT number,normalized FROM phone WHERE contact_id=@id", contactId, parts, ct);
        await Collect(conn, "SELECT address FROM email WHERE contact_id=@id", contactId, parts, ct);
        await Collect(conn, "SELECT name,job_title,phone,email,note FROM contact_person WHERE contact_id=@id", contactId, parts, ct);
        await Collect(conn, "SELECT t.name FROM contact_tag ct JOIN tag t ON t.id=ct.tag_id WHERE ct.contact_id=@id", contactId, parts, ct);
        await Collect(conn, "SELECT text FROM note WHERE contact_id=@id", contactId, parts, ct);

        var body = BuildBody(parts);
        await RebuildKeysAsync(conn, contactId, ct);
        await conn.ExecAsync("DELETE FROM contact_fts WHERE rowid=@id", ("id", contactId));
        await conn.ExecAsync("INSERT INTO contact_fts(rowid, body) VALUES(@id, @body)", ("id", contactId), ("body", body));
    }

    /// <summary>
    /// Writes the duplicate keys of one contact (<c>contact_key</c>: normalised company, folded "last|first"). Called by
    /// <see cref="RebuildAsync"/>; also used to backfill the table for existing data.
    /// </summary>
    public static async Task RebuildKeysAsync(SqliteConnection conn, long contactId, CancellationToken ct = default)
    {
        string? first = null, last = null, company = null;
        await using (var cmd = conn.Cmd("SELECT first_name,last_name,company FROM contact WHERE id=@id", ("id", contactId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
            {
                await conn.ExecAsync("DELETE FROM contact_key WHERE contact_id=@id", ("id", contactId));
                return;
            }
            first = r.Str(0); last = r.Str(1); company = r.Str(2);
        }
        await conn.ExecAsync("""
            INSERT INTO contact_key(contact_id,company_key,name_key) VALUES(@id,@c,@n)
            ON CONFLICT(contact_id) DO UPDATE SET company_key=excluded.company_key, name_key=excluded.name_key
            """, ("id", contactId), ("c", ContactKeys.Company(company)), ("n", ContactKeys.Name(first, last)));
    }

    private static async Task Collect(SqliteConnection conn, string sql, long id, List<string?> parts, CancellationToken ct)
    {
        await using var cmd = conn.Cmd(sql, ("id", id));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            for (var i = 0; i < r.FieldCount; i++) parts.Add(r.Str(i));
    }

    /// <summary>Each word is indexed as typed (lower case), with umlauts expanded (müller → mueller) and with ae/oe/ue collapsed (mueller → muller).</summary>
    internal static string BuildBody(IEnumerable<string?> parts)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            foreach (var word in TextFold.Words(part))
            {
                var lower = word.ToLowerInvariant();
                sb.Append(lower).Append(' ');
                var expanded = TextFold.Expand(lower);
                if (expanded != lower) sb.Append(expanded).Append(' ');
                var collapsed = lower.Replace("ae", "a", StringComparison.Ordinal).Replace("oe", "o", StringComparison.Ordinal).Replace("ue", "u", StringComparison.Ordinal);
                if (collapsed != lower) sb.Append(collapsed).Append(' ');
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Builds an FTS5 MATCH expression: every word is a prefix term (umlaut variants OR-ed), words are AND-ed.
    /// Returns null when the text has no searchable word. User text never reaches FTS syntax unescaped.
    /// </summary>
    public static string? BuildMatch(string? quickText)
    {
        var terms = new List<string>();
        foreach (var word in TextFold.Words(quickText))
        {
            var lower = word.ToLowerInvariant();
            var expanded = TextFold.Expand(lower);
            terms.Add(expanded == lower ? $"\"{lower}\"*" : $"(\"{lower}\"* OR \"{expanded}\"*)");
        }
        return terms.Count == 0 ? null : string.Join(" AND ", terms);
    }
}
