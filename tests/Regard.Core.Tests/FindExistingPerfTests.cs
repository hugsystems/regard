using System.Diagnostics;
using Regard.Core.Quality;

namespace Regard.Core.Tests;

/// <summary>
/// Benchmark for "does this contact exist already?" (<c>contact add --if-not-exists</c>): with 5 000 contacts, 100 lookups must take less
/// than a second. Marked Perf, so the default test run skips it (<c>tools\test-all.ps1 -Perf</c> runs it).
/// </summary>
[Trait("Category", "Perf")]
public class FindExistingPerfTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task One_hundred_lookups_among_5000_contacts_take_less_than_a_second()
    {
        using var env = new TestEnv();
        await using (var conn = await env.Db.OpenConnectionAsync())
        {
            using (var pragma = conn.CreateCommand()) { pragma.CommandText = "PRAGMA synchronous = OFF"; await pragma.ExecuteNonQueryAsync(); }
            for (var i = 0; i < 5000; i++)
                await TestSeed.InsertContactAsync(conn, $"Name{i}", $"Firma{i} GmbH", (70000 + i % 900).ToString(), "Stadt" + i % 40, StatusCodes.Customer,
                    "0711" + (100000 + i), $"kontakt{i}@example.org");
        }

        var quality = new DataQualityService(env.Db, env.Time);
        await quality.FindExistingAsync(new Contact { LastName = "Warmup", Company = "Warmup GmbH" });   // opens the file, JIT

        var sw = Stopwatch.StartNew();
        var found = 0;
        for (var i = 0; i < 100; i++)
        {
            var existing = i % 2 == 0;
            var n = 100 + i * 37;
            var candidate = new Contact { LastName = existing ? $"Name{n}" : $"Neu{i}", Company = existing ? $"Firma{n} GmbH" : $"Neufirma{i}" };
            candidate.Emails.Add(new Email { Address = existing ? $"kontakt{n}@example.org" : $"neu{i}@example.org" });
            if (await quality.FindExistingAsync(candidate) != null) found++;
        }
        sw.Stop();

        output.WriteLine($"PERF 100 lookups among 5000 contacts: {sw.ElapsedMilliseconds} ms");
        Assert.Equal(50, found);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"100 lookups took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Duplicate_detection_over_5000_contacts_finishes_in_a_few_seconds()
    {
        using var env = new TestEnv();
        await using (var conn = await env.Db.OpenConnectionAsync())
        {
            using (var pragma = conn.CreateCommand()) { pragma.CommandText = "PRAGMA synchronous = OFF"; await pragma.ExecuteNonQueryAsync(); }
            for (var i = 0; i < 5000; i++)
                await TestSeed.InsertContactAsync(conn, $"Name{i}", $"Firma{i % 4900} GmbH", (70000 + i % 900).ToString(), "Stadt" + i % 40, StatusCodes.Customer,
                    "0711" + (100000 + i), $"kontakt{i}@example.org");
        }
        var sw = Stopwatch.StartNew();
        var groups = await new DataQualityService(env.Db, env.Time).FindDuplicatesAsync();
        sw.Stop();
        output.WriteLine($"PERF duplicate detection over 5000 contacts: {sw.ElapsedMilliseconds} ms");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"duplicate detection took {sw.ElapsedMilliseconds} ms");
        Assert.NotNull(groups);
    }
}
