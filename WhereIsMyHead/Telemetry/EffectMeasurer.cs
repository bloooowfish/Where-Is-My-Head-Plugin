using System;
using System.Collections.Generic;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Telemetry;

internal enum EffectMeasurePhase
{
    Idle,
    SamplingOn,
    Settling,
    SamplingOff,
    Completed,
    Cancelled,
}

internal readonly record struct EffectMeasurementResult(
    double? OnGpuMedian,
    double? OffGpuMedian,
    double OnFpsMedian,
    double OffFpsMedian,
    uint? OnVramMedianMb,
    uint? OffVramMedianMb,
    int OnSamples,
    int OffSamples,
    string? AbortReason,
    DateTime CompletedAtUtc);

internal readonly record struct EffectMeasureTickOutput(
    EffectMeasurePhase Phase,
    RenderPolicy? RequestedPolicy,
    double PhaseElapsedSeconds,
    double PhaseDurationSeconds,
    double Progress,
    EffectMeasurementResult? Result,
    string StatusText)
{
    public double RemainingSeconds =>
        this.Phase is EffectMeasurePhase.SamplingOn or EffectMeasurePhase.Settling or EffectMeasurePhase.SamplingOff
            ? Math.Max(0.0, this.PhaseDurationSeconds - this.PhaseElapsedSeconds)
            : 0.0;
}

/// <summary>
/// Pure state machine measuring rendering effect:
/// Idle -&gt; SamplingOn (10s) -&gt; Settling (5s) -&gt; SamplingOff (10s) -&gt; Completed / Cancelled.
/// Always emits the original policy on completion, cancel, or auto-abort.
/// </summary>
internal sealed class EffectMeasurer
{
    public static readonly TimeSpan SamplingOnDuration = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SettlingDuration = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SamplingOffDuration = TimeSpan.FromSeconds(10);

    private readonly object gate = new();
    private readonly List<double> onGpuSamples = [];
    private readonly List<double> offGpuSamples = [];
    private readonly List<double> onFpsSamples = [];
    private readonly List<double> offFpsSamples = [];
    private readonly List<uint> onVramSamples = [];
    private readonly List<uint> offVramSamples = [];

    private EffectMeasurePhase phase = EffectMeasurePhase.Idle;
    private RenderPolicy previousPolicy = RenderPolicy.AllEnabled;
    private bool hasPreviousPolicy;
    private DateTime phaseStartedUtc;
    private int onSampleCount;
    private int offSampleCount;
    private EffectMeasurementResult? lastResult;

    public EffectMeasurePhase Phase
    {
        get
        {
            lock (this.gate)
                return this.phase;
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (this.gate)
                return this.phase is EffectMeasurePhase.SamplingOn or EffectMeasurePhase.Settling or EffectMeasurePhase.SamplingOff;
        }
    }

    public EffectMeasurementResult? LastResult
    {
        get
        {
            lock (this.gate)
                return this.lastResult;
        }
    }

    public RenderPolicy? PreviousPolicy
    {
        get
        {
            lock (this.gate)
                return this.hasPreviousPolicy ? this.previousPolicy : null;
        }
    }

    public EffectMeasureTickOutput Start(RenderPolicy previousPolicy, DateTime utcNow)
    {
        lock (this.gate)
        {
            this.ClearSamples();
            this.previousPolicy = previousPolicy;
            this.hasPreviousPolicy = true;
            this.phase = EffectMeasurePhase.SamplingOn;
            this.phaseStartedUtc = utcNow;
            this.lastResult = null;

            return new EffectMeasureTickOutput(
                Phase: EffectMeasurePhase.SamplingOn,
                RequestedPolicy: RenderPolicy.AllEnabled,
                PhaseElapsedSeconds: 0.0,
                PhaseDurationSeconds: SamplingOnDuration.TotalSeconds,
                Progress: 0.0,
                Result: null,
                StatusText: "Measuring baseline (3D ON)... 0 / 10s");
        }
    }

