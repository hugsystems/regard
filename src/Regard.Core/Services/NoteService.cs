using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;

namespace Regard.Core.Services;

public sealed class NoteService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public NoteService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<long> AddAsync(long contactId, string text, CancellationToken ct = default)
    {
        var now = Iso.Format(_time.GetLocalNow());
        await using var conn = await _db.OpenConnectionAsync(ct);
        var id = await conn.InsertAsync("INSERT INTO note(contact_id,text,created_at,updated_at) VALUES(@c,@t,@n,@n)",
            ("c", contactId), ("t", text), ("n", now));
        await ContactSearchIndex.RebuildAsync(conn, contactId, ct);
        return id;
    }

    public async Task UpdateAsync(long noteId, string text, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var contactId = await OwnerAsync(conn, noteId);
        await conn.ExecAsync("UPDATE note SET text=@t, updated_at=@n WHERE id=@id",
            ("t", text), ("n", Iso.Format(_time.GetLocalNow())), ("id", noteId));
        if (contactId != null) await ContactSearchIndex.RebuildAsync(conn, contactId.Value, ct);
    }

    public async Task DeleteAsync(long noteId, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var contactId = await OwnerAsync(conn, noteId);
        await conn.ExecAsync("DELETE FROM note WHERE id=@id", ("id", noteId));
        if (contactId != null) await ContactSearchIndex.RebuildAsync(conn, contactId.Value, ct);
    }

    /// <summary>One note by id, or null.</summary>
    public async Task<Note?> GetAsync(long noteId, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("SELECT id,contact_id,text,created_at,updated_at FROM note WHERE id=@id", ("id", noteId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new Note { Id = r.GetInt64(0), ContactId = r.GetInt64(1), Text = r.GetString(2), CreatedAt = r.Date(3), UpdatedAt = r.Date(4) }
            : null;
    }

    /// <summary>Newest first.</summary>
    public async Task<List<Note>> GetForContactAsync(long contactId, CancellationToken ct = default)
    {
        var list = new List<Note>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("SELECT id,contact_id,text,created_at,updated_at FROM note WHERE contact_id=@c ORDER BY created_at DESC, id DESC", ("c", contactId));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Note { Id = r.GetInt64(0), ContactId = r.GetInt64(1), Text = r.GetString(2), CreatedAt = r.Date(3), UpdatedAt = r.Date(4) });
        return list;
    }

    private static async Task<long?> OwnerAsync(Microsoft.Data.Sqlite.SqliteConnection conn, long noteId)
    {
        await using var cmd = conn.Cmd("SELECT contact_id FROM note WHERE id=@id", ("id", noteId));
        return await cmd.ExecuteScalarAsync() as long?;
    }
}
