using System.Text.RegularExpressions;
using Regard.Core.Data;
using Regard.Core.Models;

namespace Regard.Core.Services;

/// <summary>A status with the number of contacts (deleted ones included) that use it; it can only be deleted at 0.</summary>
public sealed record StatusUsage(Status Status, int ContactCount)
{
    public bool CanDelete => ContactCount == 0;
}

public sealed partial class StatusService
{
    private readonly RegardDatabase _db;

    public StatusService(RegardDatabase db) => _db = db;

    [GeneratedRegex("^[A-Za-z0-9]{1,8}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorPattern();

    public async Task<List<Status>> ListAsync(CancellationToken ct = default)
    {
        var list = new List<Status>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("SELECT code,label,color,sort,builtin_key FROM status ORDER BY sort, code");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new Status { Code = r.GetString(0), Label = r.GetString(1), Color = r.GetString(2), Sort = r.GetInt32(3), BuiltinKey = r.IsDBNull(4) ? null : r.GetString(4) });
        return list;
    }

    /// <summary>All statuses with their usage count (settings page: delete is offered only for unused ones).</summary>
    public async Task<List<StatusUsage>> ListWithUsageAsync(CancellationToken ct = default)
    {
        var list = new List<StatusUsage>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("""
            SELECT s.code,s.label,s.color,s.sort,(SELECT COUNT(*) FROM contact c WHERE c.status_code = s.code),s.builtin_key
            FROM status s ORDER BY s.sort, s.code
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new StatusUsage(
                new Status { Code = r.GetString(0), Label = r.GetString(1), Color = r.GetString(2), Sort = r.GetInt32(3), BuiltinKey = r.IsDBNull(5) ? null : r.GetString(5) }, r.GetInt32(4)));
        return list;
    }

    public async Task<Status?> GetAsync(string code, CancellationToken ct = default) =>
        (await ListAsync(ct)).FirstOrDefault(s => s.Code == code);

    /// <summary>Inserts or updates by code. Code: 1-8 letters or digits; label required; color <c>#RRGGBB</c>.</summary>
    /// <exception cref="RegardValidationException">A rule is violated.</exception>
    public async Task SaveAsync(Status status, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (string.IsNullOrWhiteSpace(status.Code))
            throw RegardValidationException.Of("Status.Error.Code");
        if (!CodePattern().IsMatch(status.Code))
            throw RegardValidationException.Of("Status.Error.CodeFormat");
        if (string.IsNullOrWhiteSpace(status.Label))
            throw RegardValidationException.Of("Status.Error.Label");
        if (!ColorPattern().IsMatch(status.Color ?? ""))
            throw RegardValidationException.Of("Status.Error.Color");

        await using var conn = await _db.OpenConnectionAsync(ct);
        await conn.ExecAsync("""
            INSERT INTO status(code,label,color,sort) VALUES(@c,@l,@col,@s)
            ON CONFLICT(code) DO UPDATE SET label=excluded.label, color=excluded.color, sort=excluded.sort
            """, ("c", status.Code), ("l", status.Label.Trim()), ("col", status.Color!.ToUpperInvariant()), ("s", status.Sort));
    }

    public async Task DeleteAsync(string code, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        if (await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE status_code=@c", ("c", code)) > 0)
            throw new InvalidOperationException($"Status {code} is in use and cannot be deleted.");
        await conn.ExecAsync("DELETE FROM status WHERE code=@c", ("c", code));
    }
}
