namespace Regard.Core.Tests;

public class DateInputTests
{
    // Monday 2026-06-15 14:20 local (+02:00)
    private static readonly TestTime Clock = new(new DateTimeOffset(2026, 6, 15, 14, 20, 0, TimeSpan.FromHours(2)));

    private static (DateTimeOffset Value, bool HasTime) Parse(string text)
    {
        Assert.True(DateInput.TryParse(text, Clock, out var value, out var hasTime), $"'{text}' should parse");
        return (value, hasTime);
    }

    [Theory]
    [InlineData("31.01.2026", 2026, 1, 31)]
    [InlineData("31.01.26", 2026, 1, 31)]
    [InlineData("1.2.26", 2026, 2, 1)]
    [InlineData("2026-01-31", 2026, 1, 31)]
    [InlineData("  24.12.2026  ", 2026, 12, 24)]
    public void A_day_without_time_is_midnight_of_that_day(string text, int y, int m, int d)
    {
        var (value, hasTime) = Parse(text);
        Assert.False(hasTime);
        Assert.Equal(new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.FromHours(2)), value);
    }

    [Theory]
    [InlineData("31.01.2026 14:30", 14, 30)]
    [InlineData("31.01.26 9:05", 9, 5)]
    [InlineData("2026-01-31 14:30", 14, 30)]
    [InlineData("2026-01-31T14:30", 14, 30)]
    [InlineData("2026-01-31T14:30:00", 14, 30)]
    public void Time_is_optional_after_a_space_or_a_T(string text, int h, int min)
    {
        var (value, hasTime) = Parse(text);
        Assert.True(hasTime);
        Assert.Equal(new DateTimeOffset(2026, 1, 31, h, min, 0, TimeSpan.FromHours(2)), value);
    }

    [Theory]
    [InlineData("heute", 15)]
    [InlineData("HEUTE", 15)]
    [InlineData("today", 15)]
    [InlineData("morgen", 16)]
    [InlineData("tomorrow", 16)]
    [InlineData("übermorgen", 17)]
    public void Words_mean_a_day_relative_to_the_clock(string text, int day)
    {
        var (value, hasTime) = Parse(text);
        Assert.False(hasTime);
        Assert.Equal(new DateTimeOffset(2026, 6, day, 0, 0, 0, TimeSpan.FromHours(2)), value);
    }

    [Fact]
    public void A_word_may_carry_a_time_and_now_is_the_clock()
    {
        var (value, hasTime) = Parse("morgen 14:30");
        Assert.True(hasTime);
        Assert.Equal(new DateTimeOffset(2026, 6, 16, 14, 30, 0, TimeSpan.FromHours(2)), value);
        Assert.Equal(Clock.GetLocalNow(), Parse("jetzt").Value);
        Assert.Equal(Clock.GetLocalNow(), Parse("now").Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("gestern")]
    [InlineData("32.01.2026")]
    [InlineData("31.02.2026")]
    [InlineData("2026-13-01")]
    [InlineData("31.01.2026 25:00")]
    [InlineData("31.01.2026 14:30Z")]
    [InlineData("2026-01-31T14:30+01:00")]
    [InlineData("31/01/2026")]
    [InlineData("01.2026")]
    public void Anything_else_is_not_a_date(string text)
    {
        Assert.False(DateInput.TryParse(text, Clock, out _, out _));
    }

    [Fact]
    public void The_offset_follows_the_clocks_time_zone()
    {
        var winter = new TestTime(new DateTimeOffset(2026, 1, 10, 9, 0, 0, TimeSpan.FromHours(1)));
        Assert.True(DateInput.TryParse("24.12.26 10:00", winter, out var v, out _));
        Assert.Equal(TimeSpan.FromHours(1), v.Offset);
    }
}
