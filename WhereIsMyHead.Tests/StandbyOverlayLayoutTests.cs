using System;
using System.Numerics;
using WhereIsMyHead.Ui;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class StandbyOverlayLayoutTests
{
    [Theory]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, false, false, true)]
    public void ShouldShow_RequiresEnabledLoggedInAndBlackout(
        bool enabled,
        bool isLoggedIn,
        bool world3DEnabled,
        bool game2DUiEnabled,
        bool expected)
    {
        Assert.Equal(expected, StandbyOverlayLayout.ShouldShow(enabled, isLoggedIn, world3DEnabled, game2DUiEnabled));
    }

    [Fact]
    public void ComputeDriftOffset_ReturnsZeroWhenReducedMotion()
    {
        var t = new DateTime(2026, 12, 30, 12, 0, 15, DateTimeKind.Utc);
        Assert.Equal(Vector2.Zero, StandbyOverlayLayout.ComputeDriftOffset(t, 1.5f, reducedMotion: true));
    }

    [Fact]
    public void ComputeDriftOffset_StepsDiscretelyOncePerMinuteWithinScaledBounds()
    {
        var scale = 1.5f;
        var limit = StandbyOverlayLayout.MaxDriftPixels * scale + 0.001f;
        var baseTime = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        var startOfMinute = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddSeconds(0), scale, reducedMotion: false);
        var midMinute = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddSeconds(37), scale, reducedMotion: false);
        var endOfMinute = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddSeconds(59.9), scale, reducedMotion: false);
        var nextMinute = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddMinutes(1), scale, reducedMotion: false);
        var fullCycle = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddMinutes(StandbyOverlayLayout.DriftCycleMinutes), scale, reducedMotion: false);

        Assert.Equal(startOfMinute, midMinute);
        Assert.Equal(startOfMinute, endOfMinute);
        Assert.NotEqual(startOfMinute, nextMinute);
        Assert.Equal(startOfMinute.X, fullCycle.X, precision: 3);
        Assert.Equal(startOfMinute.Y, fullCycle.Y, precision: 3);

        for (var m = 0; m < StandbyOverlayLayout.DriftCycleMinutes; m++)
        {
            var offset = StandbyOverlayLayout.ComputeDriftOffset(baseTime.AddMinutes(m), scale, reducedMotion: false);
            Assert.InRange(offset.X, -limit, limit);
            Assert.InRange(offset.Y, -limit, limit);
        }
    }

    [Fact]
    public void BuildStatusLine_ReflectsQueueAndParty()
    {
        Assert.Null(StandbyOverlayLayout.BuildStatusLine(inDutyQueue: false, partyLength: 0));
        Assert.NotNull(StandbyOverlayLayout.BuildStatusLine(inDutyQueue: true, partyLength: 0));
        Assert.NotNull(StandbyOverlayLayout.BuildStatusLine(inDutyQueue: false, partyLength: 4));
        var both = StandbyOverlayLayout.BuildStatusLine(inDutyQueue: true, partyLength: 8);
        Assert.NotNull(both);
        Assert.Contains("8/8", both);
    }
}
