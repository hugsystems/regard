using Regard.Core.Quality;

namespace Regard.Core.Tests;

public class QualityScoreTests
{
    private static Contact Complete(string last, string? email = "a@example.com") => new()
    {
        LastName = last, FirstName = "Anna", StatusCode = "CUS",
        Addresses = { new Address { Street = "Weg 1", Zip = "79100", City = "Freiburg" } },
        Emails = { new Email { Address = email ?? "x@example.com" } },
        Phones = { new Phone { Number = "0761 123456" } },
    };

    [Fact]
    public async Task Ninety_nine_of_four_hundred_with_a_missing_email_is_not_very_good()
    {
        using var env = new TestEnv();
        for (var i = 0; i < 400; i++)
        {
            var c = Complete("K" + i);
            if (i < 99) c.Emails.Clear();
            var id = await env.Contacts.CreateAsync(c);
            await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });
        }
        var report = await new DataQualityService(env.Db, env.Time).AnalyzeAsync();
        Assert.Equal(400, report.ContactCount);
        Assert.Equal(99, report.ContactsWithIssues);
        Assert.Equal(88, report.Score);   // 100 - 99 * 0.5 / 400 * 100 = 87.6
        Assert.Equal(QualityBand.Good, QualityKinds.BandOf(report.Score));
        Assert.NotEqual(QualityBand.VeryGood, QualityKinds.BandOf(report.Score));
    }

    [Theory]
    [InlineData(100, QualityBand.VeryGood)]
    [InlineData(95, QualityBand.VeryGood)]
    [InlineData(94, QualityBand.Good)]
    [InlineData(85, QualityBand.Good)]
    [InlineData(84, QualityBand.Fair)]
    [InlineData(70, QualityBand.Fair)]
    [InlineData(69, QualityBand.Poor)]
    [InlineData(0, QualityBand.Poor)]
    public void Bands(int score, QualityBand expected) => Assert.Equal(expected, QualityKinds.BandOf(score));

    [Fact]
    public void Care_hints_are_separate_from_data_quality()
    {
        Assert.Equal(QualityCategory.CareHint, QualityKinds.CategoryOf(QualityIssueKind.NoHistoryForYears));
        Assert.Equal(QualityCategory.CareHint, QualityKinds.CategoryOf(QualityIssueKind.OverdueOpenActivity));
        foreach (var kind in Enum.GetValues<QualityIssueKind>().Except([QualityIssueKind.NoHistoryForYears, QualityIssueKind.OverdueOpenActivity]))
            Assert.Equal(QualityCategory.DataQuality, QualityKinds.CategoryOf(kind));
    }

    [Fact]
    public async Task Only_care_hints_leave_the_score_at_100_and_are_counted_separately()
    {
        using var env = new TestEnv();   // now = 2026-06-10
        var id = await env.Contacts.CreateAsync(Complete("Alt"));
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = new DateTimeOffset(2022, 1, 5, 9, 0, 0, TimeSpan.FromHours(1)), Subject = "alt" });
        await env.Activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "Nachfassen", Start = env.Time.GetLocalNow().AddDays(-4), ContactIds = { id } });

        var report = await new DataQualityService(env.Db, env.Time).AnalyzeAsync();
        Assert.Equal(100, report.Score);
        Assert.Equal(0, report.ContactsWithIssues);
        Assert.Equal(1, report.ContactsWithCareHints);
        Assert.Equal(2, report.Issues.Count);
        Assert.All(report.Issues, i => Assert.Equal(QualityCategory.CareHint, i.Category));
        Assert.NotNull(report.CheckedAt);
    }

    [Fact]
    public async Task Score_weights_one_wrong_value_heavier_than_a_cosmetic_gap()
    {
        using var env = new TestEnv();
        var cosmetic = Complete("Kosmetik");
        cosmetic.FirstName = null;                          // weight 1 -> damage 0.25
        var wrong = Complete("Falsch", email: "kaputt");    // weight 3 -> damage 0.75
        await env.Contacts.CreateAsync(cosmetic);
        await env.Contacts.CreateAsync(wrong);
        var report = await new DataQualityService(env.Db, env.Time).AnalyzeAsync();
        Assert.Equal(50, report.Score);                     // 100 * (1 - (0.25 + 0.75) / 2)
        Assert.Equal(2, report.ContactsWithIssues);
    }

    [Fact]
    public async Task Issue_carries_company_and_first_phone_for_the_detail_column()
    {
        using var env = new TestEnv();
        var c = Complete("Mit", email: null);
        c.Emails.Clear();
        c.Company = "Muster GmbH";
        await env.Contacts.CreateAsync(c);
        var issue = (await new DataQualityService(env.Db, env.Time).AnalyzeAsync()).Issues.Single(i => i.Kind == QualityIssueKind.MissingEmail);
        Assert.Equal("Muster GmbH", issue.Company);
        Assert.Equal("0761 123456", issue.Phone);
    }

    [Fact]
    public async Task Ignore_hides_the_issue_and_lifts_the_score_and_unignore_brings_it_back()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var c = Complete("Ohne");
        c.Emails.Clear();
        var id = await env.Contacts.CreateAsync(c);
        Assert.Equal(50, (await service.AnalyzeAsync()).Score);

        await service.IgnoreAsync(id, QualityIssueKind.MissingEmail);
        await service.IgnoreAsync(id, QualityIssueKind.MissingEmail);   // twice is fine
        var hidden = await service.AnalyzeAsync();
        Assert.Equal(100, hidden.Score);
        Assert.Empty(hidden.Issues);
        Assert.Equal(1, hidden.IgnoredCount);
        Assert.Equal(0, hidden.Counts[QualityIssueKind.MissingEmail]);
        Assert.Equal([(id, QualityIssueKind.MissingEmail)], await service.ListIgnoredAsync());

        var withIgnored = await service.AnalyzeAsync(includeIgnored: true);
        var issue = Assert.Single(withIgnored.Issues);
        Assert.True(issue.Ignored);
        Assert.Equal(100, withIgnored.Score);   // ignored never counts

        Assert.True(await service.UnignoreAsync(id, QualityIssueKind.MissingEmail));
        Assert.False(await service.UnignoreAsync(id, QualityIssueKind.MissingEmail));
        Assert.Equal(50, (await service.AnalyzeAsync()).Score);
    }

    [Fact]
    public async Task Ignore_is_per_contact_and_kind()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var a = Complete("A"); a.Emails.Clear(); a.Phones.Clear();
        var b = Complete("B"); b.Emails.Clear();
        var idA = await env.Contacts.CreateAsync(a);
        var idB = await env.Contacts.CreateAsync(b);
        await service.IgnoreAsync(idA, QualityIssueKind.MissingEmail);
        var report = await service.AnalyzeAsync();
        Assert.DoesNotContain(report.Issues, i => i.ContactId == idA && i.Kind == QualityIssueKind.MissingEmail);
        Assert.Contains(report.Issues, i => i.ContactId == idA && i.Kind == QualityIssueKind.MissingPhone);
        Assert.Contains(report.Issues, i => i.ContactId == idB && i.Kind == QualityIssueKind.MissingEmail);
    }

    [Fact]
    public async Task Ignore_of_an_unknown_or_deleted_contact_is_refused()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var ex = await Assert.ThrowsAsync<RegardValidationException>(() => service.IgnoreAsync(999, QualityIssueKind.MissingEmail));
        Assert.True(ex.NotFound);
    }

    [Fact]
    public async Task Ignored_rows_disappear_when_the_contact_is_purged()
    {
        using var env = new TestEnv();
        var service = new DataQualityService(env.Db, env.Time);
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Weg" });
        await service.IgnoreAsync(id, QualityIssueKind.NoStatus);
        await env.Contacts.DeleteAsync(id);
        await env.Contacts.PurgeAsync(id);
        Assert.Empty(await service.ListIgnoredAsync());
    }

    [Fact]
    public async Task Existing_database_migrates_to_the_ignore_table()
    {
        using var env = new TestEnv();
        await using var conn = await env.Db.OpenConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='quality_ignore'";
        Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
    }
}
