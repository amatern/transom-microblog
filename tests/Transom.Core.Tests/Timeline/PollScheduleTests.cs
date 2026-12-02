using Transom.Core.Timeline;

namespace Transom.Core.Tests.Timeline;

public class PollScheduleTests
{
    [Fact]
    public void Default_IsTwoMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), new PollSchedule().NextDelay);
    }

    // Review Focus #8: SPEC §6.4, never faster than 60 s whatever a caller asks for.
    [Fact]
    public void Interval_IsClampedToSixtySeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), new PollSchedule(TimeSpan.FromSeconds(5)).NextDelay);
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(2, 8)]
    [InlineData(3, 16)]
    [InlineData(4, 30)]
    [InlineData(20, 30)]
    public void Failures_BackOffExponentially_UpToThirtyMinutes(int failures, int expectedMinutes)
    {
        var schedule = new PollSchedule();
        for (var i = 0; i < failures; i++)
        {
            schedule.RecordFailure(retryAfter: null);
        }

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), schedule.NextDelay);
    }

    [Fact]
    public void Success_ResetsTheBackOff()
    {
        var schedule = new PollSchedule();
        schedule.RecordFailure(null);
        schedule.RecordFailure(null);

        schedule.RecordSuccess();

        Assert.Equal(TimeSpan.FromMinutes(2), schedule.NextDelay);
    }

    [Fact]
    public void RetryAfter_LongerThanTheBackOff_Wins_EvenPastTheCap()
    {
        var schedule = new PollSchedule();

        schedule.RecordFailure(TimeSpan.FromMinutes(45));

        Assert.Equal(TimeSpan.FromMinutes(45), schedule.NextDelay);
    }

    [Fact]
    public void RetryAfter_ShorterThanTheBackOff_DoesNotShortenIt()
    {
        var schedule = new PollSchedule();

        schedule.RecordFailure(TimeSpan.FromSeconds(10));

        Assert.Equal(TimeSpan.FromMinutes(4), schedule.NextDelay);
    }

    [Fact]
    public void IntervalLongerThanTheCap_IsNeverShortenedByBackOff()
    {
        var schedule = new PollSchedule(TimeSpan.FromHours(1));

        schedule.RecordFailure(null);

        Assert.Equal(TimeSpan.FromHours(1), schedule.NextDelay);
    }
}