using Microsoft.Data.Sqlite;

namespace Regard.Core.Data;

/// <summary>Small key/value settings stored in the database itself (table <c>meta</c>), for example the demo flag.</summary>
public static class MetaStore
{
    public static async Task<string?> GetAsync(RegardDatabase db, string key, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await GetAsync(conn, key, ct);
    }

    public static async Task SetAsync(RegardDatabase db, string key, string value, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecAsync("INSERT INTO meta(key,value) VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("k", key), ("v", value));
    }

    public static async Task DeleteAsync(RegardDatabase db, IEnumerable<string> keys, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        foreach (var key in keys) await conn.ExecAsync("DELETE FROM meta WHERE key=@k", ("k", key));
    }

    internal static async Task<string?> GetAsync(SqliteConnection conn, string key, CancellationToken ct = default)
    {
        await using var cmd = conn.Cmd("SELECT value FROM meta WHERE key=@k", ("k", key));
        return await cmd.ExecuteScalarAsync(ct) as string;
    }
}
