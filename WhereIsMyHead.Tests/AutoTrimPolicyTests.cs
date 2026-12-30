using System;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class AutoTrimPolicyTests
{
    private static readonly DateTime T0 = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Evaluate_Disabled_NeverFiresAndResetsState()
    {
        var policy = new AutoTrimPolicy();
        Assert.False(policy.Evaluate(enabled: false, isMinimized: true, isWorld3DSuppressed: true, T0).ShouldTrim);
        Assert.False(policy.Evaluate(enabled: false, isMinimized: true, isWorld3DSuppressed: true, T0.AddMinutes(5)).ShouldTrim);
        Assert.Equal(AutoTrimState.Empty, policy.State);
    }

    [Fact]
    public void Evaluate_FiresOnceAfter60Seconds_AndDoesNotRepeat()
    {
        var policy = new AutoTrimPolicy();

        Assert.False(policy.Evaluate(true, true, true, T0).ShouldTrim);
        Assert.False(policy.Evaluate(true, true, true, T0.AddSeconds(59)).ShouldTrim);
        Assert.True(policy.Evaluate(true, true, true, T0.AddSeconds(60)).ShouldTrim);

        // Must NOT spam Trim() on subsequent ticks while still minimized and suppressed.
        Assert.False(policy.Evaluate(true, true, true, T0.AddSeconds(120)).ShouldTrim);
        Assert.False(policy.Evaluate(true, true, true, T0.AddMinutes(10)).ShouldTrim);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Evaluate_ResetsLatch_WhenRestoredOrUnminimized(bool isMinimizedAfter, bool isSuppressedAfter)
    {
        var policy = new AutoTrimPolicy();
        Assert.False(policy.Evaluate(true, true, true, T0).ShouldTrim);
        Assert.True(policy.Evaluate(true, true, true, T0.AddSeconds(60)).ShouldTrim);

        // Break condition -> resets latch.
        Assert.False(policy.Evaluate(true, isMinimizedAfter, isSuppressedAfter, T0.AddSeconds(65)).ShouldTrim);
        Assert.Equal(AutoTrimState.Empty, policy.State);

        // Re-entering condition starts a fresh 60s countdown.
        Assert.False(policy.Evaluate(true, true, true, T0.AddSeconds(70)).ShouldTrim);
        Assert.False(policy.Evaluate(true, true, true, T0.AddSeconds(129)).ShouldTrim);
        Assert.True(policy.Evaluate(true, true, true, T0.AddSeconds(130)).ShouldTrim);
    }

    [Fact]
    public void Evaluate_HandlesBackwardClockJumpSafely()
    {
        var policy = new AutoTrimPolicy();
        Assert.False(policy.Evaluate(true, true, true, T0.AddSeconds(10)).ShouldTrim);
        // Clock jumps backward to T0 -> restarts timer cleanly.
        var restarted = policy.Evaluate(true, true, true, T0);
        Assert.False(restarted.ShouldTrim);
        Assert.Equal(T0, restarted.NextState.ConditionStartedUtc);
        Assert.True(policy.Evaluate(true, true, true, T0.AddSeconds(60)).ShouldTrim);
    }
}
