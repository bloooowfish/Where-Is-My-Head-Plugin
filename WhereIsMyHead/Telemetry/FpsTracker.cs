using System;

namespace WhereIsMyHead.Telemetry;

internal readonly record struct FpsSnapshot(
    bool Available,
    double Fps,
    DateTime? SampledAtUtc = null);

/// <summary>
/// Thread-safe 1-second rolling FPS average derived from Framework.Update delta times.
/// Pure and Dalamud-free.
/// </summary>
internal sealed class FpsTracker
{
    public static readonly TimeSpan DefaultWindowDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxValidFrameDelta = TimeSpan.FromSeconds(10);

    private readonly object gate = new();
    private readonly double windowSeconds;
    private int frameCount;
    private double elapsedSeconds;
    private bool hasTimestampBaseline;
    private long windowStartTimestamp;
    private long lastTimestamp;
    private int timestampFrameCount;
    private FpsSnapshot snapshot;

    public FpsTracker(TimeSpan? windowDuration = null)
    {
        var duration = windowDuration is { } wd && wd > TimeSpan.Zero ? wd : DefaultWindowDuration;
        this.windowSeconds = duration.TotalSeconds;
        this.snapshot = new FpsSnapshot(false, 0.0, null);
    }

    public FpsSnapshot Snapshot
    {
        get
        {
            lock (this.gate)
                return this.snapshot;
        }
    }

    /// <summary>
    /// Accumulates one frame delta. Returns <c>true</c> when a rolling window completes and <see cref="Snapshot"/> updates.
    /// </summary>
    public bool RecordFrame(TimeSpan updateDelta, DateTime utcNow)
    {
        if (updateDelta <= TimeSpan.Zero)
            return false;

        var deltaSeconds = updateDelta.TotalSeconds;
        if (!double.IsFinite(deltaSeconds) || deltaSeconds <= 0.0)
            return false;

        lock (this.gate)
        {
            if (updateDelta > MaxValidFrameDelta)
            {
                // Ignore debugger pauses or system suspend spikes without poisoning the rolling average.
                this.frameCount = 0;
                this.elapsedSeconds = 0.0;
                return false;
            }

            this.frameCount++;
            this.elapsedSeconds += deltaSeconds;

            if (this.elapsedSeconds < this.windowSeconds)
                return false;

            var fps = this.frameCount / this.elapsedSeconds;
            this.frameCount = 0;
            this.elapsedSeconds = 0.0;
            this.snapshot = new FpsSnapshot(Available: true, Fps: fps, SampledAtUtc: utcNow);
            return true;
        }
    }

    /// <summary>
    /// Measures true frame rate from high-resolution monotonic timestamps (e.g. <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>),
    /// avoiding sub-millisecond truncation in <c>IFramework.UpdateDelta</c>.
    /// </summary>
    public bool RecordFrameTimestamp(long timestamp, long frequency, DateTime utcNow)
    {
        if (frequency <= 0)
            return false;

        lock (this.gate)
        {
            if (!this.hasTimestampBaseline)
            {
                this.hasTimestampBaseline = true;
                this.windowStartTimestamp = timestamp;
                this.lastTimestamp = timestamp;
                this.timestampFrameCount = 0;
                return false;
            }

            if (timestamp < this.lastTimestamp)
            {
                // Backward clock jump: re-anchor baseline cleanly.
                this.windowStartTimestamp = timestamp;
                this.lastTimestamp = timestamp;
                this.timestampFrameCount = 0;
                return false;
            }

            var frameGapSeconds = (timestamp - this.lastTimestamp) / (double)frequency;
            if (!double.IsFinite(frameGapSeconds) || frameGapSeconds > MaxValidFrameDelta.TotalSeconds)
            {
                // Ignore suspend/debugger pause gaps without poisoning the rolling average.
                this.windowStartTimestamp = timestamp;
                this.lastTimestamp = timestamp;
                this.timestampFrameCount = 0;
                return false;
            }

            this.lastTimestamp = timestamp;
            this.timestampFrameCount++;

            var windowElapsedSeconds = (timestamp - this.windowStartTimestamp) / (double)frequency;
            if (!double.IsFinite(windowElapsedSeconds) || windowElapsedSeconds < this.windowSeconds)
                return false;

            var fps = this.timestampFrameCount / windowElapsedSeconds;
            this.windowStartTimestamp = timestamp;
            this.timestampFrameCount = 0;
            this.snapshot = new FpsSnapshot(Available: true, Fps: fps, SampledAtUtc: utcNow);
            return true;
        }
    }

    public void Reset()
    {
        lock (this.gate)
        {
            this.frameCount = 0;
            this.elapsedSeconds = 0.0;
            this.hasTimestampBaseline = false;
            this.windowStartTimestamp = 0;
            this.lastTimestamp = 0;
            this.timestampFrameCount = 0;
            this.snapshot = new FpsSnapshot(false, 0.0, null);
        }
    }
}
