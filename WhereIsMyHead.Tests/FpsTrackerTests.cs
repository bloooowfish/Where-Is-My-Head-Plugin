using System;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class FpsTrackerTests
{
    private static readonly DateTime T0 = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RecordFrame_ComputesOneSecondRollingAverage()
    {
        var tracker = new FpsTracker();
        Assert.False(tracker.Snapshot.Available);

        var delta = TimeSpan.FromMilliseconds(20);
        for (var i = 0; i < 49; i++)
            Assert.False(tracker.RecordFrame(delta, T0.AddMilliseconds((i + 1) * 20)));

        var updated = tracker.RecordFrame(delta, T0.AddSeconds(1));
        Assert.True(updated);
        Assert.True(tracker.Snapshot.Available);
        Assert.Equal(50.0, tracker.Snapshot.Fps, precision: 2);
        Assert.Equal(T0.AddSeconds(1), tracker.Snapshot.SampledAtUtc);
    }

    [Fact]
    public void RecordFrame_IgnoresNonPositiveAndHugePauseDeltas()
    {
        var tracker = new FpsTracker();

        Assert.False(tracker.RecordFrame(TimeSpan.Zero, T0));
        Assert.False(tracker.RecordFrame(TimeSpan.FromMilliseconds(-16), T0));
        Assert.False(tracker.RecordFrame(TimeSpan.FromMilliseconds(500), T0.AddMilliseconds(500)));
        // Huge suspend/debugger spike resets accumulator rather than poisoning FPS.
        Assert.False(tracker.RecordFrame(TimeSpan.FromSeconds(30), T0.AddSeconds(31)));
        Assert.False(tracker.Snapshot.Available);

        Assert.False(tracker.RecordFrame(TimeSpan.FromMilliseconds(500), T0.AddSeconds(31.5)));
        Assert.True(tracker.RecordFrame(TimeSpan.FromMilliseconds(500), T0.AddSeconds(32)));
        Assert.Equal(2.0, tracker.Snapshot.Fps, precision: 2);
    }

    [Fact]
    public void Reset_ClearsSnapshotAndAccumulator()
    {
        var tracker = new FpsTracker();
        Assert.True(tracker.RecordFrame(TimeSpan.FromSeconds(1), T0.AddSeconds(1)));
        Assert.True(tracker.Snapshot.Available);

        tracker.Reset();
        Assert.False(tracker.Snapshot.Available);
        Assert.Equal(0.0, tracker.Snapshot.Fps);
        Assert.Null(tracker.Snapshot.SampledAtUtc);
    }
}
