using System;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class GpuMetricsMathTests
{
    [Fact]
    public void ComputeMedian_Double_HandlesEmptyOddEvenAndNonFinite()
    {
        Assert.Null(GpuMetricsMath.ComputeMedian((double[]?)null));
        Assert.Null(GpuMetricsMath.ComputeMedian(Array.Empty<double>()));
        Assert.Null(GpuMetricsMath.ComputeMedian([double.NaN, double.PositiveInfinity]));

        Assert.Equal(20.0, GpuMetricsMath.ComputeMedian([30.0, 10.0, 20.0]));
        Assert.Equal(25.0, GpuMetricsMath.ComputeMedian([40.0, 10.0, 30.0, 20.0]));
        Assert.Equal(15.0, GpuMetricsMath.ComputeMedian([double.NaN, 10.0, 20.0, double.NegativeInfinity]));
    }

    [Fact]
    public void ComputeMedian_UInt_HandlesEmptyOddEvenAndOverflowSafeAverage()
    {
        Assert.Null(GpuMetricsMath.ComputeMedian((uint[]?)null));
        Assert.Null(GpuMetricsMath.ComputeMedian(Array.Empty<uint>()));

        Assert.Equal(2000u, GpuMetricsMath.ComputeMedian([3000u, 1000u, 2000u]));
        Assert.Equal(2500u, GpuMetricsMath.ComputeMedian([4000u, 1000u, 3000u, 2000u]));
        Assert.Equal(uint.MaxValue - 1u, GpuMetricsMath.ComputeMedian([uint.MaxValue - 2u, uint.MaxValue]));
    }

    [Fact]
    public void ComputeMaxUtilization_TakesMaxClampedToZeroToHundred()
    {
        Assert.Null(GpuMetricsMath.ComputeMaxUtilization((double[]?)null));
        Assert.Null(GpuMetricsMath.ComputeMaxUtilization(Array.Empty<double>()));
        Assert.Null(GpuMetricsMath.ComputeMaxUtilization([double.NaN]));

        Assert.Equal(72.5, GpuMetricsMath.ComputeMaxUtilization([12.0, 72.5, 45.0, double.NaN]));
        Assert.Equal(100.0, GpuMetricsMath.ComputeMaxUtilization([10.0, 134.2]));
        Assert.Equal(0.0, GpuMetricsMath.ComputeMaxUtilization([-5.0, -1.0]));
    }

    [Fact]
    public void ComputeVramDeltaMb_ComputesOffMinusOn()
    {
        Assert.Null(GpuMetricsMath.ComputeVramDeltaMb(null, 2000u));
        Assert.Null(GpuMetricsMath.ComputeVramDeltaMb(3000u, null));
        Assert.Equal(-850, GpuMetricsMath.ComputeVramDeltaMb(3120u, 2270u));
        Assert.Equal(150, GpuMetricsMath.ComputeVramDeltaMb(2000u, 2150u));
        Assert.Equal(0, GpuMetricsMath.ComputeVramDeltaMb(2000u, 2000u));
    }

    [Theory]
    [InlineData(null, "GPU --")]
    [InlineData(double.NaN, "GPU --")]
    [InlineData(0.0, "GPU 0%")]
    [InlineData(14.4, "GPU 14%")]
    [InlineData(14.5, "GPU 15%")]
    [InlineData(120.0, "GPU 100%")]
    public void FormatGpuPercent_FormatsHonestly(double? input, string expected)
    {
        Assert.Equal(expected, GpuMetricsMath.FormatGpuPercent(input));
    }

    [Theory]
    [InlineData(null, "-- FPS")]
    [InlineData(0.0, "-- FPS")]
    [InlineData(-10.0, "-- FPS")]
    [InlineData(double.NaN, "-- FPS")]
    [InlineData(29.6, "29.60 FPS")]
    [InlineData(60.0, "60.00 FPS")]
    [InlineData(72.004, "72.00 FPS")]
    [InlineData(72.005, "72.01 FPS")]
    [InlineData(0.004, "-- FPS")]
    public void FormatFps_FormatsHonestly(double? input, string expected)
    {
        Assert.Equal(expected, GpuMetricsMath.FormatFps(input));
    }

    [Fact]
    public void FormatVramSummary_AndShort_FormatInvariantNumbers()
    {
        Assert.Equal("VRAM --", GpuMetricsMath.FormatVramSummary(false, 3120u, 10900u));
        Assert.Equal("VRAM 3,120 / 10,900 MB", GpuMetricsMath.FormatVramSummary(true, 3120u, 10900u));
        Assert.Equal("--", GpuMetricsMath.FormatVramShort(false, 3120u));
        Assert.Equal("3,120 MB", GpuMetricsMath.FormatVramShort(true, 3120u));
    }

    [Fact]
    public void BuildPdhWildcardQuery_TargetsCurrentPid3DEngineOnly()
    {
        Assert.Equal(
            @"\GPU Engine(pid_4242_*_engtype_3D)\Utilization Percentage",
            GpuMetricsMath.BuildPdhWildcardQuery(4242));

        Assert.Throws<ArgumentOutOfRangeException>(() => GpuMetricsMath.BuildPdhWildcardQuery(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuMetricsMath.BuildPdhWildcardQuery(-5));
    }

    [Theory]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_1234_luid_0x00000000_0x0000abcd_phys_0_eng_0_engtype_3D)\Utilization Percentage", 1234, true)]
    [InlineData(@"\GPU Engine(pid_1234_luid_0x0_phys_0_eng_1_engtype_3d)\Utilization Percentage", 1234, true)]
    [InlineData("pid_1234_luid_0x0_phys_0_eng_0_engtype_3D", 1234, true)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_12345_luid_0x0_phys_0_eng_0_engtype_3D)\Utilization Percentage", 1234, false)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_123_luid_0x0_phys_0_eng_0_engtype_3D)\Utilization Percentage", 1234, false)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_1234_luid_0x0_phys_0_eng_0_engtype_Copy)\Utilization Percentage", 1234, false)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_1234_luid_0x0_phys_0_eng_0_engtype_VideoDecode)\Utilization Percentage", 1234, false)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_1234_luid_0x0_phys_0_eng_0_engtype_3DCompute)\Utilization Percentage", 1234, false)]
    [InlineData(@"\\DESKTOP\GPU Engine(pid_1234_luid_0x0_phys_0_eng_0_engtype_3D)\Running Time", 1234, false)]
    [InlineData("", 1234, false)]
    [InlineData(null, 1234, false)]
    [InlineData("pid_1234_luid_0x0_phys_0_eng_0_engtype_3D", 0, false)]
    public void IsMatchingPid3DEngineInstance_FiltersStrictly(string? path, int pid, bool expected)
    {
        Assert.Equal(expected, GpuMetricsMath.IsMatchingPid3DEngineInstance(path, pid));
    }

    [Fact]
    public void TelemetrySnapshot_Build_FormatsExpectedDisplayStrings()
    {
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var full = TelemetrySnapshot.Build(
            new GpuEngineSnapshot(true, 14.2, 2, "OK", t0),
            new FpsSnapshot(true, 30.0, t0),
            new GpuTelemetrySnapshot(true, 3120u, 10900u, "OK", t0),
            savingStartedUtc: t0.AddSeconds(-45),
            capturedAtUtc: t0);

        Assert.Equal("GPU 14%   30.00 FPS", full.PrimaryText);
        Assert.Equal("VRAM 3,120 / 10,900 MB", full.SecondaryText);
        Assert.Equal("GPU 14%", full.DtrCompactText);
        Assert.Equal(t0.AddSeconds(-45), full.SavingStartedUtc);

        var unavailable = TelemetrySnapshot.Build(
            new GpuEngineSnapshot(false, null, 0, "Unavailable"),
            new FpsSnapshot(false, 0.0),
            new GpuTelemetrySnapshot(false, 0u, 0u, "Waiting"),
            savingStartedUtc: null,
            capturedAtUtc: t0);

        Assert.Equal("GPU --   -- FPS", unavailable.PrimaryText);
        Assert.Equal("VRAM --", unavailable.SecondaryText);
        Assert.Equal("GPU --", unavailable.DtrCompactText);

        var vramOnlyFallback = TelemetrySnapshot.Build(
            new GpuEngineSnapshot(false, null, 0, "Unavailable"),
            new FpsSnapshot(true, 60.0, t0),
            new GpuTelemetrySnapshot(true, 2048u, 8192u, "OK", t0),
            savingStartedUtc: null,
            capturedAtUtc: t0);

        Assert.Equal("GPU --   60.00 FPS", vramOnlyFallback.PrimaryText);
        Assert.Equal("VRAM 2,048 MB", vramOnlyFallback.DtrCompactText);
    }
}
