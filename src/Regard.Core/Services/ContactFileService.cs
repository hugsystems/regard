using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;

namespace Regard.Core.Services;

/// <summary>An attachment as shown on the "Dateien" tab of a contact, with the entry it belongs to.</summary>
public sealed record ContactFile(Attachment Attachment, string OwnerSubject, DateTimeOffset OwnerDate)
{
    public bool IsFromHistory => Attachment.OwnerType == OwnerTypes.History;
}

/// <summary>Short display data of a contact (calendar items, linked-contact chips).</summary>
public sealed record ContactLabel(long Id, string DisplayName, string? Company)
{
    /// <summary>"Last, First" plus the company when the name does not already show it.</summary>
    public string Text =>
        string.IsNullOrWhiteSpace(Company) || DisplayName == Company ? DisplayName : DisplayName + " (" + Company + ")";
}

/// <summary>Read-only helpers for the activity, history and file views that span several tables.</summary>
public sealed class ContactFileService
{
    private readonly RegardDatabase _db;

    public ContactFileService(RegardDatabase db) => _db = db;

    /// <summary>
    /// All attachments of a contact: those of its history entries and those of activities linked to it, newest first.
    /// A file that was shared between a completed activity and its history entry is listed once (the history entry wins).
    /// </summary>
    public async Task<List<ContactFile>> ListForContactAsync(long contactId, CancellationToken ct = default)
    {
        var all = new List<ContactFile>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using (var cmd = conn.Cmd("""
            SELECT a.id,a.owner_type,a.owner_id,a.file_name,a.stored_name,a.size,a.sha256,a.created_at, h.subject, h.occurred_at
            FROM attachment a JOIN history h ON a.owner_type='history' AND a.owner_id=h.id
            WHERE h.contact_id=@c
            UNION ALL
            SELECT a.id,a.owner_type,a.owner_id,a.file_name,a.stored_name,a.size,a.sha256,a.created_at, x.subject, x.start
            FROM attachment a JOIN activity x ON a.owner_type='activity' AND a.owner_id=x.id
            WHERE x.id IN (SELECT activity_id FROM activity_contact WHERE contact_id=@c)
            """, ("c", contactId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                all.Add(new ContactFile(new Attachment
                {
                    Id = r.GetInt64(0), OwnerType = r.GetString(1), OwnerId = r.GetInt64(2), FileName = r.GetString(3),
                    StoredName = r.GetString(4), Size = r.GetInt64(5), Sha256 = r.GetString(6), CreatedAt = r.Date(7),
                }, r.GetString(8), r.Date(9)));

        return all
            .GroupBy(f => f.Attachment.StoredName)
            .Select(g => g.OrderByDescending(f => f.IsFromHistory).ThenBy(f => f.Attachment.Id).First())
            .OrderByDescending(f => f.OwnerDate).ThenByDescending(f => f.Attachment.Id)
            .ToList();
    }

    /// <summary>Display names for a set of contact ids (deleted contacts included). Unknown ids are left out.</summary>
    public async Task<Dictionary<long, ContactLabel>> GetLabelsAsync(IEnumerable<long> contactIds, CancellationToken ct = default)
    {
        var ids = contactIds.Distinct().ToList();
        var result = new Dictionary<long, ContactLabel>();
        if (ids.Count == 0) return result;

        await using var conn = await _db.OpenConnectionAsync(ct);
        // Chunked: SQLite limits the number of parameters of one statement.
        foreach (var chunk in ids.Chunk(500))
        {
            var names = string.Join(",", chunk.Select((_, i) => "@p" + i));
            var args = chunk.Select((id, i) => ("p" + i, (object?)id)).ToArray();
            await using var cmd = conn.Cmd($"""
                SELECT id,first_name,last_name,company,
                  (SELECT address FROM email WHERE contact_id=contact.id ORDER BY id LIMIT 1),
                  (SELECT number FROM phone WHERE contact_id=contact.id ORDER BY id LIMIT 1)
                FROM contact WHERE id IN ({names})
                """, args);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var company = r.Str(3);
                result[r.GetInt64(0)] = new ContactLabel(r.GetInt64(0), ContactSearch.DisplayName(r.Str(1), r.Str(2), company, r.Str(4), r.Str(5)), company);
            }
        }
        return result;
    }
}
