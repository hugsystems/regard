using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

public enum CalendarViewMode { Day, Week, Month }

/// <param name="HolidayName">The public holiday of the chosen state on this day ("Fronleichnam"), else null.</param>
public sealed record CalendarDay(DateTime Date, bool InPeriod, bool IsToday, IReadOnlyList<ActivityRow> Items, string? HolidayName = null)
{
    public bool IsWeekend => Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    public bool IsHoliday => HolidayName != null;

    /// <summary>Weekends and holidays get the subtle "not a working day" background.</summary>
    public bool IsOffDay => IsWeekend || IsHoliday;

    /// <summary>All-day items and items spanning several days (shown in the all-day row of the week and day view).</summary>
    public IReadOnlyList<ActivityRow> BannerItems => Items.Where(i => i.AllDay || i.LastDay > i.Start.Date).ToList();

    /// <summary>Items that start and end on this day (shown in the time grid).</summary>
    public IReadOnlyList<ActivityRow> TimedItems => Items.Where(i => !i.AllDay && i.LastDay <= i.Start.Date).ToList();
}

/// <summary>An item positioned in the time grid of a day: minutes from the top of the grid and overlap column.</summary>
public sealed record PlacedItem(ActivityRow Row, double TopMinutes, double HeightMinutes, int Column, int Columns);

/// <summary>Layout of timed items in the day column of the week and day view (visible hours, overlapping items side by side).</summary>
public static class TimeGridLayout
{
    public const int FirstHour = 6;
    public const int LastHour = 20;
    /// <summary>Even a 5-minute item is laid out as 40 minutes: tall enough for a two-line title, and neighbours do not overlap it.</summary>
    public const double MinHeightMinutes = 40;

    /// <summary>
    /// The first hour the grid is scrolled to when a day or week view opens: one hour before now when today is in the view and now is inside
    /// the grid, else 07:00 (the working day, not the empty early hours).
    /// </summary>
    public static int FirstVisibleHour(bool todayInView, DateTime now) =>
        todayInView && now.Hour >= FirstHour && now.Hour < LastHour ? Math.Max(FirstHour, now.Hour - 1) : 7;

    public static List<PlacedItem> Place(IEnumerable<ActivityRow> timed, int firstHour = FirstHour, int lastHour = LastHour)
    {
        var gridStart = firstHour * 60.0;
        var gridEnd = lastHour * 60.0;
        var entries = timed.Select(r =>
        {
            var start = r.Start.TimeOfDay.TotalMinutes;
            var end = r.End is { } e && e > r.Start ? e.TimeOfDay.TotalMinutes : start + 60;
            if (end <= start) end = start + 30;
            // Clamp into the visible hours; items completely outside stick to the nearest edge.
            var top = Math.Clamp(start, gridStart, gridEnd - MinHeightMinutes);
            var bottom = Math.Clamp(Math.Max(end, top + MinHeightMinutes), top + MinHeightMinutes, gridEnd);
            return (Row: r, Top: top - gridStart, Bottom: bottom - gridStart);
        }).OrderBy(x => x.Top).ThenBy(x => x.Bottom).ToList();

        var result = new List<PlacedItem>();
        var cluster = new List<(ActivityRow Row, double Top, double Bottom, int Column)>();
        var clusterEnd = double.MinValue;

        void Flush()
        {
            if (cluster.Count == 0) return;
            var columns = cluster.Max(c => c.Column) + 1;
            result.AddRange(cluster.Select(c => new PlacedItem(c.Row, c.Top, c.Bottom - c.Top, c.Column, columns)));
            cluster.Clear();
        }

        foreach (var e in entries)
        {
            if (e.Top >= clusterEnd) { Flush(); clusterEnd = double.MinValue; }
            var column = 0;
            while (cluster.Any(c => c.Column == column && c.Bottom > e.Top)) column++;
            cluster.Add((e.Row, e.Top, e.Bottom, column));
            clusterEnd = Math.Max(clusterEnd, e.Bottom);
        }
        Flush();
        return result;
    }
}

/// <summary>Date arithmetic of the calendar views (weeks start on Monday).</summary>
public static class CalendarMath
{
    public static DateTime StartOfWeek(DateTime d)
    {
        var diff = ((int)d.DayOfWeek + 6) % 7;   // Monday = 0
        return d.Date.AddDays(-diff);
    }

