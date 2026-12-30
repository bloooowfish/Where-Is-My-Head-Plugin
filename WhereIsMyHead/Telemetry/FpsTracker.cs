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

    public void Reset()
    {
        lock (this.gate)
        {
            this.frameCount = 0;
            this.elapsedSeconds = 0.0;
            this.snapshot = new FpsSnapshot(false, 0.0, null);
        }
    }
}