    public EffectMeasureTickOutput Tick(
        DateTime utcNow,
        double? gpuPercent,
        double fps,
        uint? vramMb,
        bool isLoggedIn,
        bool inCombat,
        bool dutyPopActive)
    {
        lock (this.gate)
        {
            if (this.phase is not (EffectMeasurePhase.SamplingOn or EffectMeasurePhase.Settling or EffectMeasurePhase.SamplingOff))
            {
                return new EffectMeasureTickOutput(
                    Phase: this.phase,
                    RequestedPolicy: null,
                    PhaseElapsedSeconds: 0.0,
                    PhaseDurationSeconds: 0.0,
                    Progress: this.phase == EffectMeasurePhase.Completed ? 1.0 : 0.0,
                    Result: this.lastResult,
                    StatusText: this.phase switch
                    {
                        EffectMeasurePhase.Completed => "Measurement complete.",
                        EffectMeasurePhase.Cancelled => this.lastResult?.AbortReason ?? "Measurement cancelled.",
                        _ => "Ready to measure.",
                    });
            }

            if (!isLoggedIn)
                return this.CancelLocked("Aborted: logged out.", utcNow);
            if (dutyPopActive)
                return this.CancelLocked("Aborted: duty ready.", utcNow);
            if (inCombat)
                return this.CancelLocked("Aborted: entered combat.", utcNow);

            var elapsed = utcNow > this.phaseStartedUtc ? utcNow - this.phaseStartedUtc : TimeSpan.Zero;

            switch (this.phase)
            {
                case EffectMeasurePhase.SamplingOn:
                {
                    if (elapsed < SamplingOnDuration)
                    {
                        this.RecordSample(isOnPhase: true, gpuPercent, fps, vramMb);
                        var secs = elapsed.TotalSeconds;
                        return new EffectMeasureTickOutput(
                            Phase: EffectMeasurePhase.SamplingOn,
                            RequestedPolicy: RenderPolicy.AllEnabled,
                            PhaseElapsedSeconds: secs,
                            PhaseDurationSeconds: SamplingOnDuration.TotalSeconds,
                            Progress: Math.Clamp(secs / SamplingOnDuration.TotalSeconds, 0.0, 1.0),
                            Result: null,
                            StatusText: $"Measuring baseline (3D ON)... {(int)Math.Floor(secs)} / {(int)SamplingOnDuration.TotalSeconds}s");
                    }

                    this.phase = EffectMeasurePhase.Settling;
                    this.phaseStartedUtc = utcNow;
                    return new EffectMeasureTickOutput(
                        Phase: EffectMeasurePhase.Settling,
                        RequestedPolicy: RenderPolicy.FromPreset(RenderPreset.Eco3D),
                        PhaseElapsedSeconds: 0.0,
                        PhaseDurationSeconds: SettlingDuration.TotalSeconds,
                        Progress: 0.0,
                        Result: null,
                        StatusText: $"Settling (3D OFF)... 0 / {(int)SettlingDuration.TotalSeconds}s");
                }

                case EffectMeasurePhase.Settling:
                {
                    if (elapsed < SettlingDuration)
                    {
                        var secs = elapsed.TotalSeconds;
                        return new EffectMeasureTickOutput(
                            Phase: EffectMeasurePhase.Settling,
                            RequestedPolicy: RenderPolicy.FromPreset(RenderPreset.Eco3D),
                            PhaseElapsedSeconds: secs,
                            PhaseDurationSeconds: SettlingDuration.TotalSeconds,
                            Progress: Math.Clamp(secs / SettlingDuration.TotalSeconds, 0.0, 1.0),
                            Result: null,
                            StatusText: $"Settling (3D OFF)... {(int)Math.Floor(secs)} / {(int)SettlingDuration.TotalSeconds}s");
                    }

                    this.phase = EffectMeasurePhase.SamplingOff;
                    this.phaseStartedUtc = utcNow;
                    return new EffectMeasureTickOutput(
                        Phase: EffectMeasurePhase.SamplingOff,
                        RequestedPolicy: RenderPolicy.FromPreset(RenderPreset.Eco3D),
                        PhaseElapsedSeconds: 0.0,
                        PhaseDurationSeconds: SamplingOffDuration.TotalSeconds,
                        Progress: 0.0,
                        Result: null,
                        StatusText: $"Measuring saving (3D OFF)... 0 / {(int)SamplingOffDuration.TotalSeconds}s");
                }

                case EffectMeasurePhase.SamplingOff:
                {
                    if (elapsed < SamplingOffDuration)
                    {
                        this.RecordSample(isOnPhase: false, gpuPercent, fps, vramMb);
                        var secs = elapsed.TotalSeconds;
                        return new EffectMeasureTickOutput(
                            Phase: EffectMeasurePhase.SamplingOff,
                            RequestedPolicy: RenderPolicy.FromPreset(RenderPreset.Eco3D),
                            PhaseElapsedSeconds: secs,
                            PhaseDurationSeconds: SamplingOffDuration.TotalSeconds,
                            Progress: Math.Clamp(secs / SamplingOffDuration.TotalSeconds, 0.0, 1.0),
                            Result: null,
                            StatusText: $"Measuring saving (3D OFF)... {(int)Math.Floor(secs)} / {(int)SamplingOffDuration.TotalSeconds}s");
                    }

                    var result = this.BuildResultLocked(abortReason: null, utcNow);
                    this.lastResult = result;
                    this.phase = EffectMeasurePhase.Completed;
                    var restore = this.hasPreviousPolicy ? this.previousPolicy : RenderPolicy.AllEnabled;
                    return new EffectMeasureTickOutput(
                        Phase: EffectMeasurePhase.Completed,
                        RequestedPolicy: restore,
                        PhaseElapsedSeconds: SamplingOffDuration.TotalSeconds,
                        PhaseDurationSeconds: SamplingOffDuration.TotalSeconds,
                        Progress: 1.0,
                        Result: result,
                        StatusText: "Measurement complete.");
                }

                default:
                    return new EffectMeasureTickOutput(this.phase, null, 0.0, 0.0, 0.0, this.lastResult, "Ready to measure.");
            }
        }
    }

