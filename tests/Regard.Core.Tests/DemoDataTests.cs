using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

/// <summary>Generates the demo data set once and checks its shape.</summary>
public sealed class DemoFixture : IAsyncLifetime
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "regard-demo-" + Guid.NewGuid().ToString("N"));
    public RegardDatabase Db { get; private set; } = null!;
    public DemoDataResult Result { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        using (Regard.Localization.Loc.Scope("de"))   // the demo data of these tests is German; DemoLanguageTests checks both languages
            Result = await DemoDataGenerator.EnsureDemoDataAsync(Dir, reset: false, TestClock.Time());
        Db = RegardDatabase.Open(Dir);
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(Dir, true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    public async Task<List<string?>> Column(string sql)
    {
        await using var conn = await Db.OpenConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var list = new List<string?>();
        using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(r.IsDBNull(0) ? null : r.GetString(0));
        return list;
    }

    public async Task<long> Count(string table)
    {
        await using var conn = await Db.OpenConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}

public class DemoDataTests : IClassFixture<DemoFixture>
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // the demo data of these tests is German

    private readonly DemoFixture _f;
    public DemoDataTests(DemoFixture f) => _f = f;

    [Fact]
    public async Task Has_expected_volume()
    {
        Assert.InRange(await _f.Count("contact"), 380, 420);
        Assert.InRange(await _f.Count("history"), 2300, 2700);
        Assert.InRange(await _f.Count("activity"), 55, 65);
        Assert.InRange(await _f.Count("attachment"), 25, 40);
        Assert.True(await _f.Count("note") > 50);
        Assert.True(await _f.Count("contact_person") > 20);
        Assert.True(await _f.Count("saved_search") >= 1);
        Assert.Equal(await _f.Count("contact"), _f.Result.Contacts);
    }

    [Fact]
    public async Task Statuses_are_mixed_with_customers_dominant()
    {
        var codes = await _f.Column("SELECT status_code FROM contact");
        var groups = codes.GroupBy(c => c).ToDictionary(g => g.Key ?? "", g => g.Count());
        Assert.True(groups.Count >= 5);
        Assert.Equal("CUS", groups.OrderByDescending(kv => kv.Value).First().Key);
    }

    [Fact]
    public async Task Emails_are_only_example_domains_and_phones_use_555()
    {
        var emails = await _f.Column("SELECT address FROM email");
        Assert.NotEmpty(emails);
        Assert.All(emails, e => Assert.Matches(@"@example\.(com|org)$", e!));
        var phones = await _f.Column("SELECT number FROM phone");
        Assert.All(phones, p => Assert.Matches(@"^0\d{2,5} 555[\d-]*$", p!));
        var perPhone = (await _f.Column("SELECT COUNT(*) FROM phone GROUP BY contact_id")).Select(int.Parse!).ToList();
        Assert.InRange(perPhone.Min(), 1, 3);
        Assert.InRange(perPhone.Max(), 1, 3);
    }

    [Fact]
    public async Task Companies_are_fictional_and_carry_tags()
    {
        var tags = await _f.Column("SELECT name FROM tag");
        Assert.Contains("Key-Account", tags);
        Assert.Contains("Wartungsvertrag", tags);
        Assert.Contains("Automation", tags);
        var companies = await _f.Column("SELECT company FROM contact WHERE company IS NOT NULL");
        Assert.Contains(companies, c => c!.Contains("Kessler Logistics GmbH"));
        Assert.True(companies.Distinct().Count() > 200);
    }

    [Fact]
    public async Task Dates_span_five_years_and_activities_cover_past_and_future()
    {
        var oldest = (await _f.Column("SELECT MIN(occurred_at) FROM history")).Single()!;
        Assert.True(DateTimeOffset.Parse(oldest) < TestClock.Now.AddYears(-4));
        var starts = (await _f.Column("SELECT start FROM activity")).Select(s => DateTimeOffset.Parse(s!)).ToList();
        var now = TestClock.Now;
        Assert.Contains(starts, s => s < now.AddDays(-20));
        Assert.Contains(starts, s => s > now.AddDays(40));
        var open = await _f.Column("SELECT COUNT(*) FROM activity WHERE done_at IS NULL");
        var done = await _f.Column("SELECT COUNT(*) FROM activity WHERE done_at IS NOT NULL");
        Assert.True(int.Parse(open[0]!) > 15);
        Assert.True(int.Parse(done[0]!) > 5);
        var overdue = await _f.Column($"SELECT COUNT(*) FROM activity WHERE done_at IS NULL AND start < '{now:yyyy-MM-ddTHH:mm:ss}'");
        Assert.True(int.Parse(overdue[0]!) >= 1);
    }

    [Fact]
    public async Task Attachment_files_exist_and_are_small_valid_pdf_or_xlsx()
    {
        var rows = await _f.Column("SELECT stored_name || '|' || file_name || '|' || size FROM attachment");
        Assert.Contains(rows, r => r!.Split('|')[1].EndsWith(".pdf"));
        Assert.Contains(rows, r => r!.Split('|')[1].EndsWith(".xlsx"));
        foreach (var r in rows)
        {
            var p = r!.Split('|');
            var path = Path.Combine(_f.Dir, "attachments", p[0]);
            Assert.True(File.Exists(path), path);
            Assert.True(new FileInfo(path).Length < 100_000);
            Assert.Equal(long.Parse(p[2]), new FileInfo(path).Length);
            var head = File.ReadAllBytes(path).Take(4).ToArray();
            if (p[1].EndsWith(".pdf")) Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(head));
            else Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(head, 0, 2));
        }
        var pdf = rows.First(r => r!.Split('|')[1].EndsWith(".pdf"))!.Split('|');
        Assert.Matches(@"Angebot AN-\d+ Demo", File.ReadAllText(Path.Combine(_f.Dir, "attachments", pdf[0]), System.Text.Encoding.Latin1));
    }

    [Fact]
    public async Task Quick_search_works_on_demo_data()
    {
        var search = new ContactSearch(_f.Db);
        Assert.NotEmpty(await search.SearchAsync(new ContactQuery { QuickText = "kessler" }));
        var zip777 = await search.SearchAsync(new ContactQuery { Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") } });
        Assert.NotEmpty(zip777);
    }

    [Fact]
    public async Task Ensure_is_idempotent_and_reset_regenerates_identical_counts()
    {
        var again = await DemoDataGenerator.EnsureDemoDataAsync(_f.Dir, reset: false, TestClock.Time());
        Assert.False(again.Generated);
        Assert.Equal(_f.Result.Contacts, await _f.Count("contact"));

        using var other = new TestEnv();
        var r2 = await DemoDataGenerator.EnsureDemoDataAsync(other.Dir + "-demo", reset: true, TestClock.Time());
        try
        {
            Assert.True(r2.Generated);
            Assert.Equal(_f.Result.Contacts, r2.Contacts);
            Assert.Equal(_f.Result.HistoryEntries, r2.HistoryEntries);
            Assert.Equal(_f.Result.Activities, r2.Activities);
        }
        finally { try { Directory.Delete(other.Dir + "-demo", true); } catch (IOException) { } }
    }
}
