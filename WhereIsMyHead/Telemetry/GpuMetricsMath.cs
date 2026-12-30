using System;
using System.Collections.Generic;
using System.Globalization;

namespace WhereIsMyHead.Telemetry;

internal static class GpuMetricsMath
{
    private const string EnginePrefix = "GPU Engine(";
    private const string EngineSuffix = @")\Utilization Percentage";
    private const string EngType3D = "_engtype_3D";

    public static double? ComputeMedian(IReadOnlyList<double>? values)
    {
        if (values is null || values.Count == 0)
            return null;

        var finite = new List<double>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i];
            if (double.IsFinite(v))
                finite.Add(v);
        }

        if (finite.Count == 0)
            return null;

        finite.Sort();
        var mid = finite.Count / 2;
        return finite.Count % 2 == 1
            ? finite[mid]
            : (finite[mid - 1] + finite[mid]) * 0.5;
    }

    public static uint? ComputeMedian(IReadOnlyList<uint>? values)
    {
        if (values is null || values.Count == 0)
            return null;

        var copy = new uint[values.Count];
        for (var i = 0; i < values.Count; i++)
            copy[i] = values[i];

        Array.Sort(copy);
        var mid = copy.Length / 2;
        if (copy.Length % 2 == 1)
            return copy[mid];

        var sum = (ulong)copy[mid - 1] + copy[mid];
        return (uint)((sum + 1UL) / 2UL);
    }

    public static double? ComputeMaxUtilization(IReadOnlyList<double>? samples)
    {
        if (samples is null || samples.Count == 0)
            return null;

        double max = double.NegativeInfinity;
        var found = false;
        for (var i = 0; i < samples.Count; i++)
        {
            var value = samples[i];
            if (!double.IsFinite(value))
                continue;

            if (!found || value > max)
            {
                max = value;
                found = true;
            }
        }

        return found ? Math.Clamp(max, 0.0, 100.0) : null;
    }

    /// <summary>
    /// Computes VRAM delta as <c>offVramMb - onVramMb</c> (negative means VRAM usage decreased when OFF).
    /// </summary>
    public static int? ComputeVramDeltaMb(uint? onVramMb, uint? offVramMb)
    {
        if (onVramMb is null || offVramMb is null)
            return null;

        var delta = (long)offVramMb.Value - onVramMb.Value;
        return (int)Math.Clamp(delta, int.MinValue, int.MaxValue);
    }

    public static string FormatGpuPercent(double? percent)
    {
        if (percent is null || !double.IsFinite(percent.Value))
            return "GPU --";

        var rounded = (int)Math.Round(Math.Clamp(percent.Value, 0.0, 100.0), MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"GPU {rounded}%");
    }

    public static string FormatFps(double? fps)
    {
        if (fps is null || !double.IsFinite(fps.Value) || fps.Value <= 0.0)
            return "-- FPS";

        var rounded = Math.Round(fps.Value, 2, MidpointRounding.AwayFromZero);
        return rounded <= 0.0
            ? "-- FPS"
            : string.Create(CultureInfo.InvariantCulture, $"{rounded:F2} FPS");
    }

    public static string FormatVramSummary(bool available, uint vramMb, uint budgetMb)
    {
        if (!available)
            return "VRAM --";

        return string.Create(CultureInfo.InvariantCulture, $"VRAM {vramMb:N0} / {budgetMb:N0} MB");
    }

    public static string FormatVramShort(bool available, uint vramMb)
    {
        if (!available)
            return "--";

        return string.Create(CultureInfo.InvariantCulture, $"{vramMb:N0} MB");
    }

    public static string BuildPdhWildcardQuery(int processId)
    {
        if (processId <= 0)
            throw new ArgumentOutOfRangeException(nameof(processId), processId, "Process ID must be positive.");

        return string.Create(CultureInfo.InvariantCulture, $@"\GPU Engine(pid_{processId}_*_engtype_3D)\Utilization Percentage");
    }

    /// <summary>
    /// Validates whether a PDH GPU Engine counter path or bare instance name belongs to the specified PID's 3D engine.
    /// Rejects partial PID matches (e.g. pid_12345 for PID 1234) and non-3D engines (e.g. Copy, VideoDecode, 3DCompute).
    /// </summary>
    public static bool IsMatchingPid3DEngineInstance(string? instancePath, int processId)
    {
        if (string.IsNullOrWhiteSpace(instancePath) || processId <= 0)
            return false;

        var trimmed = instancePath.Trim();
        string instance;

        var prefixIndex = trimmed.IndexOf(EnginePrefix, StringComparison.OrdinalIgnoreCase);
        if (prefixIndex >= 0)
        {
            if (!trimmed.EndsWith(EngineSuffix, StringComparison.OrdinalIgnoreCase))
                return false;

            var start = prefixIndex + EnginePrefix.Length;
            var end = trimmed.Length - EngineSuffix.Length;
            if (end <= start)
                return false;

            instance = trimmed[start..end];
        }
        else
        {
            if (trimmed.Contains('\\') || trimmed.Contains('(') || trimmed.Contains(')'))
                return false;

            instance = trimmed;
        }

        var expectedPidPrefix = string.Create(CultureInfo.InvariantCulture, $"pid_{processId}_");
        if (!instance.StartsWith(expectedPidPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        // Require exact suffix "_engtype_3D" so variants like "_engtype_3DCompute" are excluded.
        return instance.EndsWith(EngType3D, StringComparison.OrdinalIgnoreCase);
    }
}
