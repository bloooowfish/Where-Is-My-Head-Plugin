using System;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PowerTelemetryMathTests
{
    [Theory]
    [InlineData(0, 72, 0, true, (byte)72)]
    [InlineData(1, 100, 0, false, (byte)100)]
    [InlineData(1, 255, 128, false, null)] // Desktop with no battery
    [InlineData(0, 255, 0, true, null)]    // Battery percent unknown
    [InlineData(255, 50, 0, false, (byte)50)]
    public void ParseSystemPowerStatus_ParsesAcLineAndBatteryPercent(
        byte acLineStatus,
        byte batteryPercent,
        byte batteryFlag,
        bool expectedOnBattery,
        byte? expectedPercent)
    {
        var (onBattery, percent) = PowerTelemetryMath.ParseSystemPowerStatus(acLineStatus, batteryPercent, batteryFlag);
        Assert.Equal(expectedOnBattery, onBattery);
        Assert.Equal(expectedPercent, percent);
    }

    [Theory]
    [InlineData(false, true, -21400, 21.4)]
    [InlineData(false, true, 18000, 18.0)]
    [InlineData(true, true, -21400, null)]
    [InlineData(false, false, -21400, null)]
    [InlineData(false, true, 0, null)]
    [InlineData(false, true, int.MinValue, null)]
    [InlineData(false, true, -2_000_000, null)]
    public void ParseDischargeWatts_ValidatesDischargingAndRange(
        bool acOnLine,
        bool discharging,
        int signedRateMw,
        double? expectedWatts)
    {
        var actual = PowerTelemetryMath.ParseDischargeWatts(acOnLine, discharging, signedRateMw);
        if (expectedWatts is null)
            Assert.Null(actual);
        else
            Assert.Equal(expectedWatts.Value, actual!.Value, precision: 3);
    }

    [Fact]
    public void FormatSystemPower_AndNvmlBoardPower_FormatHonestly()
    {
        Assert.Null(PowerTelemetryMath.FormatSystemPower(null));
        Assert.Null(PowerTelemetryMath.FormatSystemPower(0.0));
        Assert.Null(PowerTelemetryMath.FormatSystemPower(double.NaN));
        Assert.Equal("System 21 W", PowerTelemetryMath.FormatSystemPower(21.4));

        Assert.Null(NvmlPowerMath.MilliWattsToWatts(0));
        Assert.Equal(62.5, NvmlPowerMath.MilliWattsToWatts(62500));
        Assert.Equal("GPU board 62 W · 54°C", NvmlPowerMath.FormatBoardPower(62.2, 54u));
        Assert.Equal("GPU board 62 W", NvmlPowerMath.FormatBoardPower(62.2, null));
        Assert.Equal("GPU 54°C", NvmlPowerMath.FormatBoardPower(null, 54u));
        Assert.Null(NvmlPowerMath.FormatBoardPower(null, null));
    }

    [Fact]
    public void BuildStatus_LabelsDischargeAsWholeSystem()
    {
        var status = PowerTelemetryMath.BuildStatus(onBattery: true, batteryPercent: 72, dischargeWatts: 21.0);
        Assert.Contains("whole-system discharge", status);
        Assert.Contains("72%", status);
        Assert.Equal("AC power (100%)", PowerTelemetryMath.BuildStatus(false, 100, null));
    }

    [Fact]
    public void TelemetrySnapshot_Build_IncludesOptionalPowerAndNvmlFields()
    {
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var snap = TelemetrySnapshot.Build(
            new GpuEngineSnapshot(true, 14.0, 1, "OK", t0),
            new FpsSnapshot(true, 30.0, t0),
            new GpuTelemetrySnapshot(true, 3120u, 10900u, "OK", t0),
            savingStartedUtc: null,
            capturedAtUtc: t0,
            power: new PowerSnapshot(true, true, 72, 21.2, "On battery", t0),
            nvml: new NvmlPowerSnapshot(true, true, 62.4, 54u, "GPU board power", t0));

        Assert.True(snap.OnBattery);
        Assert.Equal("System 21 W", snap.SystemPowerText);
        Assert.Equal("GPU board 62 W · 54°C", snap.GpuBoardPowerText);

        var acDisabled = TelemetrySnapshot.Build(
            new GpuEngineSnapshot(true, 14.0, 1, "OK", t0),
            new FpsSnapshot(true, 30.0, t0),
            new GpuTelemetrySnapshot(true, 3120u, 10900u, "OK", t0),
            savingStartedUtc: null,
            capturedAtUtc: t0,
            power: new PowerSnapshot(true, false, 100, null, "AC power", t0),
            nvml: new NvmlPowerSnapshot(false, false, null, null, "Disabled"));

        Assert.False(acDisabled.OnBattery);
        Assert.Null(acDisabled.SystemPowerText);
        Assert.Null(acDisabled.GpuBoardPowerText);
    }
}
