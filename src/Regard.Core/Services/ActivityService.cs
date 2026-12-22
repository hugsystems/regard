using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Core.Services;

/// <summary>Appointments and tasks: CRUD, calendar range, task buckets and completion into history.</summary>
public sealed class ActivityService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public ActivityService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Saves a new activity. Validates first (<see cref="RegardValidationException"/>): subject required, end not before start,
    /// known type and priority, linked contacts exist and are not in the recycle bin. All-day items are stored in the canonical
    /// form (see <see cref="AllDay"/>).
    /// </summary>
    public async Task<long> CreateAsync(Activity a, CancellationToken ct = default)
    {
        var now = Iso.Format(_time.GetLocalNow());
        await using var conn = await _db.OpenConnectionAsync(ct);
        await ValidateAsync(conn, a, a.ContactIds, ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var id = await conn.InsertAsync("""
            INSERT INTO activity(type,subject,details,location,start,"end",all_day,priority,done_at,result,created_at,updated_at)
            VALUES(@type,@subject,@details,@location,@start,@end,@allday,@prio,@done,@result,@now,@now)
            """, Fields(a, now));
        await LinkAsync(conn, id, a.ContactIds);
        await tx.CommitAsync(ct);
        a.Id = id;
        return id;
    }

    /// <summary>Saves changes. Contacts that were already linked stay valid even when they are in the recycle bin now; new links must be live contacts.</summary>
    public async Task UpdateAsync(Activity a, CancellationToken ct = default)
    {
        var now = Iso.Format(_time.GetLocalNow());
        await using var conn = await _db.OpenConnectionAsync(ct);
        var linked = new HashSet<long>();
        await using (var cmd = conn.Cmd("SELECT contact_id FROM activity_contact WHERE activity_id=@a", ("a", a.Id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) linked.Add(r.GetInt64(0));
        await ValidateAsync(conn, a, a.ContactIds.Where(id => !linked.Contains(id)), ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var rows = await conn.ExecAsync("""
            UPDATE activity SET type=@type,subject=@subject,details=@details,location=@location,start=@start,"end"=@end,
              all_day=@allday,priority=@prio,done_at=@done,result=@result,updated_at=@now WHERE id=@id
            """, Fields(a, now).Append(("id", (object?)a.Id)).ToArray());
        if (rows == 0) throw new KeyNotFoundException($"Activity {a.Id} does not exist.");
        await conn.ExecAsync("DELETE FROM activity_contact WHERE activity_id=@id", ("id", a.Id));
        await LinkAsync(conn, a.Id, a.ContactIds);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        List<string> stored;
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct))
        {
            stored = await AttachmentService.RemoveRowsAsync(conn, OwnerTypes.Activity, id, ct);
            await conn.ExecAsync("DELETE FROM activity WHERE id=@id", ("id", id));
            await tx.CommitAsync(ct);
        }
        await AttachmentService.DeleteUnreferencedFilesAsync(conn, _db.AttachmentsDir, stored, ct);
    }

    /// <summary>One activity by id, also when all its contacts are in the recycle bin (lists hide those).</summary>
    public async Task<Activity?> GetAsync(long id, CancellationToken ct = default) =>
        (await QueryAsync("WHERE a.id=@id", new (string, object?)[] { ("id", id) }, ct, visibleOnly: false)).FirstOrDefault();

    /// <summary>
    /// Activities that overlap [from, to), ordered by start (calendar day/week/month). An item ending exactly at <paramref name="from"/>
    /// does not overlap (the exclusive all-day end of the day before is such an item).
    /// </summary>
    public Task<List<Activity>> GetRangeAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default) =>
        QueryAsync("""WHERE a.start < @to AND (a.start >= @from OR COALESCE(a."end", a.start) > @from)""",
            new (string, object?)[] { ("from", Iso.Format(from)), ("to", Iso.Format(to)) }, ct);

    /// <summary>All activities linked to a contact, newest first.</summary>
    public async Task<List<Activity>> GetForContactAsync(long contactId, CancellationToken ct = default)
    {
        var list = await QueryAsync("WHERE a.id IN (SELECT activity_id FROM activity_contact WHERE contact_id=@c)",
            new (string, object?)[] { ("c", contactId) }, ct);
        list.Reverse();
        return list;
    }

    /// <summary>Open (not completed) activities of a bucket, ordered by start. "Today" is the local day of the time provider.</summary>
    public Task<List<Activity>> GetTasksAsync(TaskBucket bucket, CancellationToken ct = default)
    {
        var tz = _time.LocalTimeZone;
        var today = _time.GetLocalNow().Date;
        string Midnight(int addDays)
        {
            var d = today.AddDays(addDays);
            return Iso.Format(new DateTimeOffset(d, tz.GetUtcOffset(d)));
        }

        const string open = "a.done_at IS NULL";
        return bucket switch
        {
            TaskBucket.Open => QueryAsync($"WHERE {open}", Array.Empty<(string, object?)>(), ct),
            TaskBucket.Overdue => QueryAsync($"WHERE {open} AND a.start < @t0", new (string, object?)[] { ("t0", Midnight(0)) }, ct),
            TaskBucket.Today => QueryAsync($"WHERE {open} AND a.start >= @t0 AND a.start < @t1", new (string, object?)[] { ("t0", Midnight(0)), ("t1", Midnight(1)) }, ct),
            TaskBucket.Next7Days => QueryAsync($"WHERE {open} AND a.start >= @t1 AND a.start < @t8", new (string, object?)[] { ("t1", Midnight(1)), ("t8", Midnight(8)) }, ct),
            TaskBucket.Later => QueryAsync($"WHERE {open} AND a.start >= @t8", new (string, object?)[] { ("t8", Midnight(8)) }, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(bucket)),
        };
    }

    /// <summary>
    /// Completes an open activity: stores the result, creates one history entry per linked contact
    /// (subject = activity subject, details = result) and shares the activity's attachments with each entry.
    /// </summary>
    public async Task CompleteAsync(long activityId, string? result, CancellationToken ct = default)
    {
        var nowDate = _time.GetLocalNow();
        var now = Iso.Format(nowDate);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        string type, subject;
        await using (var cmd = conn.Cmd("SELECT type, subject, done_at FROM activity WHERE id=@id", ("id", activityId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) throw new KeyNotFoundException($"Activity {activityId} does not exist.");
            if (!r.IsDBNull(2)) throw new InvalidOperationException("The activity is already completed.");
            type = r.GetString(0);
            subject = r.GetString(1);
        }

        await conn.ExecAsync("UPDATE activity SET done_at=@now, result=@r, updated_at=@now WHERE id=@id",
            ("now", now), ("r", Sql.Blank(result)), ("id", activityId));

        var contactIds = new List<long>();
        // Contacts in the recycle bin get no history entry (and no "last result").
        await using (var cmd = conn.Cmd("""
            SELECT ac.contact_id FROM activity_contact ac JOIN contact c ON c.id = ac.contact_id
            WHERE ac.activity_id=@id AND c.deleted_at IS NULL ORDER BY ac.contact_id
            """, ("id", activityId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) contactIds.Add(r.GetInt64(0));

        var historyType = type switch
        {
            ActivityTypes.Call => HistoryTypes.Call,
            ActivityTypes.Meeting => HistoryTypes.Meeting,
            _ => HistoryTypes.Task,
        };

        foreach (var contactId in contactIds)
        {
            var historyId = await HistoryService.InsertAsync(conn, new HistoryEntry
            {
                ContactId = contactId, Type = historyType, OccurredAt = nowDate, Subject = subject,
                Details = result, ActivityId = activityId,
            }, now);
            await conn.ExecAsync("""
                INSERT INTO attachment(owner_type,owner_id,file_name,stored_name,size,sha256,created_at)
                SELECT 'history', @h, file_name, stored_name, size, sha256, @now FROM attachment
                WHERE owner_type='activity' AND owner_id=@a
                """, ("h", historyId), ("now", now), ("a", activityId));
            if (!string.IsNullOrWhiteSpace(result))
                await conn.ExecAsync("UPDATE contact SET last_result=@r WHERE id=@c", ("r", result.Trim()), ("c", contactId));
        }
        await tx.CommitAsync(ct);
    }

    private static (string, object?)[] Fields(Activity a, string now) => new (string, object?)[]
    {
        ("type", a.Type), ("subject", a.Subject ?? ""), ("details", Sql.Blank(a.Details)), ("location", Sql.Blank(a.Location)),
        ("start", Iso.Format(a.Start)), ("end", a.End is { } e ? Iso.Format(e) : null), ("allday", a.AllDay ? 1 : 0),
        ("prio", a.Priority), ("done", a.DoneAt is { } d ? Iso.Format(d) : null), ("result", Sql.Blank(a.Result)), ("now", now),
    };

    private static async Task LinkAsync(SqliteConnection conn, long activityId, IEnumerable<long> contactIds)
    {
        foreach (var contactId in contactIds.Distinct())
            await conn.ExecAsync("INSERT INTO activity_contact(activity_id,contact_id) VALUES(@a,@c)", ("a", activityId), ("c", contactId));
    }

    /// <summary>
    /// Lists, calendar and tasks hide an activity when ALL its linked contacts are in the recycle bin;
    /// activities without any contact stay visible.
    /// </summary>
    private const string VisibleFilter = """
        (NOT EXISTS (SELECT 1 FROM activity_contact ac WHERE ac.activity_id = a.id)
         OR EXISTS (SELECT 1 FROM activity_contact ac JOIN contact c ON c.id = ac.contact_id WHERE ac.activity_id = a.id AND c.deleted_at IS NULL))
        """;

    private async Task ValidateAsync(SqliteConnection conn, Activity a, IEnumerable<long> contactsToCheck, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (string.IsNullOrWhiteSpace(a.Subject))
            throw RegardValidationException.Of("Activity.Error.Subject");
        if (!ActivityTypes.All.Contains(a.Type))
            throw RegardValidationException.Of("Activity.Error.Type", a.Type, string.Join(", ", ActivityTypes.All));
        if (!Priorities.All.Contains(a.Priority))
            throw RegardValidationException.Of("Activity.Error.Priority", a.Priority, string.Join(", ", Priorities.All));
        if (a.End is { } end && end < a.Start)
            throw RegardValidationException.Of("Activity.Error.End");

        if (a.AllDay)
        {
            // One rule for every caller (GUI, CLI, imports): 00:00 of the first day to 00:00 of the day after the last day.
            var (start, end2) = AllDay.Canonical(a.Start, a.End, _time.LocalTimeZone);
            a.Start = start;
            a.End = end2;
        }

        foreach (var id in contactsToCheck.Distinct())
            if (await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE id=@id AND deleted_at IS NULL", ("id", id)) == 0)
                throw RegardValidationException.Missing("Activity.Error.Contact", id);
    }

    private async Task<List<Activity>> QueryAsync(string where, (string, object?)[] args, CancellationToken ct, bool visibleOnly = true)
    {
        var list = new List<Activity>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        if (visibleOnly) where += " AND " + VisibleFilter;
        await using (var cmd = conn.Cmd($"""
            SELECT a.id,a.type,a.subject,a.details,a.location,a.start,a."end",a.all_day,a.priority,a.done_at,a.result,a.created_at,a.updated_at
            FROM activity a {where} ORDER BY a.start, a.id
            """, args))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                list.Add(new Activity
                {
                    Id = r.GetInt64(0), Type = r.GetString(1), Subject = r.GetString(2), Details = r.Str(3), Location = r.Str(4),
                    Start = r.Date(5), End = r.DateN(6), AllDay = r.GetInt32(7) != 0, Priority = r.GetString(8),
                    DoneAt = r.DateN(9), Result = r.Str(10), CreatedAt = r.Date(11), UpdatedAt = r.Date(12),
                });

        if (list.Count == 0) return list;
        var byId = list.ToDictionary(a => a.Id);
        await using (var cmd = conn.Cmd("SELECT activity_id, contact_id FROM activity_contact ORDER BY activity_id, contact_id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (byId.TryGetValue(r.GetInt64(0), out var a)) a.ContactIds.Add(r.GetInt64(1));
        return list;
    }
}
