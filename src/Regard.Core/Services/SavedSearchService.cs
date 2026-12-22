using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;

namespace Regard.Core.Services;

public sealed class SavedSearchService
{
    private readonly RegardDatabase _db;

    public SavedSearchService(RegardDatabase db) => _db = db;

    public async Task<List<SavedSearch>> ListAsync(CancellationToken ct = default)
    {
        var list = new List<SavedSearch>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("SELECT id,name,filter_json FROM saved_search ORDER BY name COLLATE NOCASE");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new SavedSearch(r.GetInt64(0), r.GetString(1), ContactQuerySerializer.FromJson(r.GetString(2))));
        return list;
    }

    /// <summary>Saves under the given name; an existing search with the same name (ignoring case) is overwritten.</summary>
    public async Task<long> SaveAsync(string name, ContactQuery query, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var json = ContactQuerySerializer.ToJson(query);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("SELECT id FROM saved_search WHERE name=@n COLLATE NOCASE", ("n", name.Trim()));
        var existing = await cmd.ExecuteScalarAsync(ct);
        if (existing is long id)
        {
            await conn.ExecAsync("UPDATE saved_search SET filter_json=@j WHERE id=@id", ("j", json), ("id", id));
            return id;
        }
        return await conn.InsertAsync("INSERT INTO saved_search(name,filter_json) VALUES(@n,@j)", ("n", name.Trim()), ("j", json));
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await conn.ExecAsync("DELETE FROM saved_search WHERE id=@id", ("id", id));
    }
}
