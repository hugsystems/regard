using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Regard.Core.Data;

/// <summary>ISO-8601 text dates in local time with offset, as stored in the database.</summary>
public static class Iso
{
    public static string Format(DateTimeOffset value) =>
        value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    public static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None);
}

/// <summary>Small ADO.NET helpers. Parameter names are given without the "@".</summary>
internal static class Sql
{
    public static SqliteCommand Cmd(this SqliteConnection conn, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue("@" + name, value ?? DBNull.Value);
        return cmd;
    }

    public static async Task<int> ExecAsync(this SqliteConnection conn, string sql, params (string, object?)[] args)
    {
        await using var cmd = conn.Cmd(sql, args);
        return await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<long> InsertAsync(this SqliteConnection conn, string sql, params (string, object?)[] args)
    {
        await using var cmd = conn.Cmd(sql + "; SELECT last_insert_rowid();", args);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    public static async Task<long> CountAsync(this SqliteConnection conn, string sql, params (string, object?)[] args)
    {
        await using var cmd = conn.Cmd(sql, args);
        var v = await cmd.ExecuteScalarAsync();
        return v is null or DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    }

    public static string? Str(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    public static DateTimeOffset Date(this SqliteDataReader r, int i) => Iso.Parse(r.GetString(i));
    public static DateTimeOffset? DateN(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Iso.Parse(r.GetString(i));

    /// <summary>Trims; whitespace-only becomes null.</summary>
    public static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
