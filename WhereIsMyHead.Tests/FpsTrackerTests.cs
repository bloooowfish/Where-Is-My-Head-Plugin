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

    [Fact]
    public void RecordFrameTimestamp_Tracks72FpsAccuratelyWithoutSubMsTruncation()
    {
        const long frequency = 10_000_000L; // 100ns ticks (Stopwatch-scale)
        var tracker = new FpsTracker();

        // First call establishes baseline only.
        Assert.False(tracker.RecordFrameTimestamp(0, frequency, T0));
        Assert.False(tracker.Snapshot.Available);

        var updatedCount = 0;
        for (var i = 1; i <= 144; i++)
        {
            var timestamp = (long)Math.Round(i * frequency / 72.0);
            var utc = T0.AddTicks(timestamp);
            if (tracker.RecordFrameTimestamp(timestamp, frequency, utc))
            {
                updatedCount++;
                Assert.True(tracker.Snapshot.Available);
                Assert.InRange(tracker.Snapshot.Fps, 71.9, 72.1);
                Assert.Equal(utc, tracker.Snapshot.SampledAtUtc);
            }
        }

        Assert.Equal(2, updatedCount);
    }

    [Fact]
    public void RecordFrameTimestamp_ResetsOnInvalidFrequencyBackwardJumpAndSuspendGap()
    {
        const long frequency = 10_000_000L;
        var tracker = new FpsTracker();

        Assert.False(tracker.RecordFrameTimestamp(1000, 0, T0));
        Assert.False(tracker.RecordFrameTimestamp(1000, -1, T0));

        // Establish baseline at t = 1s, advance to t = 1.5s, then jump backward.
        Assert.False(tracker.RecordFrameTimestamp(frequency, frequency, T0));
        Assert.False(tracker.RecordFrameTimestamp(frequency + frequency / 2, frequency, T0.AddMilliseconds(500)));
        Assert.False(tracker.RecordFrameTimestamp(frequency / 4, frequency, T0.AddMilliseconds(600)));
        Assert.False(tracker.Snapshot.Available);

        // Gap > 10s (suspend/debugger pause) re-anchors without publishing bogus low FPS.
        Assert.False(tracker.RecordFrameTimestamp(frequency * 20, frequency, T0.AddSeconds(20)));
        Assert.False(tracker.Snapshot.Available);

        // Valid 1-second interval after re-anchor (2 frames at 500ms = 2.0 FPS).
        Assert.False(tracker.RecordFrameTimestamp(frequency * 20 + frequency / 2, frequency, T0.AddSeconds(20.5)));
        Assert.True(tracker.RecordFrameTimestamp(frequency * 21, frequency, T0.AddSeconds(21)));
        Assert.Equal(2.0, tracker.Snapshot.Fps, precision: 2);

        // Reset clears timestamp baseline so the next call only sets a new baseline.
        tracker.Reset();
        Assert.False(tracker.RecordFrameTimestamp(frequency * 30, frequency, T0.AddSeconds(30)));
        Assert.False(tracker.Snapshot.Available);
    }
}
