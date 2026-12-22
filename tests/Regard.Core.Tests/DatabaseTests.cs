using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

public class DatabaseTests
{
    [Fact]
    public async Task Open_creates_db_with_wal_foreign_keys_and_schema_version()
    {
        using var env = new TestEnv();
        Assert.True(File.Exists(Path.Combine(env.Dir, "regard.db")));
        Assert.True(Directory.Exists(Path.Combine(env.Dir, "attachments")));
        await using var conn = await env.Db.OpenConnectionAsync();
        Assert.Equal("wal", Scalar(conn, "PRAGMA journal_mode").ToString());
        Assert.Equal(1L, Scalar(conn, "PRAGMA foreign_keys"));
        Assert.Equal((long)RegardDatabase.CurrentSchemaVersion, Scalar(conn, "PRAGMA user_version"));
    }

    [Fact]
    public async Task Open_is_idempotent_and_keeps_data()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Keep" });
        var again = RegardDatabase.Open(env.Dir);
        var contacts = new ContactService(again);
        Assert.Equal("Keep", (await contacts.GetAsync(id))!.LastName);
    }

    [Fact]
    public void Open_refuses_newer_schema()
    {
        using var env = new TestEnv();
        using (var conn = new SqliteConnection($"Data Source={env.Db.DatabasePath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 999";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidOperationException>(() => RegardDatabase.Open(env.Dir));
    }

    [Fact]
    public async Task Seeds_status_rows_with_distinct_colors()
    {
        using var env = new TestEnv();
        var list = await env.Statuses.ListAsync();
        Assert.Equal(new[] { "CUS", "PRO", "SUP", "PAR", "OTH" }, list.Select(s => s.Code).ToArray());
        Assert.Equal(list.Count, list.Select(s => s.Color).Distinct().Count());
        Assert.Equal("Customer", list.First(s => s.Code == "CUS").Label);
        Assert.Equal("Partner", list.First(s => s.Code == "PAR").Label);
        Assert.Equal(new[] { "customer", "prospect", "supplier", "partner", "other" }, list.Select(s => s.BuiltinKey).ToArray());
    }

    [Fact]
    public async Task Foreign_keys_cascade_children_on_purge()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "Cascade",
            Phones = { new Phone { Number = "07832 555-1" } },
        });
        await env.Contacts.PurgeAsync(id);
        await using var conn = await env.Db.OpenConnectionAsync();
        Assert.Equal(0L, Scalar(conn, "SELECT COUNT(*) FROM phone"));
    }

    private static object Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()!;
    }
}

public class DataLocationTests
{
    [Fact]
    public void Env_variable_wins_over_demo_and_real()
    {
        var loc = DataLocation.Resolve(demo: true, getEnv: k => k == "REGARD_DATA_DIR" ? @"C:\x\data" : null, localAppData: @"C:\L");
        Assert.Equal(@"C:\x\data", loc.DataDir);
    }

    [Fact]
    public void Demo_uses_demo_subfolder()
    {
        var loc = DataLocation.Resolve(true, _ => null, @"C:\L");
        Assert.Equal(Path.Combine(@"C:\L", "Regard", "Demo"), loc.DataDir);
        Assert.True(loc.IsDemo);
    }

    [Fact]
    public void Real_uses_regard_folder_and_exposes_paths()
    {
        var loc = DataLocation.Resolve(false, _ => "", @"C:\L");
        Assert.Equal(Path.Combine(@"C:\L", "Regard"), loc.DataDir);
        Assert.Equal(Path.Combine(@"C:\L", "Regard", "regard.db"), loc.DatabasePath);
        Assert.Equal(Path.Combine(@"C:\L", "Regard", "attachments"), loc.AttachmentsDir);
        Assert.Equal(Path.Combine(@"C:\L", "Regard", "logs"), loc.LogsDir);
    }
}

public class ExplicitLocationTests
{
    [Fact]
    public void Explicit_data_dir_wins_over_everything()
    {
        var loc = DataLocation.Resolve(true, k => @"C:\env", @"C:\L", explicitDataDir: @"D:\cli");
        Assert.Equal(@"D:\cli", loc.DataDir);
        Assert.Equal(@"D:\cli", DataLocation.FromDirectory(@"D:\cli").DataDir);
    }
}

public class StatisticsAndExportServiceTests
{
    [Fact]
    public async Task Statistics_count_contacts_history_and_tasks()
    {
        using var env = new TestEnv();
        var a = await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = "CUS" });
        await env.Contacts.CreateAsync(new Contact { LastName = "B", StatusCode = "CUS" });
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "C", StatusCode = "SUP" });
        await env.Contacts.DeleteAsync(c);
        await env.History.AddAsync(new HistoryEntry { ContactId = a, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow().AddDays(-3), Subject = "x" });
        await env.History.AddAsync(new HistoryEntry { ContactId = a, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow().AddDays(-90), Subject = "y" });
        await env.Activities.CreateAsync(new Activity { Subject = "overdue", Start = env.Time.GetLocalNow().AddDays(-2) });
        await env.Activities.CreateAsync(new Activity { Subject = "soon", Start = env.Time.GetLocalNow().AddDays(2) });

        var s = await new StatisticsService(env.Db, env.Time).GetAsync();
        Assert.Equal(2, s.Contacts);
        Assert.Equal(1, s.DeletedContacts);
        Assert.Equal(2, s.ContactsByStatus.Single(x => x.StatusCode == "CUS").Count);
        Assert.Equal(2, s.HistoryEntries);
        Assert.Equal(1, s.HistoryLast30Days);
        Assert.Equal(2, s.OpenActivities);
        Assert.Equal(1, s.OverdueActivities);
        Assert.Equal(1, s.ActivitiesNext7Days);
    }

    [Fact]
    public async Task Export_service_exports_the_filtered_sorted_list()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "Zeta", StatusCode = "CUS" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Alpha", StatusCode = "CUS" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Other", StatusCode = "SUP" });
        var path = Path.Combine(env.Dir, "x.xlsx");
        var n = await new ContactExportService(env.Db).ExportAsync(
            new ContactQuery { StatusCodes = { "CUS" }, SortBy = ContactSortColumn.Name }, new[] { ExportColumn.Name }, path);
        Assert.Equal(2, n);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Assert.Equal("Alpha", wb.Worksheet(1).Cell(2, 1).GetString());
        Assert.Equal("Zeta", wb.Worksheet(1).Cell(3, 1).GetString());
    }
}
