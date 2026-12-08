using System.Text.Json.Serialization;
using Salon.Core.Storage;

namespace Salon.Core.Scheduling;

/// <summary>How often the wallpaper changes on its own (Settings › General › Changing).
/// Raw values: daily, everyTwoDays, weekly, monthly, never.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeFrequency>))]
public enum ChangeFrequency
{
    [JsonStringEnumMemberName("daily")] Daily,
    [JsonStringEnumMemberName("everyTwoDays")] EveryTwoDays,
    [JsonStringEnumMemberName("weekly")] Weekly,
    [JsonStringEnumMemberName("monthly")] Monthly,
    [JsonStringEnumMemberName("never")] Never,
}

public static class ChangeFrequencyExtensions
{
    public static string Title(this ChangeFrequency frequency) => frequency switch
    {
        ChangeFrequency.Daily => "Every day",
        ChangeFrequency.EveryTwoDays => "Every 2 days",
        ChangeFrequency.Weekly => "Every week",
        ChangeFrequency.Monthly => "Every month",
        ChangeFrequency.Never => "Never (paused)",
        _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
    };

    /// <summary>The Swift raw value ("daily", "everyTwoDays", …).</summary>
    public static string RawValue(this ChangeFrequency frequency) => frequency switch
    {
        ChangeFrequency.Daily => "daily",
        ChangeFrequency.EveryTwoDays => "everyTwoDays",
        ChangeFrequency.Weekly => "weekly",
        ChangeFrequency.Monthly => "monthly",
        ChangeFrequency.Never => "never",
        _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
    };

    /// <summary>Exact (case-sensitive) raw value match, as Swift's <c>RawRepresentable</c> decoding does.</summary>
    public static ChangeFrequency? FromRawValue(string? raw) => raw switch
    {
        "daily" => ChangeFrequency.Daily,
        "everyTwoDays" => ChangeFrequency.EveryTwoDays,
        "weekly" => ChangeFrequency.Weekly,
        "monthly" => ChangeFrequency.Monthly,
        "never" => ChangeFrequency.Never,
        _ => null,
    };
}

/// <summary>"A new work every N days (or months) at a set time", counted from the last change.
/// A change made by hand restarts the count. Port of <c>SalonCore/Scheduling/ChangeSchedule.swift</c>.</summary>
/// <remarks>
/// Foundation <c>Calendar</c> semantics in <see cref="TimeZone"/>: take the local calendar day of the last change,
/// add calendar days or a month (Jan 31 + 1 month = Feb 28/29), then set hour:minute:00 in local time.
/// A local time that falls in a spring-forward gap moves forward to the first instant after the gap
/// (Foundation's <c>date(bySettingHour:…)</c> uses <c>.nextTime</c>: 02:30 in a 02:00→03:00 gap becomes 03:00).
/// A local time that occurs twice (autumn fall-back) resolves to its first occurrence (<c>.first</c>).
/// </remarks>
public sealed record ChangeSchedule
{
    public ChangeFrequency Frequency { get; init; }
    public TimeOfDay Time { get; init; }
    public TimeZoneInfo TimeZone { get; init; }

    /// <param name="timeZone">The calendar's time zone; null means the system's local zone (Swift's <c>Calendar.current</c>).</param>
    public ChangeSchedule(ChangeFrequency frequency, TimeOfDay time, TimeZoneInfo? timeZone = null)
    {
        Frequency = frequency;
        Time = time;
        TimeZone = timeZone ?? TimeZoneInfo.Local;
    }

    /// <summary>When the next automatic change is due: null when paused, <see cref="DateTimeOffset.MinValue"/>
    /// (Swift's <c>.distantPast</c>) when nothing has ever been hung. <paramref name="notBefore"/> holds it back
    /// after a schedule edit.</summary>
    public DateTimeOffset? DueDate(DateTimeOffset? lastChange, DateTimeOffset? notBefore = null)
    {
        if (Frequency == ChangeFrequency.Never) return null;
        if (lastChange is not { } last) return DateTimeOffset.MinValue;
        var day = LocalDay(last);
        var nextDay = Frequency switch
        {
            ChangeFrequency.Daily => day.AddDays(1),
            ChangeFrequency.EveryTwoDays => day.AddDays(2),
            ChangeFrequency.Weekly => day.AddDays(7),
            // Jan 31 + 1 month = Feb 28/29.
            ChangeFrequency.Monthly => day.AddMonths(1),
            _ => day,
        };
        var due = ChangeInstant(nextDay);
        if (notBefore is not { } limit) return due;
        return due >= limit ? due : limit;
    }

    public bool IsChangeDue(DateTimeOffset? lastChange, DateTimeOffset now, DateTimeOffset? notBefore = null) =>
        DueDate(lastChange, notBefore) is { } due && due <= now;

    /// <summary>The next time-of-day instant strictly after <paramref name="now"/>, whatever the frequency.</summary>
    public DateTimeOffset NextTime(DateTimeOffset now)
    {
        var day = LocalDay(now);
        var today = ChangeInstant(day);
        return today > now ? today : ChangeInstant(day.AddDays(1));
    }

    /// <summary>The calendar day <paramref name="instant"/> falls on in <see cref="TimeZone"/>.</summary>
    private DateOnly LocalDay(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime);

    private DateTimeOffset ChangeInstant(DateOnly day) =>
        ResolveLocal(day.ToDateTime(new TimeOnly(Time.Hour, Time.Minute, 0)), TimeZone);

    /// <summary>A local wall-clock time as an instant, the way Foundation resolves it: a skipped time
    /// moves forward to the end of the gap, a repeated time takes its first occurrence.</summary>
    internal static DateTimeOffset ResolveLocal(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsAmbiguousTime(wall))
        {
            // The first occurrence has the larger offset (summer time, before the clocks go back).
            var offset = zone.GetAmbiguousTimeOffsets(wall).Max();
            return new DateTimeOffset(wall, offset);
        }
        if (zone.IsInvalidTime(wall))
        {
            // Walk forward to the first valid wall-clock minute: that is the instant the gap ends.
            var probe = new DateTime(wall.Year, wall.Month, wall.Day, wall.Hour, wall.Minute, 0, DateTimeKind.Unspecified);
            for (var i = 0; i < 48 * 60 && zone.IsInvalidTime(probe); i++) probe = probe.AddMinutes(1);
            return new DateTimeOffset(probe, zone.GetUtcOffset(probe));
        }
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }
}

/// <summary>Retry delays after failed fetches: 15 min, 30 min, 1 h, 2 h, then every 4 h.</summary>
public static class RetryBackoff
{
    public static readonly TimeSpan First = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(4);

    public static TimeSpan Delay(int failures)
    {
        if (failures <= 0) return TimeSpan.Zero;
        var seconds = Math.Min(First.TotalSeconds * Math.Pow(2, failures - 1), Maximum.TotalSeconds);
        return TimeSpan.FromSeconds(seconds);
    }
}
