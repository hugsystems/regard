using System.Globalization;
using System.Text.RegularExpressions;

namespace Regard.Core.Tests;

/// <summary>Quality rules of the demo data: working days, plausible texts, history after contact creation, fictional names.</summary>
public class DemoQualityTests : IClassFixture<DemoFixture>
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // the demo data of these tests is German

    private readonly DemoFixture _f;
    public DemoQualityTests(DemoFixture f) => _f = f;

    private static DateTime Wall(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).DateTime;

    private static void AssertWorkingSlot(DateTime start, DateTime? end, string what)
    {
        Assert.True(DemoCalendar.IsWorkingDay(start), $"{what}: {start:yyyy-MM-dd ddd} is a weekend or holiday");
        var m = start.Hour * 60 + start.Minute;
        Assert.True(m >= 8 * 60 && m < 17 * 60, $"{what}: {start:HH:mm} outside 08:00–17:00");
        Assert.False(m >= 12 * 60 && m < 13 * 60, $"{what}: {start:HH:mm} in the lunch break");
        if (end is { } e)
        {
            var em = e.Hour * 60 + e.Minute;
            Assert.Equal(start.Date, e.Date);
            Assert.True(em <= 17 * 60, $"{what}: ends {e:HH:mm}");
            Assert.False(m < 12 * 60 && em > 12 * 60, $"{what}: {start:HH:mm}–{e:HH:mm} overlaps the lunch break");
        }
    }

    [Fact]
    public void Calendar_knows_the_baden_wuerttemberg_holidays()
    {
        Assert.Equal(new DateTime(2026, 4, 5), DemoCalendar.EasterSunday(2026));
        Assert.Equal(new DateTime(2027, 3, 28), DemoCalendar.EasterSunday(2027));
        foreach (var d in new[]
        {
            "2026-01-01", "2026-01-06", "2026-04-03" /* Karfreitag */, "2026-04-06" /* Ostermontag */, "2026-05-01", "2026-05-14" /* Himmelfahrt */,
            "2026-05-25" /* Pfingstmontag */, "2026-06-04" /* Fronleichnam */, "2026-10-03", "2026-11-01", "2026-12-24", "2026-12-25", "2026-12-26", "2026-12-31",
        })
            Assert.True(DemoCalendar.IsPublicHoliday(DateTime.Parse(d, CultureInfo.InvariantCulture)), d);
        Assert.True(DemoCalendar.IsWorkingDay(new DateTime(2026, 3, 2)));    // normal Monday
        Assert.False(DemoCalendar.IsWorkingDay(new DateTime(2026, 3, 7)));   // Saturday
        Assert.False(DemoCalendar.IsWorkingDay(new DateTime(2026, 3, 8)));   // Sunday
        Assert.True(DemoCalendar.IsWorkingDay(new DateTime(2026, 11, 2)));   // Monday after All Saints (a Sunday in 2026) is a normal day
    }

    [Fact]
    public async Task History_only_on_working_days_in_office_hours()
    {
        var rows = await _f.Column("SELECT occurred_at FROM history");
        Assert.True(rows.Count > 2000);
        foreach (var r in rows) AssertWorkingSlot(Wall(r!), null, "history");
    }

    [Fact]
    public async Task Activities_on_working_days_with_realistic_durations()
    {
        var rows = await _f.Column("SELECT type || '|' || start || '|' || \"end\" || '|' || all_day FROM activity");
        Assert.NotEmpty(rows);
        var allDay = 0;
        foreach (var r in rows)
        {
            var p = r!.Split('|');
            var start = Wall(p[1]);
            var end = Wall(p[2]);
            if (p[3] == "1")
            {
                allDay++;
                Assert.True(DemoCalendar.IsWorkingDay(start));
                Assert.Equal(TimeSpan.Zero, start.TimeOfDay);
                Assert.Equal(start.Date.AddDays(1), end);   // exclusive end at 00:00 of the next day
                continue;
            }
            AssertWorkingSlot(start, end, p[0]);
            var minutes = (end - start).TotalMinutes;
            if (p[0] == HistoryTypes.Call) Assert.InRange(minutes, 15, 30);
            else if (p[0] == HistoryTypes.Meeting) Assert.InRange(minutes, 60, 120);
        }
        Assert.True(allDay >= 1);
    }

    [Fact]
    public async Task History_is_never_older_than_the_contact()
    {
        var bad = await _f.Column("SELECT COUNT(*) FROM history h JOIN contact c ON c.id = h.contact_id WHERE substr(h.occurred_at,1,10) < substr(c.created_at,1,10)");
        Assert.Equal("0", bad.Single());
        var oldNotes = await _f.Column("SELECT COUNT(*) FROM note n JOIN contact c ON c.id = n.contact_id WHERE substr(n.created_at,1,10) < substr(c.created_at,1,10)");
        Assert.Equal("0", oldNotes.Single());
    }

    [Fact]
    public async Task Contacts_are_created_over_eight_years_on_working_days()
    {
        var created = (await _f.Column("SELECT created_at FROM contact")).Select(c => Wall(c!)).ToList();
        Assert.True(created.Min() < TestClock.Now.DateTime.AddYears(-6), "oldest contact should be 6+ years old");
        Assert.True(created.Min() > TestClock.Now.DateTime.AddYears(-9));
        Assert.True(created.Max() < TestClock.Now.DateTime.AddDays(-40));
        Assert.All(created, c => Assert.True(DemoCalendar.IsWorkingDay(c)));
    }

    [Fact]
    public async Task Activity_created_at_is_not_after_start_or_now()
    {
        var rows = await _f.Column("SELECT created_at || '|' || start FROM activity");
        var now = TestClock.Now.AddMinutes(1);
        foreach (var r in rows)
        {
            var p = r!.Split('|');
            var created = DateTimeOffset.Parse(p[0], CultureInfo.InvariantCulture);
            Assert.True(created <= DateTimeOffset.Parse(p[1], CultureInfo.InvariantCulture));
            Assert.True(created <= now);
        }
    }

    [Fact]
    public async Task Details_and_results_match_the_subject_group()
    {
        var rows = await _f.Column("SELECT type || '|' || subject || '|' || COALESCE(details, '<null>') FROM history");
        foreach (var r in rows)
        {
            var p = r!.Split('|', 3);
            var details = p[2] == "<null>" ? null : p[2];
            Assert.True(DemoContent.IsConsistent(p[0], p[1], details), $"{p[0]} / {p[1]} / {details}");
        }
        var activities = await _f.Column("SELECT type || '|' || subject || '|' || result FROM activity WHERE result IS NOT NULL");
        Assert.NotEmpty(activities);
        foreach (var r in activities)
        {
            var p = r!.Split('|', 3);
            Assert.True(DemoContent.IsConsistent(p[0], p[1], p[2]), $"{p[0]} / {p[1]} / {p[2]}");
        }
    }

    [Fact]
    public async Task Attachments_only_on_letters_mails_meetings_with_matching_subject()
    {
        var rows = await _f.Column("""
            SELECT a.owner_type || '|' || COALESCE(h.type, ac.type) || '|' || COALESCE(h.subject, ac.subject) || '|' || a.file_name
            FROM attachment a
            LEFT JOIN history h ON a.owner_type = 'history' AND h.id = a.owner_id
            LEFT JOIN activity ac ON a.owner_type = 'activity' AND ac.id = a.owner_id
            """);
        Assert.InRange(rows.Count, 25, 40);
        foreach (var r in rows)
        {
            var p = r!.Split('|');
            Assert.Contains(p[1], new[] { HistoryTypes.Letter, HistoryTypes.Email, HistoryTypes.Meeting });
            var number = Regex.Match(p[2], @"AN-(\d+)").Groups[1].Value;
            Assert.NotEqual("", number);
            if (p[2].Contains("Kalkulation")) Assert.Equal($"Kalkulation AN-{number}.xlsx", p[3]);
            else
            {
                Assert.Contains("Angebot", p[2]);
                Assert.Equal($"Angebot AN-{number}.pdf", p[3]);
            }
        }
    }

    [Fact]
    public async Task Every_contact_has_a_person_name_except_two_percent()
    {
        var total = await _f.Count("contact");
        var companyOnly = int.Parse((await _f.Column("SELECT COUNT(*) FROM contact WHERE last_name IS NULL OR last_name = ''")).Single()!);
        Assert.True(companyOnly <= total * 0.02, $"{companyOnly} of {total} contacts have no person name");
        var withoutCompany = await _f.Column("SELECT COUNT(*) FROM contact WHERE company IS NULL OR company = ''");
        Assert.Equal("0", withoutCompany.Single());
    }

    [Fact]
    public async Task Names_and_domains_are_clearly_fictional()
    {
        var emails = await _f.Column("SELECT address FROM email UNION ALL SELECT email FROM contact_person WHERE email IS NOT NULL");
        Assert.All(emails, e => Assert.Matches(@"@example\.(com|org)$", e!));
        var phones = await _f.Column("SELECT number FROM phone UNION ALL SELECT phone FROM contact_person WHERE phone IS NOT NULL");
        Assert.All(phones, p => Assert.Matches(@"^0\d{2,5} 555", p!));
        // Company names are built from invented stems; the only real-sounding one is the fixed example "Kessler Logistics GmbH" used by docs and tests.
        var companies = await _f.Column("SELECT company FROM contact WHERE company <> 'Kessler Logistics GmbH'");
        var realSurnames = new[] { "Hartmann", "Brenner", "Baumann", "Lindner", "Sommer", "Vogt", "Schmid", "Müller", "Bosch", "Trumpf" };
        Assert.All(companies, c => Assert.DoesNotContain(realSurnames, s => c!.StartsWith(s + " ")));
    }

    [Fact]
    public async Task Last_result_comes_from_the_latest_history_entry_with_details()
    {
        var rows = await _f.Column("""
            SELECT c.last_result || '|' || COALESCE((SELECT h.details FROM history h WHERE h.contact_id = c.id AND h.details IS NOT NULL
                                                     ORDER BY h.occurred_at DESC, h.id DESC LIMIT 1), '')
            FROM contact c WHERE c.last_result IS NOT NULL
            """);
        Assert.True(rows.Count > 300);
        Assert.All(rows, r => { var p = r!.Split('|'); Assert.Equal(p[0], p[1]); });
    }

    [Fact]
    public void Every_subject_template_is_consistent_with_its_own_details()
    {
        foreach (var type in HistoryTypes.All)
            foreach (var topic in DemoContent.ForType(type))
                foreach (var subject in topic.Subjects)
                    Assert.True(DemoContent.IsConsistent(type, subject.Replace("{n}", "AN-1001").Replace("{c}", "Arvenhof Consulting GmbH"), topic.Details[0]), subject);
    }
}
