using System;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class EffectMeasurerTests
{
    private static readonly DateTime T0 = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FullMeasurementCycle_SamplesOnSettlesSamplesOffAndRestoresPreviousPolicy()
    {
        var measurer = new EffectMeasurer();
        var previous = new RenderPolicy(Game2DUiEnabled: true, WorldSpaceUiEnabled: false, World3DEnabled: true);

        var start = measurer.Start(previous, T0);
        Assert.Equal(EffectMeasurePhase.SamplingOn, start.Phase);
        Assert.Equal(RenderPolicy.AllEnabled, start.RequestedPolicy);
        Assert.True(measurer.IsRunning);

        // SamplingOn: 10s (t = 1..9 collect samples, t = 10 transitions to Settling)
        for (var s = 1; s < 10; s++)
        {
            var tick = measurer.Tick(T0.AddSeconds(s), gpuPercent: 70 + s, fps: 55 + s, vramMb: 4000u + (uint)(s * 10), isLoggedIn: true, inCombat: false, dutyPopActive: false);
            Assert.Equal(EffectMeasurePhase.SamplingOn, tick.Phase);
            Assert.Equal(RenderPolicy.AllEnabled, tick.RequestedPolicy);
            Assert.Null(tick.Result);
        }

        var toSettling = measurer.Tick(T0.AddSeconds(10), gpuPercent: 99, fps: 10, vramMb: 9999u, isLoggedIn: true, inCombat: false, dutyPopActive: false);
        Assert.Equal(EffectMeasurePhase.Settling, toSettling.Phase);
        Assert.Equal(RenderPolicy.FromPreset(RenderPreset.Eco3D), toSettling.RequestedPolicy);

        // Settling: 5s (t = 11..14 stay Settling, t = 15 transitions to SamplingOff)
        for (var s = 11; s < 15; s++)
        {
            var tick = measurer.Tick(T0.AddSeconds(s), gpuPercent: 50, fps: 40, vramMb: 3500u, isLoggedIn: true, inCombat: false, dutyPopActive: false);
            Assert.Equal(EffectMeasurePhase.Settling, tick.Phase);
            Assert.Equal(RenderPolicy.FromPreset(RenderPreset.Eco3D), tick.RequestedPolicy);
        }

        var toSamplingOff = measurer.Tick(T0.AddSeconds(15), gpuPercent: 12, fps: 30, vramMb: 3000u, isLoggedIn: true, inCombat: false, dutyPopActive: false);
        Assert.Equal(EffectMeasurePhase.SamplingOff, toSamplingOff.Phase);
        Assert.Equal(RenderPolicy.FromPreset(RenderPreset.Eco3D), toSamplingOff.RequestedPolicy);

        // SamplingOff: 10s (t = 16..24 collect samples, t = 25 completes and restores previousPolicy)
        for (var s = 16; s < 25; s++)
        {
            var offset = s - 15;
            var tick = measurer.Tick(T0.AddSeconds(s), gpuPercent: 10 + offset, fps: 30, vramMb: 3100u + (uint)(offset * 10), isLoggedIn: true, inCombat: false, dutyPopActive: false);
            Assert.Equal(EffectMeasurePhase.SamplingOff, tick.Phase);
            Assert.Equal(RenderPolicy.FromPreset(RenderPreset.Eco3D), tick.RequestedPolicy);
        }

        var completed = measurer.Tick(T0.AddSeconds(25), gpuPercent: 1, fps: 1, vramMb: 1u, isLoggedIn: true, inCombat: false, dutyPopActive: false);
        Assert.Equal(EffectMeasurePhase.Completed, completed.Phase);
        Assert.Equal(previous, completed.RequestedPolicy);
        Assert.False(measurer.IsRunning);
        Assert.NotNull(completed.Result);

        var result = completed.Result!.Value;
        Assert.Null(result.AbortReason);
        Assert.Equal(9, result.OnSamples);
        Assert.Equal(9, result.OffSamples);
        Assert.Equal(75.0, result.OnGpuMedian);
        Assert.Equal(15.0, result.OffGpuMedian);
        Assert.Equal(60.0, result.OnFpsMedian);
        Assert.Equal(30.0, result.OffFpsMedian);
        Assert.Equal(4050u, result.OnVramMedianMb);
        Assert.Equal(3150u, result.OffVramMedianMb);
        Assert.Equal(T0.AddSeconds(25), result.CompletedAtUtc);

        // Subsequent ticks after completion do not re-emit RequestedPolicy.
        var after = measurer.Tick(T0.AddSeconds(26), 5, 30, 3000u, true, false, false);
        Assert.Equal(EffectMeasurePhase.Completed, after.Phase);
        Assert.Null(after.RequestedPolicy);
    }

    [Theory]
    [InlineData(false, false, false, "logged out")]
    [InlineData(true, true, false, "combat")]
    [InlineData(true, false, true, "duty ready")]
    public void Tick_AutoAbortsAndRestoresPreviousPolicy(bool isLoggedIn, bool inCombat, bool dutyPopActive, string expectedReasonFragment)
    {
        var measurer = new EffectMeasurer();
        var previous = RenderPolicy.FromPreset(RenderPreset.UiOnly);
        measurer.Start(previous, T0);
        measurer.Tick(T0.AddSeconds(1), 65.0, 60.0, 3500u, isLoggedIn: true, inCombat: false, dutyPopActive: false);

        var abort = measurer.Tick(T0.AddSeconds(2), 65.0, 60.0, 3500u, isLoggedIn, inCombat, dutyPopActive);

        Assert.Equal(EffectMeasurePhase.Cancelled, abort.Phase);
        Assert.Equal(previous, abort.RequestedPolicy);
        Assert.False(measurer.IsRunning);
        Assert.NotNull(abort.Result);
        Assert.Contains(expectedReasonFragment, abort.Result!.Value.AbortReason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, abort.Result.Value.OnSamples);
        Assert.Equal(0, abort.Result.Value.OffSamples);
    }

    [Fact]
    public void Cancel_RestoresPreviousPolicyAndPreservesReason()
    {
        var measurer = new EffectMeasurer();
        var previous = RenderPolicy.FromPreset(RenderPreset.Eco3D);
        measurer.Start(previous, T0);

        var cancelled = measurer.Cancel("User cancelled.", T0.AddSeconds(3));
        Assert.Equal(EffectMeasurePhase.Cancelled, cancelled.Phase);
        Assert.Equal(previous, cancelled.RequestedPolicy);
        Assert.Equal("User cancelled.", cancelled.Result!.Value.AbortReason);

        // Second cancel is a no-op with null RequestedPolicy.
        var second = measurer.Cancel("Again", T0.AddSeconds(4));
        Assert.Equal(EffectMeasurePhase.Cancelled, second.Phase);
        Assert.Null(second.RequestedPolicy);
    }

    [Fact]
    public void Reset_ReturnsToIdle()
    {
        var measurer = new EffectMeasurer();
        measurer.Start(RenderPolicy.AllEnabled, T0);
        measurer.Reset();

        Assert.Equal(EffectMeasurePhase.Idle, measurer.Phase);
        Assert.False(measurer.IsRunning);
        Assert.Null(measurer.LastResult);
        Assert.Null(measurer.PreviousPolicy);
    }

    [Fact]
    public void RemainingSeconds_TracksActivePhaseAndZeroWhenInactive()
    {
        var measurer = new EffectMeasurer();
        var idle = measurer.Tick(T0, null, 0, null, true, false, false);
        Assert.Equal(0.0, idle.RemainingSeconds);

        var start = measurer.Start(RenderPolicy.AllEnabled, T0);
        Assert.Equal(10.0, start.RemainingSeconds, precision: 3);

        var onMid = measurer.Tick(T0.AddSeconds(3.5), 70, 60, 4000u, true, false, false);
        Assert.Equal(EffectMeasurePhase.SamplingOn, onMid.Phase);
        Assert.Equal(6.5, onMid.RemainingSeconds, precision: 3);

        var toSettling = measurer.Tick(T0.AddSeconds(10), 70, 60, 4000u, true, false, false);
        Assert.Equal(EffectMeasurePhase.Settling, toSettling.Phase);
        Assert.Equal(5.0, toSettling.RemainingSeconds, precision: 3);

        var settlingMid = measurer.Tick(T0.AddSeconds(12), 40, 30, 3500u, true, false, false);
        Assert.Equal(3.0, settlingMid.RemainingSeconds, precision: 3);

        var toOff = measurer.Tick(T0.AddSeconds(15), 20, 30, 3200u, true, false, false);
        Assert.Equal(EffectMeasurePhase.SamplingOff, toOff.Phase);
        Assert.Equal(10.0, toOff.RemainingSeconds, precision: 3);

        var offMid = measurer.Tick(T0.AddSeconds(21), 15, 30, 3100u, true, false, false);
        Assert.Equal(4.0, offMid.RemainingSeconds, precision: 3);

        var completed = measurer.Tick(T0.AddSeconds(25), 15, 30, 3100u, true, false, false);
        Assert.Equal(EffectMeasurePhase.Completed, completed.Phase);
        Assert.Equal(0.0, completed.RemainingSeconds);

        // Cancelled also reports 0 remaining seconds.
        measurer.Start(RenderPolicy.AllEnabled, T0.AddSeconds(30));
        var cancelled = measurer.Cancel("User cancelled.", T0.AddSeconds(32));
        Assert.Equal(EffectMeasurePhase.Cancelled, cancelled.Phase);
        Assert.Equal(0.0, cancelled.RemainingSeconds);
    }
}
