using Salon.Core.Scheduling;
using Salon.Core.Storage;

namespace Salon.Core.Tests.Scheduling;

/// <summary>Port of <c>ScheduleTests</c> in <c>CoreLogicTests.swift</c> (Europe/Amsterdam, November 2026).</summary>
public class ScheduleTests
{
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute = 0)
    {
        var wall = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(wall, Amsterdam.GetUtcOffset(wall));
    }

    private static DateTimeOffset Date(int day, int hour, int minute = 0) => Local(2026, 11, day, hour, minute);

    private static ChangeSchedule Schedule(ChangeFrequency frequency = ChangeFrequency.Daily, int hour = 9, int minute = 0) =>
        new(frequency, new TimeOfDay(hour, minute), Amsterdam);

    [Fact]
    public void DueWhenNeverChanged() => Assert.True(Schedule().IsChangeDue(null, Date(8, 8)));

    [Fact]
    public void NotDueBeforeTodaysTimeIfChangedYesterdayAfterTime() =>
        Assert.False(Schedule().IsChangeDue(Date(7, 9, 5), Date(8, 8, 59)));

    [Fact]
    public void DueAfterTodaysTime() => Assert.True(Schedule().IsChangeDue(Date(7, 9, 5), Date(8, 9, 0)));

    [Fact]
    public void MissedDaysAfterSleepAreDue() => Assert.True(Schedule().IsChangeDue(Date(4, 9), Date(8, 7)));

    [Fact]
    public void ChangeByHandRestartsTheCount()
    {
        // Next pressed at 08:00, before the 09:00 change: the next one is tomorrow.
        Assert.Equal(Date(9, 9), Schedule().DueDate(Date(8, 8)));
        Assert.Equal(Date(18, 9), Schedule(ChangeFrequency.Weekly).DueDate(Date(11, 15)));
    }

    [Fact]
    public void Frequencies()
    {
        Assert.Equal(Date(10, 9, 30), Schedule(ChangeFrequency.EveryTwoDays, 9, 30).DueDate(Date(8, 9, 30)));
        Assert.Equal(Date(9, 9), Schedule(ChangeFrequency.Weekly).DueDate(Date(2, 9)));
        Assert.Equal(Local(2026, 12, 8, 9), Schedule(ChangeFrequency.Monthly).DueDate(Date(8, 9)));
    }

    [Fact]
    public void MonthlyFromTheLastDayOfAMonth() =>
        Assert.Equal(Local(2027, 2, 28, 9), Schedule(ChangeFrequency.Monthly).DueDate(Local(2027, 1, 31, 9)));

    [Fact]
    public void PausedIsNeverDue()
    {
        Assert.Null(Schedule(ChangeFrequency.Never).DueDate(Date(1, 9)));
        Assert.False(Schedule(ChangeFrequency.Never).IsChangeDue(Date(1, 9), Date(30, 9)));
    }

    [Fact]
    public void NotBeforeHoldsBackAnOverdueChange()
    {
        // Resumed at 15:00 on the 8th after a long pause: wait for 09:00 on the 9th.
        var s = Schedule();
        Assert.False(s.IsChangeDue(Date(1, 9), Date(8, 18), notBefore: Date(9, 9)));
        Assert.True(s.IsChangeDue(Date(1, 9), Date(9, 9), notBefore: Date(9, 9)));
    }

    [Fact]
    public void NextTime()
    {
        Assert.Equal(Date(8, 9, 30), Schedule(ChangeFrequency.Daily, 9, 30).NextTime(Date(8, 8)));
        Assert.Equal(Date(9, 9, 30), Schedule(ChangeFrequency.Daily, 9, 30).NextTime(Date(8, 10)));
    }

    [Fact]
    public void Backoff()
    {
        Assert.Equal(TimeSpan.FromMinutes(15), RetryBackoff.Delay(1));
        Assert.Equal(TimeSpan.FromMinutes(30), RetryBackoff.Delay(2));
        Assert.Equal(TimeSpan.FromHours(2), RetryBackoff.Delay(4));
        Assert.Equal(TimeSpan.FromHours(4), RetryBackoff.Delay(10));
        Assert.Equal(TimeSpan.Zero, RetryBackoff.Delay(0));
    }

    // Beyond the Swift tests: Foundation's documented handling of DST edge times.

    [Fact]
    public void TimeInTheSpringForwardGapMovesToTheEndOfTheGap()
    {
        // Amsterdam skips 02:00–03:00 on 28 March 2027; date(bySettingHour:) with .nextTime gives 03:00 CEST.
        var due = Schedule(ChangeFrequency.Daily, 2, 30).DueDate(Local(2027, 3, 27, 12));
        Assert.Equal(new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.Zero), due);
    }

    [Fact]
    public void RepeatedTimeInTheAutumnTakesTheFirstOccurrence()
    {
        // 02:30 happens twice in Amsterdam on 25 October 2026; .first is 02:30 CEST (00:30 UTC).
        var due = Schedule(ChangeFrequency.Daily, 2, 30).DueDate(Local(2026, 10, 24, 12));
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), due);
    }

    [Fact]
    public void FrequencyTitles()
    {
        Assert.Equal("Every day", ChangeFrequency.Daily.Title());
        Assert.Equal("Every 2 days", ChangeFrequency.EveryTwoDays.Title());
        Assert.Equal("Never (paused)", ChangeFrequency.Never.Title());
        Assert.Equal("everyTwoDays", ChangeFrequency.EveryTwoDays.RawValue());
        Assert.Null(ChangeFrequencyExtensions.FromRawValue("Daily"));
    }

    [Fact]
    public void DefaultTimeZoneIsLocal() =>
        Assert.Same(TimeZoneInfo.Local, new ChangeSchedule(ChangeFrequency.Daily, new TimeOfDay(9, 0)).TimeZone);
}
