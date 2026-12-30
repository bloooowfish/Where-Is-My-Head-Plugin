using System;
using System.Diagnostics;
using System.Threading;

namespace WhereIsMyHead.Telemetry;

internal static class EcoFpsLimiterPolicy
{
    public const int MinTargetFps = 15;
    public const int MaxTargetFps = 60;
    public const int MaxSingleSleepMs = 50;

    public static int ClampTargetFps(int targetFps) => Math.Clamp(targetFps, MinTargetFps, MaxTargetFps);

    public static bool ShouldLimit(
        bool limiterEnabled,
        bool isAnySuppressed,
        bool inCombat,
        bool inDuty,
        bool isBetweenAreas,
        bool chillFramesLoaded,
        bool allowWithChillFrames)
    {
        if (!limiterEnabled || !isAnySuppressed)
            return false;

        if (inCombat || inDuty || isBetweenAreas)
            return false;

        if (chillFramesLoaded && !allowWithChillFrames)
            return false;

        return true;
    }

    public static int ComputeSleepMs(double elapsedMs, int targetFps)
    {
        if (!double.IsFinite(elapsedMs) || elapsedMs < 0.0)
            return 0;

        var clampedFps = ClampTargetFps(targetFps);
        var targetFrameMs = 1000.0 / clampedFps;
        var remainingMs = targetFrameMs - elapsedMs;
        if (remainingMs < 1.0)
            return 0;

        return (int)Math.Min(Math.Floor(remainingMs), MaxSingleSleepMs);
    }
}

/// <summary>
/// Optional Eco FPS limiter (default disabled). Calls <see cref="Thread.Sleep(int)"/> strictly when
/// <see cref="EcoFpsLimiterPolicy.ShouldLimit"/> allows it on the Framework.Update thread.
/// </summary>
internal sealed class EcoFpsLimiter
{
    private readonly Stopwatch frameWatch = Stopwatch.StartNew();

    public bool LastTickLimited { get; private set; }

    public int LastSleepMs { get; private set; }

    public bool ApplyIfNeeded(
        bool limiterEnabled,
        bool isAnySuppressed,
        bool inCombat,
        bool inDuty,
        bool isBetweenAreas,
        bool chillFramesLoaded,
        int targetFps,
        bool allowWithChillFrames = false)
    {
        var shouldLimit = EcoFpsLimiterPolicy.ShouldLimit(
            limiterEnabled,
            isAnySuppressed,
            inCombat,
            inDuty,
            isBetweenAreas,
            chillFramesLoaded,
            allowWithChillFrames);

        if (!shouldLimit)
        {
            this.frameWatch.Restart();
            this.LastTickLimited = false;
            this.LastSleepMs = 0;
            return false;
        }

        var sleepMs = EcoFpsLimiterPolicy.ComputeSleepMs(this.frameWatch.Elapsed.TotalMilliseconds, targetFps);
        if (sleepMs > 0)
            Thread.Sleep(sleepMs);

        this.frameWatch.Restart();
        this.LastTickLimited = true;
        this.LastSleepMs = sleepMs;
        return sleepMs > 0;
    }

    public void Reset()
    {
        this.frameWatch.Restart();
        this.LastTickLimited = false;
        this.LastSleepMs = 0;
    }
}
