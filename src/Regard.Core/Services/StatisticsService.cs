using Regard.Core.Data;

namespace Regard.Core.Services;

public sealed record StatusCount(string? StatusCode, string? Label, int Count);

public sealed record RegardStatistics(
    int Contacts,
    int DeletedContacts,
    IReadOnlyList<StatusCount> ContactsByStatus,
    int HistoryEntries,
    int HistoryLast30Days,
    int OpenActivities,
    int OverdueActivities,
    int ActivitiesToday,
    int ActivitiesNext7Days,
    int Attachments,
    long AttachmentBytes);

/// <summary>Counts for dashboards, the CLI <c>stats</c> command and quick checks. Same numbers for every front end.</summary>
public sealed class StatisticsService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public StatisticsService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<RegardStatistics> GetAsync(CancellationToken ct = default)
    {
        var activities = new ActivityService(_db, _time);
        var since = Iso.Format(_time.GetLocalNow().AddDays(-30));

        var byStatus = new List<StatusCount>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using (var cmd = conn.Cmd("""
            SELECT c.status_code, s.label, COUNT(*) FROM contact c LEFT JOIN status s ON s.code=c.status_code
            WHERE c.deleted_at IS NULL GROUP BY c.status_code, s.label ORDER BY COALESCE(s.sort, 999), c.status_code
            """))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) byStatus.Add(new StatusCount(r.Str(0), r.Str(1), r.GetInt32(2)));

        long bytes = 0;
        await using (var cmd = conn.Cmd("SELECT COALESCE(SUM(size),0) FROM attachment"))
            bytes = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));

        return new RegardStatistics(
            Contacts: (int)await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE deleted_at IS NULL"),
            DeletedContacts: (int)await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE deleted_at IS NOT NULL"),
            ContactsByStatus: byStatus,
            HistoryEntries: (int)await conn.CountAsync("SELECT COUNT(*) FROM history"),
            HistoryLast30Days: (int)await conn.CountAsync("SELECT COUNT(*) FROM history WHERE occurred_at >= @s", ("s", since)),
            OpenActivities: (await activities.GetTasksAsync(Models.TaskBucket.Open, ct)).Count,
            OverdueActivities: (await activities.GetTasksAsync(Models.TaskBucket.Overdue, ct)).Count,
            ActivitiesToday: (await activities.GetTasksAsync(Models.TaskBucket.Today, ct)).Count,
            ActivitiesNext7Days: (await activities.GetTasksAsync(Models.TaskBucket.Next7Days, ct)).Count,
            Attachments: (int)await conn.CountAsync("SELECT COUNT(*) FROM attachment"),
            AttachmentBytes: bytes);
    }
}
