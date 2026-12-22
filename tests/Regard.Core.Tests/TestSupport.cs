namespace Regard.Core.Tests;

/// <summary>A database in a fresh temp folder; deleted on dispose. Never touches real data.</summary>
public sealed class TestEnv : IDisposable
{
    public string Dir { get; }
    public RegardDatabase Db { get; }
    public TestTime Time { get; }
    public ContactService Contacts { get; }
    public ContactSearch Search { get; }
    public ActivityService Activities { get; }
    public HistoryService History { get; }
    public NoteService Notes { get; }
    public AttachmentService Attachments { get; }
    public SavedSearchService SavedSearches { get; }
    public StatusService Statuses { get; }

    public TestEnv(DateTimeOffset? now = null)
    {
        Dir = Path.Combine(Path.GetTempPath(), "regard-tests-" + Guid.NewGuid().ToString("N"));
        Db = RegardDatabase.Open(Dir);
        Time = new TestTime(now ?? new DateTimeOffset(2026, 6, 10, 10, 0, 0, TimeSpan.FromHours(2)));
        Contacts = new ContactService(Db, Time);
        Search = new ContactSearch(Db);
        Activities = new ActivityService(Db, Time);
        History = new HistoryService(Db, Time);
        Notes = new NoteService(Db, Time);
        Attachments = new AttachmentService(Db, Time);
        SavedSearches = new SavedSearchService(Db);
        Statuses = new StatusService(Db);
    }

    public string WriteFile(string name, string content)
    {
        var path = Path.Combine(Dir, "src-" + Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch (IOException) { }
        foreach (var extra in new[] { Dir + ".zip", Dir + "-bad.zip", Dir + "-slip.zip" })
            try { File.Delete(extra); } catch (IOException) { }
    }
}

/// <summary>The one fixed "now" of the Core tests that need a clock (Wednesday 2026-06-10, 10:00, +02:00).</summary>
public static class TestClock
{
    public static readonly DateTimeOffset Now = new(2026, 6, 10, 10, 0, 0, TimeSpan.FromHours(2));
    public static TestTime Time() => new(Now);
}

public sealed class TestTime : TimeProvider
{
    private DateTimeOffset _now;
    public TestTime(DateTimeOffset now) => _now = now;
    public void Set(DateTimeOffset now) => _now = now;
    public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("test", _now.Offset, "test", "test");
}

/// <summary>Raw inserts for bulk tests (bypasses services on purpose).</summary>
public static class TestSeed
{
    public static async Task<long> InsertContactAsync(Microsoft.Data.Sqlite.SqliteConnection conn, string last, string? company,
        string? zip, string? city, string? status, string? phone, string? email)
    {
        long id;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO contact(kind,last_name,company,status_code,created_at,updated_at) VALUES('person',$l,$c,$s,'2026-01-01T00:00:00+01:00','2026-01-01T00:00:00+01:00'); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$l", last);
            cmd.Parameters.AddWithValue("$c", (object?)company ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", (object?)status ?? DBNull.Value);
            id = (long)(await cmd.ExecuteScalarAsync())!;
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO address(contact_id,kind,zip,city) VALUES($i,'business',$z,$c); INSERT INTO phone(contact_id,kind,number,normalized) VALUES($i,'business',$p,$p); INSERT INTO email(contact_id,kind,address) VALUES($i,'business',$e);";
            cmd.Parameters.AddWithValue("$i", id);
            cmd.Parameters.AddWithValue("$z", (object?)zip ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$c", (object?)city ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$p", (object?)phone ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$e", (object?)email ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }
        await ContactSearchIndex.RebuildKeysAsync(conn, id);
        return id;
    }
}