    public EffectMeasureTickOutput Cancel(string reason, DateTime? utcNow = null)
    {
        lock (this.gate)
            return this.CancelLocked(string.IsNullOrWhiteSpace(reason) ? "Measurement cancelled." : reason, utcNow ?? DateTime.UtcNow);
    }

    public void Reset()
    {
        lock (this.gate)
        {
            this.ClearSamples();
            this.phase = EffectMeasurePhase.Idle;
            this.hasPreviousPolicy = false;
            this.previousPolicy = RenderPolicy.AllEnabled;
            this.lastResult = null;
        }
    }

    private EffectMeasureTickOutput CancelLocked(string reason, DateTime utcNow)
    {
        var wasRunning = this.phase is EffectMeasurePhase.SamplingOn or EffectMeasurePhase.Settling or EffectMeasurePhase.SamplingOff;
        if (!wasRunning)
        {
            return new EffectMeasureTickOutput(
                Phase: this.phase,
                RequestedPolicy: null,
                PhaseElapsedSeconds: 0.0,
                PhaseDurationSeconds: 0.0,
                Progress: 0.0,
                Result: this.lastResult,
                StatusText: this.lastResult?.AbortReason ?? "Ready to measure.");
        }

        var result = this.BuildResultLocked(reason, utcNow);
        this.lastResult = result;
        this.phase = EffectMeasurePhase.Cancelled;
        var restore = this.hasPreviousPolicy ? this.previousPolicy : RenderPolicy.AllEnabled;
        return new EffectMeasureTickOutput(
            Phase: EffectMeasurePhase.Cancelled,
            RequestedPolicy: restore,
            PhaseElapsedSeconds: 0.0,
            PhaseDurationSeconds: 0.0,
            Progress: 0.0,
            Result: result,
            StatusText: reason);
    }

    private void RecordSample(bool isOnPhase, double? gpuPercent, double fps, uint? vramMb)
    {
        var gpuList = isOnPhase ? this.onGpuSamples : this.offGpuSamples;
        var fpsList = isOnPhase ? this.onFpsSamples : this.offFpsSamples;
        var vramList = isOnPhase ? this.onVramSamples : this.offVramSamples;
        var recordedAny = false;

        if (gpuPercent is { } g && double.IsFinite(g))
        {
            gpuList.Add(Math.Clamp(g, 0.0, 100.0));
            recordedAny = true;
        }

        if (double.IsFinite(fps) && fps > 0.0)
        {
            fpsList.Add(fps);
            recordedAny = true;
        }

        if (vramMb is { } v)
        {
            vramList.Add(v);
            recordedAny = true;
        }

        if (recordedAny)
        {
            if (isOnPhase)
                this.onSampleCount++;
            else
                this.offSampleCount++;
        }
    }

    private EffectMeasurementResult BuildResultLocked(string? abortReason, DateTime utcNow) => new(
        OnGpuMedian: GpuMetricsMath.ComputeMedian(this.onGpuSamples),
        OffGpuMedian: GpuMetricsMath.ComputeMedian(this.offGpuSamples),
        OnFpsMedian: GpuMetricsMath.ComputeMedian(this.onFpsSamples) ?? 0.0,
        OffFpsMedian: GpuMetricsMath.ComputeMedian(this.offFpsSamples) ?? 0.0,
        OnVramMedianMb: GpuMetricsMath.ComputeMedian(this.onVramSamples),
        OffVramMedianMb: GpuMetricsMath.ComputeMedian(this.offVramSamples),
        OnSamples: this.onSampleCount,
        OffSamples: this.offSampleCount,
        AbortReason: abortReason,
        CompletedAtUtc: utcNow);

    private void ClearSamples()
    {
        this.onGpuSamples.Clear();
        this.offGpuSamples.Clear();
        this.onFpsSamples.Clear();
        this.offFpsSamples.Clear();
        this.onVramSamples.Clear();
        this.offVramSamples.Clear();
        this.onSampleCount = 0;
        this.offSampleCount = 0;
    }
}