    /// <summary>First day shown and number of days: the day, the week, or the full weeks that cover the month.</summary>
    public static (DateTime Start, int Days) Range(CalendarViewMode mode, DateTime anchor)
    {
        switch (mode)
        {
            case CalendarViewMode.Day: return (anchor.Date, 1);
            case CalendarViewMode.Week: return (StartOfWeek(anchor), 7);
            default:
                var first = new DateTime(anchor.Year, anchor.Month, 1);
                var start = StartOfWeek(first);
                var last = first.AddMonths(1).AddDays(-1);
                var weeks = (StartOfWeek(last) - start).Days / 7 + 1;
                return (start, weeks * 7);
        }
    }

    public static DateTime Shift(CalendarViewMode mode, DateTime anchor, int direction) => mode switch
    {
        CalendarViewMode.Day => anchor.AddDays(direction),
        CalendarViewMode.Week => anchor.AddDays(7 * direction),
        _ => new DateTime(anchor.Year, anchor.Month, 1).AddMonths(direction),
    };

    public static string Title(CalendarViewMode mode, DateTime anchor)
    {
        var c = L10n.Culture;
        switch (mode)
        {
            case CalendarViewMode.Day: return anchor.ToString("D", c);
            case CalendarViewMode.Week:
                var start = StartOfWeek(anchor);
                var end = start.AddDays(6);
                var week = ISOWeek.GetWeekOfYear(anchor);
                return L10n.Format("Calendar.WeekTitle", week, L10n.DayMonthShort(start), L10n.DayMonthShort(end, withYear: true));
            default: return anchor.ToString("Y", c);
        }
    }
}

public sealed partial class CalendarViewModel : ObservableObject
{
    private readonly ActivityService _activities;
    private readonly ContactFileService _lookup;
    private readonly TimeProvider _time;
    private int _version;

    private readonly HolidayService? _holidays;

    public CalendarViewModel(ActivityService activities, ContactFileService lookup, TimeProvider? time = null, HolidayService? holidays = null)
    {
        _activities = activities;
        _lookup = lookup;
        _holidays = holidays;
        _time = time ?? TimeProvider.System;
        _anchor = Today;
        _title = CalendarMath.Title(CalendarViewMode.Month, _anchor);
    }

    private DateTime Today => _time.GetLocalNow().Date;

    [ObservableProperty] private CalendarViewMode _mode = CalendarViewMode.Month;
    [ObservableProperty] private DateTime _anchor;
    [ObservableProperty] private string _title;
    [ObservableProperty] private IReadOnlyList<CalendarDay> _days = [];

    public Task InitializeAsync() => ReloadAsync();
    public Task ShowTodayAsync() { Anchor = Today; return ReloadAsync(); }
    public Task PreviousAsync() { Anchor = CalendarMath.Shift(Mode, Anchor, -1); return ReloadAsync(); }
    public Task NextAsync() { Anchor = CalendarMath.Shift(Mode, Anchor, 1); return ReloadAsync(); }
    public Task SetModeAsync(CalendarViewMode mode) { Mode = mode; return ReloadAsync(); }

    /// <summary>Shows one day (a click on "+n weitere" or a day number).</summary>
    public Task ShowDayAsync(DateTime day)
    {
        Anchor = day.Date;
        Mode = CalendarViewMode.Day;
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var version = ++_version;
        var (start, count) = CalendarMath.Range(Mode, Anchor);
        var tz = _time.LocalTimeZone;
        DateTimeOffset At(DateTime d) => new(d, tz.GetUtcOffset(d));

        var found = await _activities.GetRangeAsync(At(start), At(start.AddDays(count)));
        var rows = await ActivityRow.BuildAsync(found, _lookup);
        var region = _holidays is null ? HolidayService.DefaultRegion : await _holidays.GetRegionAsync();
        var holidays = HolidayService.Between(start, start.AddDays(count - 1), region).ToDictionary(h => h.Date, h => h.Name);
        if (version != _version) return;   // a newer reload was started meanwhile

        var today = Today;
        var mode = Mode;
        var anchor = Anchor;
        var days = new List<CalendarDay>(count);
        for (var i = 0; i < count; i++)
        {
            var date = start.AddDays(i);
            var inPeriod = mode != CalendarViewMode.Month || (date.Month == anchor.Month && date.Year == anchor.Year);
            var items = rows.Where(r => r.CoversDay(date))
                .OrderByDescending(r => r.AllDay).ThenBy(r => r.Start).ThenBy(r => r.Id).ToList();
            days.Add(new CalendarDay(date, inPeriod, date == today, items, holidays.TryGetValue(date, out var holiday) ? holiday : null));
        }
        Days = days;
        Title = CalendarMath.Title(mode, anchor);
    }
}
