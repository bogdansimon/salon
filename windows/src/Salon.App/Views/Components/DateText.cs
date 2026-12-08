using System.Globalization;

namespace Salon.App.Views.Components;

/// <summary>Dates as the card and windows show them (Swift's DateText), in local time.</summary>
public static class DateText
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>"8 November" (today), "Hung 7 November", "Hung 7 November 2025" (an earlier year).</summary>
    public static string Hung(DateTimeOffset date, DateTimeOffset? now = null)
    {
        var local = date.ToLocalTime();
        var today = (now ?? DateTimeOffset.Now).ToLocalTime();
        var day = DayMonth(local, today);
        return local.Date == today.Date ? day : "Hung " + day;
    }

    /// <summary>"Saved on 7 November".</summary>
    public static string Kept(DateTimeOffset date, DateTimeOffset? now = null) =>
        "Saved on " + DayMonth(date.ToLocalTime(), (now ?? DateTimeOffset.Now).ToLocalTime());

    /// <summary>"today, 09:00", "tomorrow, 09:00" or "Wednesday 2 December, 09:00".</summary>
    public static string NextChange(DateTimeOffset date, DateTimeOffset? now = null)
    {
        var local = date.ToLocalTime();
        var today = (now ?? DateTimeOffset.Now).ToLocalTime().Date;
        var time = local.ToString("t", Culture);
        if (local.Date == today) return $"today, {time}";
        if (local.Date == today.AddDays(1)) return $"tomorrow, {time}";
        return local.ToString("dddd d MMMM", Culture) + ", " + time;
    }

    /// <summary>"November 2026": a month heading in the Collection.</summary>
    public static string Month(DateTimeOffset date) => date.ToLocalTime().ToString("MMMM yyyy", Culture);

    /// <summary>"18 March 2026".</summary>
    public static string Long(DateTimeOffset date) => date.ToLocalTime().ToString("d MMMM yyyy", Culture);

    /// <summary>The year only when it isn't this year's.</summary>
    private static string DayMonth(DateTimeOffset date, DateTimeOffset now) =>
        date.ToString(date.Year == now.Year ? "d MMMM" : "d MMMM yyyy", Culture);
}
