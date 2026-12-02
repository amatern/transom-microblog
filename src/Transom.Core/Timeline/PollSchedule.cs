namespace Transom.Core.Timeline;

/// <summary>
/// When to poll next (SPEC.md §6.4): every <see cref="Interval"/> (default 2 min, never under 60 s);
/// after consecutive failures, double it each time up to <see cref="MaximumBackoff"/>, and never
/// sooner than the server's <c>Retry-After</c>. Any failure backs off, not just 429/5xx. Retrying
/// every 2 minutes against an offline network or a revoked token helps nobody.
/// </summary>
public sealed class PollSchedule
{
    private int _consecutiveFailures;
    private TimeSpan? _retryAfter;

    /// <summary>Creates a schedule; <paramref name="interval"/> is clamped to
    /// <see cref="MinimumInterval"/>.</summary>
    public PollSchedule(TimeSpan? interval = null)
    {
        var requested = interval ?? DefaultInterval;
        Interval = requested < MinimumInterval ? MinimumInterval : requested;
    }

    /// <summary>The floor SPEC.md §6.4 sets: 60 seconds.</summary>
    public static TimeSpan MinimumInterval { get; } = TimeSpan.FromSeconds(60);

    /// <summary>The default poll interval: 2 minutes (SPEC.md §4.1).</summary>
    public static TimeSpan DefaultInterval { get; } = TimeSpan.FromMinutes(2);

    /// <summary>The longest exponential back-off: 30 minutes.</summary>
    public static TimeSpan MaximumBackoff { get; } = TimeSpan.FromMinutes(30);

    /// <summary>The healthy poll interval.</summary>
    public TimeSpan Interval { get; }

    /// <summary>How long to wait before the next poll.</summary>
    public TimeSpan NextDelay
    {
        get
        {
            if (_consecutiveFailures == 0)
            {
                return Interval;
            }

            var factor = Math.Pow(2, Math.Min(_consecutiveFailures, 16));
            var backoff = TimeSpan.FromTicks((long)Math.Min(Interval.Ticks * factor, MaximumBackoff.Ticks));
            if (backoff < Interval)
            {
                backoff = Interval;
            }

            return _retryAfter is { } retryAfter && retryAfter > backoff ? retryAfter : backoff;
        }
    }

    /// <summary>Records a successful fetch; the next delay is back to <see cref="Interval"/>.</summary>
    public void RecordSuccess()
    {
        _consecutiveFailures = 0;
        _retryAfter = null;
    }

    /// <summary>Records a failed fetch and the server's <c>Retry-After</c>, if it sent one.</summary>
    public void RecordFailure(TimeSpan? retryAfter)
    {
        _consecutiveFailures++;
        _retryAfter = retryAfter;
    }
}