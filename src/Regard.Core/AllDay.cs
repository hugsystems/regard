namespace Regard.Core;

/// <summary>
/// The one rule for all-day activities: start = 00:00 local time of the first day, end = 00:00 local time of the day
/// after the last day (exclusive). Local midnights are built from the wall-clock date and the zone's offset on that day,
/// never by adding 24 hours, so days with a clock change (23 or 25 hours) are still exactly one calendar day.
/// </summary>
public static class AllDay
{
    /// <summary>00:00 local time of <paramref name="day"/> (offset of that day in <paramref name="zone"/>, default <see cref="TimeZoneInfo.Local"/>).</summary>
    public static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var wall = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }

    /// <summary>Start and exclusive end of an all-day item covering <paramref name="first"/> to <paramref name="last"/> (both included).</summary>
    /// <exception cref="RegardValidationException">The last day is before the first day.</exception>
    public static (DateTimeOffset Start, DateTimeOffset End) Range(DateOnly first, DateOnly last, TimeZoneInfo? zone = null)
    {
        if (last < first)
            throw RegardValidationException.Of("Activity.Error.End");
        return (Midnight(first, zone), Midnight(last.AddDays(1), zone));
    }

    /// <summary>The first calendar day of an item (wall clock of its stored offset).</summary>
    public static DateOnly FirstDay(DateTimeOffset start) => DateOnly.FromDateTime(start.DateTime);

    /// <summary>
    /// The last calendar day an item touches. An end at exactly 00:00 (after the start) belongs to the previous day, which
    /// is the exclusive all-day end; legacy rows ending at 23:59 give their own day. No end means the first day.
    /// </summary>
    public static DateOnly LastDay(DateTimeOffset start, DateTimeOffset? end)
    {
        var first = FirstDay(start);
        if (end is not { } e) return first;
        var day = DateOnly.FromDateTime(e.DateTime);
        if (e > start && e.DateTime.TimeOfDay == TimeSpan.Zero) day = day.AddDays(-1);
        return day < first ? first : day;
    }

    /// <summary>Start and exclusive end for an existing all-day item (any legacy shape) in the canonical form.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) Canonical(DateTimeOffset start, DateTimeOffset? end, TimeZoneInfo? zone = null) =>
        Range(FirstDay(start), LastDay(start, end), zone);
}
