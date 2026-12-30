using System;

namespace WhereIsMyHead.Telemetry;

internal readonly record struct AutoTrimState(
    DateTime? ConditionStartedUtc,
    bool HasFired)
{
    public static AutoTrimState Empty => new(null, false);
}

/// <summary>
/// Pure one-shot auto-trim policy (opt-in, default OFF).
/// Fires at most ONCE after 60s of continuous <c>isMinimized &amp;&amp; isWorld3DSuppressed</c>,
/// and resets its latch only after restoring or un-minimizing.
/// </summary>
internal sealed class AutoTrimPolicy
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(60);

    private readonly TimeSpan delay;
    private AutoTrimState state = AutoTrimState.Empty;

    public AutoTrimPolicy(TimeSpan? delay = null)
    {
        this.delay = delay is { } d && d > TimeSpan.Zero ? d : DefaultDelay;
    }

    public AutoTrimState State => this.state;

    public (bool ShouldTrim, AutoTrimState NextState) Evaluate(
        bool enabled,
        bool isMinimized,
        bool isWorld3DSuppressed,
        DateTime utcNow)
    {
        var result = Evaluate(in this.state, enabled, isMinimized, isWorld3DSuppressed, utcNow, this.delay);
        this.state = result.NextState;
        return result;
    }

    public void Reset() => this.state = AutoTrimState.Empty;

    public static (bool ShouldTrim, AutoTrimState NextState) Evaluate(
        in AutoTrimState current,
        bool enabled,
        bool isMinimized,
        bool isWorld3DSuppressed,
        DateTime utcNow,
        TimeSpan? delay = null)
    {
        if (!enabled || !isMinimized || !isWorld3DSuppressed)
            return (false, AutoTrimState.Empty);

        if (current.HasFired)
            return (false, current);

        if (current.ConditionStartedUtc is null || utcNow < current.ConditionStartedUtc.Value)
            return (false, new AutoTrimState(utcNow, HasFired: false));

        var effectiveDelay = delay is { } d && d > TimeSpan.Zero ? d : DefaultDelay;
        if ((utcNow - current.ConditionStartedUtc.Value) >= effectiveDelay)
            return (true, new AutoTrimState(current.ConditionStartedUtc, HasFired: true));

        return (false, current);
    }
}
