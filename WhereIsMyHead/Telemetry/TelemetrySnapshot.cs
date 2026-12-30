using System;
using WhereIsMyHead.Gpu;

namespace WhereIsMyHead.Telemetry;

/// <summary>
/// Immutable, cached 1/sec snapshot of honest runtime telemetry metrics.
/// </summary>
internal readonly record struct TelemetrySnapshot(
    bool GpuAvailable,
    double? GpuPercent,
    int GpuEngineInstanceCount,
    string GpuStatus,
    bool FpsAvailable,
    double Fps,
    bool VramAvailable,
    uint VramMb,
    uint VramBudgetMb,
    string VramStatus,
    DateTime? SavingStartedUtc,
    DateTime CapturedAtUtc,
    string PrimaryText,
    string SecondaryText,
    string DtrCompactText,
    bool OnBattery = false,
    string? SystemPowerText = null,
    string? GpuBoardPowerText = null)
{
    public static TelemetrySnapshot Empty { get; } = new(
        GpuAvailable: false,
        GpuPercent: null,
        GpuEngineInstanceCount: 0,
        GpuStatus: "Waiting for telemetry.",
        FpsAvailable: false,
        Fps: 0.0,
        VramAvailable: false,
        VramMb: 0,
        VramBudgetMb: 0,
        VramStatus: "Waiting for UI device.",
        SavingStartedUtc: null,
        CapturedAtUtc: DateTime.MinValue,
        PrimaryText: "GPU --   -- FPS",
        SecondaryText: "VRAM --",
        DtrCompactText: "GPU --",
        OnBattery: false,
        SystemPowerText: null,
        GpuBoardPowerText: null);

    public static TelemetrySnapshot Build(
        GpuEngineSnapshot gpu,
        FpsSnapshot fps,
        GpuTelemetrySnapshot vram,
        DateTime? savingStartedUtc,
        DateTime capturedAtUtc,
        PowerSnapshot? power = null,
        NvmlPowerSnapshot? nvml = null)
    {
        var gpuText = gpu.Available ? GpuMetricsMath.FormatGpuPercent(gpu.UtilizationPercent) : "GPU --";
        var fpsText = fps.Available ? GpuMetricsMath.FormatFps(fps.Fps) : "-- FPS";
        var primary = $"{gpuText}   {fpsText}";
        var secondary = GpuMetricsMath.FormatVramSummary(vram.Available, vram.VramMb, vram.BudgetMb);
        var dtrCompact = gpu.Available
            ? gpuText
            : (vram.Available ? $"VRAM {GpuMetricsMath.FormatVramShort(true, vram.VramMb)}" : "GPU --");

        var onBattery = power is { Available: true, OnBattery: true };
        var systemPowerText = power is { Available: true, OnBattery: true } p
            ? PowerTelemetryMath.FormatSystemPower(p.SystemDischargeWatts)
            : null;
        var gpuBoardPowerText = nvml is { Enabled: true, Available: true } n
            ? NvmlPowerMath.FormatBoardPower(n.BoardPowerWatts, n.TemperatureCelsius)
            : null;

        return new TelemetrySnapshot(
            GpuAvailable: gpu.Available,
            GpuPercent: gpu.Available ? gpu.UtilizationPercent : null,
            GpuEngineInstanceCount: gpu.InstanceCount,
            GpuStatus: gpu.Status,
            FpsAvailable: fps.Available,
            Fps: fps.Available ? fps.Fps : 0.0,
            VramAvailable: vram.Available,
            VramMb: vram.VramMb,
            VramBudgetMb: vram.BudgetMb,
            VramStatus: vram.Status,
            SavingStartedUtc: savingStartedUtc,
            CapturedAtUtc: capturedAtUtc,
            PrimaryText: primary,
            SecondaryText: secondary,
            DtrCompactText: dtrCompact,
            OnBattery: onBattery,
            SystemPowerText: systemPowerText,
            GpuBoardPowerText: gpuBoardPowerText);
    }
}
