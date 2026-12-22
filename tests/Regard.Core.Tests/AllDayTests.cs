using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

public class AllDayTests
{
    private static TimeZoneInfo Berlin()
    {
        foreach (var id in new[] { "W. Europe Standard Time", "Europe/Berlin" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
        throw new InvalidOperationException("No Berlin time zone available on this machine.");
    }

    [Fact]
    public void Range_is_midnight_of_the_first_day_to_midnight_after_the_last_day()
    {
        var (s, e) = AllDay.Range(new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 12), Berlin());
        Assert.Equal(new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.FromHours(2)), s);
        Assert.Equal(new DateTimeOffset(2026, 6, 13, 0, 0, 0, TimeSpan.FromHours(2)), e);
        var (s1, e1) = AllDay.Range(new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 10), Berlin());
        Assert.Equal(TimeSpan.FromHours(24), e1 - s1);
    }

    [Fact]
    public void Range_with_last_day_before_first_day_is_a_validation_error()
    {
        var ex = Assert.Throws<RegardValidationException>(() => AllDay.Range(new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 9)));
        Assert.Equal("Activity.Error.End", ex.Key);
    }

    [Fact]
    public void Spring_forward_day_29_March_2026_is_one_calendar_day_of_23_hours()
    {
        var (s, e) = AllDay.Range(new DateOnly(2026, 3, 29), new DateOnly(2026, 3, 29), Berlin());
        Assert.Equal(TimeSpan.FromHours(1), s.Offset);
        Assert.Equal(TimeSpan.FromHours(2), e.Offset);          // the next midnight is already summer time
        Assert.Equal(TimeSpan.FromHours(23), e - s);
        Assert.Equal(new DateTime(2026, 3, 29), s.DateTime);
        Assert.Equal(new DateTime(2026, 3, 30), e.DateTime);    // wall clock: exactly the next day 00:00, not 01:00
    }

    [Fact]
    public void Fall_back_day_25_October_2026_is_one_calendar_day_of_25_hours()
    {
        var (s, e) = AllDay.Range(new DateOnly(2026, 10, 25), new DateOnly(2026, 10, 25), Berlin());
        Assert.Equal(TimeSpan.FromHours(2), s.Offset);
        Assert.Equal(TimeSpan.FromHours(1), e.Offset);
        Assert.Equal(TimeSpan.FromHours(25), e - s);
        Assert.Equal(new DateTime(2026, 10, 26), e.DateTime);   // not 23:00 of the same day
    }

    [Fact]
    public void Multi_day_range_across_the_clock_change_keeps_wall_clock_midnights()
    {
        var (s, e) = AllDay.Range(new DateOnly(2026, 3, 28), new DateOnly(2026, 3, 30), Berlin());
        Assert.Equal(new DateTime(2026, 3, 28), s.DateTime);
        Assert.Equal(new DateTime(2026, 3, 31), e.DateTime);
        Assert.Equal(TimeSpan.FromHours(3 * 24 - 1), e - s);
    }

    [Theory]
    [InlineData("2026-03-10T00:00:00+01:00", "2026-03-10T23:59:00+01:00", "2026-03-10")] // legacy shape
    [InlineData("2026-03-10T00:00:00+01:00", "2026-03-11T00:00:00+01:00", "2026-03-10")] // canonical shape
    [InlineData("2026-03-10T00:00:00+01:00", "2026-03-12T23:59:00+01:00", "2026-03-12")]
    [InlineData("2026-03-10T00:00:00+01:00", null, "2026-03-10")]
    [InlineData("2026-03-10T00:00:00+01:00", "2026-03-10T00:00:00+01:00", "2026-03-10")] // zero length = that one day
    [InlineData("2026-03-10T09:00:00+01:00", "2026-03-10T17:00:00+01:00", "2026-03-10")]
    public void LastDay_reads_canonical_and_legacy_all_day_shapes(string start, string? end, string expected)
    {
        var last = AllDay.LastDay(Iso.Parse(start), end == null ? null : Iso.Parse(end));
        Assert.Equal(DateOnly.Parse(expected), last);
    }

    [Fact]
    public async Task Service_stores_all_day_items_in_the_canonical_form_whatever_the_caller_passes()
    {
        using var env = new TestEnv();
        var legacy = new Activity
        {
            Subject = "Messe", AllDay = true, Type = ActivityTypes.Meeting,
            Start = new DateTimeOffset(2026, 6, 10, 9, 30, 0, TimeSpan.FromHours(2)),
            End = new DateTimeOffset(2026, 6, 11, 23, 59, 0, TimeSpan.FromHours(2)),
        };
        var id = await env.Activities.CreateAsync(legacy);

        var read = (await env.Activities.GetAsync(id))!;
        Assert.Equal(new DateTime(2026, 6, 10, 0, 0, 0), read.Start.DateTime);
        Assert.Equal(new DateTime(2026, 6, 12, 0, 0, 0), read.End!.Value.DateTime);

        var noEnd = new Activity { Subject = "Feiertag", AllDay = true, Type = ActivityTypes.Task, Start = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.FromHours(2)) };
        var id2 = await env.Activities.CreateAsync(noEnd);
        Assert.Equal(new DateTime(2026, 6, 11), (await env.Activities.GetAsync(id2))!.End!.Value.DateTime);
    }

    [Fact]
    public async Task Calendar_range_shows_an_all_day_item_only_on_its_own_days()
    {
        using var env = new TestEnv();
        var (s, e) = AllDay.Range(new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 10), env.Time.LocalTimeZone);
        await env.Activities.CreateAsync(new Activity { Subject = "Ganztag", AllDay = true, Type = ActivityTypes.Task, Start = s, End = e });

        DateTimeOffset Day(int d) => AllDay.Midnight(new DateOnly(2026, 6, d), env.Time.LocalTimeZone);
        Assert.Single(await env.Activities.GetRangeAsync(Day(10), Day(11)));
        Assert.Empty(await env.Activities.GetRangeAsync(Day(11), Day(12))); // exclusive end: not on the next day
        Assert.Empty(await env.Activities.GetRangeAsync(Day(9), Day(10)));
        Assert.Single(await env.Activities.GetRangeAsync(Day(9), Day(12)));
    }

    [Fact]
    public async Task Calendar_range_keeps_point_items_that_start_exactly_at_the_range_start()
    {
        using var env = new TestEnv();
        var at = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.FromHours(2));
        await env.Activities.CreateAsync(new Activity { Subject = "Punkt", Type = ActivityTypes.Call, Start = at });
        Assert.Single(await env.Activities.GetRangeAsync(at, at.AddDays(1)));
        Assert.Empty(await env.Activities.GetRangeAsync(at.AddMinutes(1), at.AddDays(1)));
    }

    [Fact]
    public void Migration_converts_existing_all_day_rows_and_leaves_other_rows_alone()
    {
        using var env = new TestEnv();
        var zone = TimeZoneInfo.Local;
        string Iso(DateOnly d) => Regard.Core.Data.Iso.Format(AllDay.Midnight(d, zone));

        // Put the database back into the shape of schema version 1 with legacy all-day rows.
        using (var conn = new SqliteConnection($"Data Source={env.Db.DatabasePath};Pooling=False"))
        {
            conn.Open();
            void Exec(string sql, params (string, object)[] args)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
                cmd.ExecuteNonQuery();
            }
            const string insert = "INSERT INTO activity(type,subject,start,\"end\",all_day,priority,created_at,updated_at) VALUES('Aufgabe',@s,@st,@en,@ad,'Normal','2026-01-01T00:00:00+01:00','2026-01-01T00:00:00+01:00')";
            Exec(insert, ("@s", "legacy single"), ("@st", Iso(new DateOnly(2026, 3, 10))), ("@en", "2026-03-10T23:59:00+01:00"), ("@ad", 1));
            Exec(insert, ("@s", "legacy multi"), ("@st", Iso(new DateOnly(2026, 3, 10))), ("@en", "2026-03-12T23:59:00+01:00"), ("@ad", 1));
            Exec(insert, ("@s", "already canonical"), ("@st", Iso(new DateOnly(2026, 3, 10))), ("@en", Iso(new DateOnly(2026, 3, 11))), ("@ad", 1));
            Exec(insert, ("@s", "timed ends 23:59"), ("@st", "2026-03-10T20:00:00+01:00"), ("@en", "2026-03-10T23:59:00+01:00"), ("@ad", 0));
            Exec("DROP TABLE meta; PRAGMA user_version = 1");
        }

        var db = RegardDatabase.Open(env.Dir); // migration 2
        var rows = new Dictionary<string, (string Start, string End)>();
        using (var conn = new SqliteConnection($"Data Source={db.DatabasePath};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT subject,start,\"end\" FROM activity";
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows[r.GetString(0)] = (r.GetString(1), r.GetString(2));
        }

        Assert.Equal((Iso(new DateOnly(2026, 3, 10)), Iso(new DateOnly(2026, 3, 11))), rows["legacy single"]);
        Assert.Equal((Iso(new DateOnly(2026, 3, 10)), Iso(new DateOnly(2026, 3, 13))), rows["legacy multi"]);
        Assert.Equal((Iso(new DateOnly(2026, 3, 10)), Iso(new DateOnly(2026, 3, 11))), rows["already canonical"]);
        Assert.Equal(("2026-03-10T20:00:00+01:00", "2026-03-10T23:59:00+01:00"), rows["timed ends 23:59"]);
        Assert.Equal((long)RegardDatabase.CurrentSchemaVersion, ScalarLong(db, "PRAGMA user_version"));
        Assert.Equal(1L, ScalarLong(db, "SELECT COUNT(*) FROM sqlite_master WHERE name='meta'"));
    }

    private static long ScalarLong(RegardDatabase db, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={db.DatabasePath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
