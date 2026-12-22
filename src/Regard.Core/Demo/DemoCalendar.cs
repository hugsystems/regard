namespace Regard.Core.Demo;

/// <summary>Working days of the demo data: Monday to Friday without the public holidays of Baden-Württemberg.</summary>
public static class DemoCalendar
{
    /// <summary>Easter Sunday of <paramref name="year"/> (Gregorian calendar, anonymous algorithm).</summary>
    public static DateTime EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }

    /// <summary>Public holiday in Baden-Württemberg (incl. 24.12., 31.12. which count as non-working days here).</summary>
    public static bool IsPublicHoliday(DateTime date)
    {
        date = date.Date;
        switch (date.Month, date.Day)
        {
            case (1, 1) or (1, 6) or (5, 1) or (10, 3) or (11, 1) or (12, 24) or (12, 25) or (12, 26) or (12, 31):
                return true;
        }
        var easter = EasterSunday(date.Year);
        var offset = (date - easter).Days;
        // Karfreitag, Ostermontag, Christi Himmelfahrt, Pfingstmontag, Fronleichnam
        return offset is -2 or 1 or 39 or 50 or 60;
    }

    public static bool IsWorkingDay(DateTime date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsPublicHoliday(date);
}
