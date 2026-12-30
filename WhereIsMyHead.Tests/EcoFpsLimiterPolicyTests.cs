using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class EcoFpsLimiterPolicyTests
{
    [Theory]
    [InlineData(5, 15)]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(120, 60)]
    public void ClampTargetFps_ClampsTo15Through60(int input, int expected)
    {
        Assert.Equal(expected, EcoFpsLimiterPolicy.ClampTargetFps(input));
    }

    [Theory]
    [InlineData(false, true, false, false, false, false, false, false)]
    [InlineData(true, false, false, false, false, false, false, false)]
    [InlineData(true, true, true, false, false, false, false, false)]
    [InlineData(true, true, false, true, false, false, false, false)]
    [InlineData(true, true, false, false, true, false, false, false)]
    [InlineData(true, true, false, false, false, true, false, false)]
    [InlineData(true, true, false, false, false, true, true, true)]
    [InlineData(true, true, false, false, false, false, false, true)]
    public void ShouldLimit_RespectsAllSafetyAndChillFramesGuards(
        bool enabled,
        bool suppressed,
        bool inCombat,
        bool inDuty,
        bool betweenAreas,
        bool chillFramesLoaded,
        bool allowWithChillFrames,
        bool expected)
    {
        Assert.Equal(
            expected,
            EcoFpsLimiterPolicy.ShouldLimit(
                enabled,
                suppressed,
                inCombat,
                inDuty,
                betweenAreas,
                chillFramesLoaded,
                allowWithChillFrames));
    }

    [Theory]
    [InlineData(0.0, 30, 33)]
    [InlineData(10.0, 30, 23)]
    [InlineData(32.5, 30, 0)]
    [InlineData(40.0, 30, 0)]
    [InlineData(0.0, 60, 16)]
    [InlineData(0.0, 15, 50)] // Defensively capped at MaxSingleSleepMs (50ms)
    [InlineData(0.0, 5, 50)]  // Clamped to 15 FPS, still capped at 50ms
    [InlineData(0.0, 240, 16)] // Clamped to 60 FPS
    [InlineData(-5.0, 30, 0)]
    [InlineData(double.NaN, 30, 0)]
    public void ComputeSleepMs_ComputesCappedSleepDuration(double elapsedMs, int targetFps, int expectedSleepMs)
    {
        Assert.Equal(expectedSleepMs, EcoFpsLimiterPolicy.ComputeSleepMs(elapsedMs, targetFps));
    }
}
