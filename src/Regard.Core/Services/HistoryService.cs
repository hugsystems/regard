using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;

namespace Regard.Core.Services;

public sealed class HistoryService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public HistoryService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<long> AddAsync(HistoryEntry entry, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var id = await InsertAsync(conn, entry, Iso.Format(_time.GetLocalNow()));
        entry.Id = id;
        return id;
    }

    internal static Task<long> InsertAsync(SqliteConnection conn, HistoryEntry e, string createdAt) =>
        conn.InsertAsync("""
            INSERT INTO history(contact_id,type,occurred_at,subject,details,activity_id,created_at)
            VALUES(@c,@t,@o,@s,@d,@a,@now)
            """, ("c", e.ContactId), ("t", e.Type), ("o", Iso.Format(e.OccurredAt)), ("s", e.Subject ?? ""),
            ("d", Sql.Blank(e.Details)), ("a", e.ActivityId), ("now", createdAt));

    public async Task<HistoryEntry?> GetAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd(Select + " WHERE id=@id", ("id", id));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task UpdateAsync(HistoryEntry e, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await conn.ExecAsync("UPDATE history SET type=@t,occurred_at=@o,subject=@s,details=@d WHERE id=@id",
            ("t", e.Type), ("o", Iso.Format(e.OccurredAt)), ("s", e.Subject ?? ""), ("d", Sql.Blank(e.Details)), ("id", e.Id));
    }

    /// <summary>Deletes the entry and its attachments (files stay while another entry still references them).</summary>
    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        List<string> stored;
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct))
        {
            stored = await AttachmentService.RemoveRowsAsync(conn, OwnerTypes.History, id, ct);
            await conn.ExecAsync("DELETE FROM history WHERE id=@id", ("id", id));
            await tx.CommitAsync(ct);
        }
        await AttachmentService.DeleteUnreferencedFilesAsync(conn, _db.AttachmentsDir, stored, ct);
    }

    /// <summary>Newest first; optional type filter.</summary>
    public async Task<List<HistoryEntry>> GetForContactAsync(long contactId, string? type = null, CancellationToken ct = default)
    {
        var list = new List<HistoryEntry>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = type == null
            ? conn.Cmd(Select + " WHERE contact_id=@c ORDER BY occurred_at DESC, id DESC", ("c", contactId))
            : conn.Cmd(Select + " WHERE contact_id=@c AND type=@t ORDER BY occurred_at DESC, id DESC", ("c", contactId), ("t", type));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    private const string Select = "SELECT id,contact_id,type,occurred_at,subject,details,activity_id,created_at FROM history";

    private static HistoryEntry Read(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), ContactId = r.GetInt64(1), Type = r.GetString(2), OccurredAt = r.Date(3), Subject = r.GetString(4),
        Details = r.Str(5), ActivityId = r.IsDBNull(6) ? null : r.GetInt64(6), CreatedAt = r.Date(7),
    };
}
