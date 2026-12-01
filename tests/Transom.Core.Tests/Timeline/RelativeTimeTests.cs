using System.Globalization;

using Transom.Core.Timeline;

namespace Transom.Core.Tests.Timeline;

public class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 27, 15, 0, 0, TimeSpan.FromHours(2));
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(0, "now")]
    [InlineData(59, "now")]
    [InlineData(60, "1m")]
    [InlineData(59 * 60, "59m")]
    [InlineData(60 * 60, "1h")]
    [InlineData(23 * 3600, "23h")]
    [InlineData(24 * 3600, "1d")]
    [InlineData(6 * 86400, "6d")]
    public void Short_Recent(int secondsAgo, string expected)
    {
        Assert.Equal(expected, RelativeTime.Short(Now.AddSeconds(-secondsAgo), Now, Culture));
    }

    [Fact]
    public void Short_OlderThanAWeek_ShowsMonthAndDay_InTheViewersOffset()
    {
        // 23:30 UTC on Sep 12 is already Sep 13 at UTC+2.
        var published = new DateTimeOffset(2026, 9, 12, 23, 30, 0, TimeSpan.Zero);

        Assert.Equal("Sep 13", RelativeTime.Short(published, Now, Culture));
    }

    [Fact]
    public void Short_PreviousYear_IncludesTheYear()
    {
        Assert.Equal("Sep 12, 2025", RelativeTime.Short(new DateTimeOffset(2025, 9, 12, 12, 0, 0, TimeSpan.FromHours(2)), Now, Culture));
    }

    [Fact]
    public void Short_FutureDate_FromClockSkew_IsNow()
    {
        Assert.Equal("now", RelativeTime.Short(Now.AddMinutes(3), Now, Culture));
    }

    [Fact]
    public void Missing_Date_IsEmpty_Everywhere()
    {
        Assert.Equal(string.Empty, RelativeTime.Short(null, Now, Culture));
        Assert.Equal(string.Empty, RelativeTime.Spoken(null, Now, Culture));
        Assert.Equal(string.Empty, RelativeTime.Absolute(null, Now, Culture));
    }

    [Theory]
    [InlineData(30, "just now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(5 * 60, "5 minutes ago")]
    [InlineData(3600, "1 hour ago")]
    [InlineData(3 * 3600, "3 hours ago")]
    [InlineData(86400, "1 day ago")]
    [InlineData(3 * 86400, "3 days ago")]
    public void Spoken_Recent(int secondsAgo, string expected)
    {
        Assert.Equal(expected, RelativeTime.Spoken(Now.AddSeconds(-secondsAgo), Now, Culture));
    }

    [Fact]
    public void Spoken_Older_UsesTheFullMonthName()
    {
        Assert.Equal("September 12", RelativeTime.Spoken(new DateTimeOffset(2026, 9, 12, 12, 0, 0, TimeSpan.FromHours(2)), Now, Culture));
    }

    [Fact]
    public void Absolute_UsesTheCulturesFullDateTimePattern_InTheViewersOffset()
    {
        var published = new DateTimeOffset(2026, 9, 27, 10, 5, 0, TimeSpan.Zero);

        Assert.Equal("Sunday, 27 September 2026 12:05", RelativeTime.Absolute(published, Now, Culture));
    }
}