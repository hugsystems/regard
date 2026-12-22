using Microsoft.Data.Sqlite;

namespace Regard.Core.Data;

/// <summary>
/// Makes a permanent delete really permanent: freed database pages are overwritten with zeros (<c>secure_delete</c>, also for the
/// full-text index) and afterwards the file is rewritten (<c>VACUUM</c>) and the write-ahead log is emptied, so the deleted text does
/// not stay in free pages, index segments or <c>regard.db-wal</c>. Existing backups and older copies are not touched by this.
/// </summary>
public static class SecureStorage
{
    /// <summary>Call on the connection BEFORE the deleting statements.</summary>
    public static async Task EnableAsync(SqliteConnection conn)
    {
        await conn.ExecAsync("PRAGMA secure_delete = ON");
        try { await conn.ExecAsync("INSERT INTO contact_fts(contact_fts, rank) VALUES('secure-delete', 1)"); }
        catch (SqliteException) { /* older SQLite without the FTS5 option: VACUUM below rewrites the index pages anyway */ }
    }

    /// <summary>Call AFTER the delete committed, outside of a transaction.</summary>
    public static async Task CompactAsync(SqliteConnection conn)
    {
        // FTS5 keeps the terms of deleted documents in old index segments (even with secure-delete, which only clears their doclists).
        // Rebuilding writes new segments from the live rows; the old pages are freed and, with secure_delete on, zeroed.
        await conn.ExecAsync("INSERT INTO contact_fts(contact_fts) VALUES('rebuild')");
        await conn.ExecAsync("VACUUM");
        if (!await CheckpointAsync(conn))
            System.Diagnostics.Trace.TraceWarning("Regard: the write-ahead log could not be emptied after a permanent delete (another program has the database open); the deleted text stays in regard.db-wal until it is.");
    }

    /// <summary>
    /// <c>wal_checkpoint(TRUNCATE)</c> does not fail when another connection is reading: it reports "busy" in its result row. Retries a few
    /// times; returns true when the log was emptied.
    /// </summary>
    public static async Task<bool> CheckpointAsync(SqliteConnection conn, int attempts = 5, int delayMs = 200)
    {
        for (var i = 0; i < attempts; i++)
        {
            await using var cmd = conn.Cmd("PRAGMA wal_checkpoint(TRUNCATE)");
            await using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync() && r.GetInt64(0) == 0) return true;
            if (i < attempts - 1) await Task.Delay(delayMs);
        }
        return false;
    }
}
