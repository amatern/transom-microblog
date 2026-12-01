using System.Globalization;

namespace Transom.Core.Timeline;

/// <summary>Post timestamps for the timeline (SPEC.md §4.1: relative time, tooltip = absolute).
/// Dates are shown in the viewer's offset, taken from <c>now</c>. A missing date gives an empty
/// string; a future date (clock skew) counts as "now".</summary>
public static class RelativeTime
{
    /// <summary>Compact form for the item header: "now", "4m", "3h", "2d", "Sep 12", "Sep 12, 2025".</summary>
    public static string Short(DateTimeOffset? published, DateTimeOffset now, CultureInfo culture)
    {
        if (published is not { } value)
        {
            return string.Empty;
        }

        var age = now - value;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "now";
        }
        if (age < TimeSpan.FromHours(1))
        {
            return $"{(int)age.TotalMinutes}m";
        }
        if (age < TimeSpan.FromDays(1))
        {
            return $"{(int)age.TotalHours}h";
        }
        if (age < TimeSpan.FromDays(7))
        {
            return $"{(int)age.TotalDays}d";
        }

        var local = value.ToOffset(now.Offset);
        return local.ToString(local.Year == now.Year ? "MMM d" : "MMM d, yyyy", culture);
    }

    /// <summary>Spoken form for accessible names: "just now", "4 minutes ago", "September 12".</summary>
    public static string Spoken(DateTimeOffset? published, DateTimeOffset now, CultureInfo culture)
    {
        if (published is not { } value)
        {
            return string.Empty;
        }

        var age = now - value;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }
        if (age < TimeSpan.FromHours(1))
        {
            return Ago((int)age.TotalMinutes, "minute");
        }
        if (age < TimeSpan.FromDays(1))
        {
            return Ago((int)age.TotalHours, "hour");
        }
        if (age < TimeSpan.FromDays(7))
        {
            return Ago((int)age.TotalDays, "day");
        }

        var local = value.ToOffset(now.Offset);
        return local.ToString(local.Year == now.Year ? "MMMM d" : "MMMM d, yyyy", culture);
    }

    /// <summary>Full date and time for the tooltip, in the culture's long pattern.</summary>
    public static string Absolute(DateTimeOffset? published, DateTimeOffset now, CultureInfo culture)
        => published is { } value ? value.ToOffset(now.Offset).ToString("f", culture) : string.Empty;

    private static string Ago(int count, string unit) => count == 1 ? $"1 {unit} ago" : $"{count} {unit}s ago";
}