using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Telemetry;

internal readonly record struct PowerSnapshot(
    bool Available,
    bool OnBattery,
    byte? BatteryPercent,
    double? SystemDischargeWatts,
    string Status,
    DateTime? SampledAtUtc = null);

/// <summary>
/// Pure parsing and formatting helpers for Windows power/battery telemetry.
/// Whole-system battery discharge is NEVER presented as game-only power or electricity cost.
/// </summary>
internal static class PowerTelemetryMath
{
    private const byte AcLineOffline = 0;
    private const byte BatteryFlagNoBattery = 128;
    private const double MaxReasonableDischargeWatts = 1000.0;

    public static (bool OnBattery, byte? BatteryPercent) ParseSystemPowerStatus(
        byte acLineStatus,
        byte batteryLifePercent,
        byte batteryFlag)
    {
        var onBattery = acLineStatus == AcLineOffline;
        byte? percent = (batteryFlag & BatteryFlagNoBattery) != 0 || batteryLifePercent > 100
            ? null
            : batteryLifePercent;

        return (onBattery, percent);
    }

    /// <summary>
    /// Converts Windows <c>SYSTEM_BATTERY_STATE.Rate</c> (signed mW) to whole-system discharge watts.
    /// Returns <c>null</c> when on AC power, not discharging, zero, or sentinel/unreasonable.
    /// </summary>
    public static double? ParseDischargeWatts(bool acOnLine, bool discharging, int signedRateMilliWatts)
    {
        if (acOnLine || !discharging || signedRateMilliWatts == 0 || signedRateMilliWatts == int.MinValue)
            return null;

        var watts = Math.Abs((double)signedRateMilliWatts) / 1000.0;
        if (!double.IsFinite(watts) || watts <= 0.0 || watts > MaxReasonableDischargeWatts)
            return null;

        return watts;
    }

    public static string? FormatSystemPower(double? watts)
    {
        if (watts is null || !double.IsFinite(watts.Value) || watts.Value <= 0.0)
            return null;

        var rounded = (int)Math.Round(watts.Value, MidpointRounding.AwayFromZero);
        return rounded <= 0
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"System {rounded} W");
    }

    public static string BuildStatus(bool onBattery, byte? batteryPercent, double? dischargeWatts)
    {
        if (!onBattery)
            return batteryPercent is { } acPct ? $"AC power ({acPct}%)" : "AC power";

        var powerText = FormatSystemPower(dischargeWatts);
        if (powerText is not null)
        {
            return batteryPercent is { } pct
                ? $"On battery ({pct}%) · whole-system discharge"
                : "On battery · whole-system discharge";
        }

        return batteryPercent is { } batPct
            ? $"On battery ({batPct}%) · discharge rate unavailable"
            : "On battery · discharge rate unavailable";
    }
}

/// <summary>
/// Background-thread Windows power telemetry monitor (10s interval).
/// Performs ZERO OS power calls on Framework.Update.
/// </summary>
internal sealed class PowerTelemetryService : IDisposable
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(10);

    private readonly CancellationToken externalToken;
    private readonly TimeSpan pollInterval;
    private readonly PluginLogBuffer? activity;
    private readonly object gate = new();

    private CancellationTokenSource? stopCts;
    private Task? workerTask;
    private bool started;
    private bool disposed;
    private bool unavailableLogged;
    private PowerSnapshot snapshot = new(false, false, null, null, "Waiting to start.");

    public PowerTelemetryService(
        CancellationToken externalToken,
        TimeSpan? pollInterval = null,
        PluginLogBuffer? activity = null)
    {
        this.externalToken = externalToken;
        this.pollInterval = pollInterval is { } pi && pi > TimeSpan.Zero ? pi : DefaultPollInterval;
        this.activity = activity;
    }

    /// <summary>
    /// Raised on the background monitor thread whenever snapshot content changes.
    /// Subscribers must be thread-safe.
    /// </summary>
    public event Action<PowerSnapshot>? SnapshotChanged;

    public PowerSnapshot Snapshot
    {
        get
        {
            lock (this.gate)
                return this.snapshot;
        }
    }

    public void Start()
    {
        lock (this.gate)
        {
            if (this.disposed || this.started)
                return;

            this.started = true;
            this.stopCts = CancellationTokenSource.CreateLinkedTokenSource(this.externalToken);
            var token = this.stopCts.Token;
            this.workerTask = Task.Run(() => this.RunLoop(token), token);
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            cts = this.stopCts;
            task = this.workerTask;
        }

        if (cts is null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (task is not null)
        {
            _ = task.ContinueWith(
                static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                cts,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        else
        {
            cts.Dispose();
        }
    }

    private async Task RunLoop(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            this.SetSnapshot(new PowerSnapshot(false, false, null, null, "Power telemetry unavailable (non-Windows)."));
            return;
        }

        try
        {
            while (!token.IsCancellationRequested)
            {
                this.PollOnce();
                await Task.Delay(this.pollInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            this.SetSnapshot(new PowerSnapshot(false, false, null, null, "Power telemetry unavailable."));
            this.LogUnavailableOnce(ex.Message);
        }
    }

    private void PollOnce()
    {
        if (!PowerNative.GetSystemPowerStatus(out var status))
        {
            this.SetSnapshot(new PowerSnapshot(false, false, null, null, "System power status unavailable."));
            return;
        }

        var (onBattery, batteryPercent) = PowerTelemetryMath.ParseSystemPowerStatus(
            status.ACLineStatus,
            status.BatteryLifePercent,
            status.BatteryFlag);

        double? dischargeWatts = null;
        if (onBattery)
        {
            try
            {
                var size = (uint)Marshal.SizeOf<PowerNative.SystemBatteryState>();
                var ntStatus = PowerNative.CallNtPowerInformation(
                    PowerNative.SystemBatteryStateInfoLevel,
                    0,
                    0,
                    out var batteryState,
                    size);

                if (ntStatus == 0)
                {
                    dischargeWatts = PowerTelemetryMath.ParseDischargeWatts(
                        batteryState.AcOnLine != 0,
                        batteryState.Discharging != 0,
                        batteryState.Rate);
                }
            }
            catch (Exception ex)
            {
                this.LogUnavailableOnce(ex.Message);
            }
        }

        var summary = PowerTelemetryMath.BuildStatus(onBattery, batteryPercent, dischargeWatts);
        this.SetSnapshot(new PowerSnapshot(
            Available: true,
            OnBattery: onBattery,
            BatteryPercent: batteryPercent,
            SystemDischargeWatts: dischargeWatts,
            Status: summary,
            SampledAtUtc: DateTime.UtcNow));
    }

    private void SetSnapshot(PowerSnapshot next)
    {
        bool changed;
        lock (this.gate)
        {
            changed = (this.snapshot with { SampledAtUtc = null }) != (next with { SampledAtUtc = null });
            this.snapshot = next;
        }

        if (changed)
        {
            try
            {
                this.SnapshotChanged?.Invoke(next);
            }
            catch
            {
                // Keep background monitor resilient against subscriber exceptions.
            }
        }
    }

    private void LogUnavailableOnce(string reason)
    {
        if (this.unavailableLogged)
            return;

        this.unavailableLogged = true;
        this.activity?.Push($"[GPU] Power telemetry fallback: {reason}");
    }

    private static class PowerNative
    {
        public const int SystemBatteryStateInfoLevel = 5;

        [StructLayout(LayoutKind.Sequential)]
        public struct SystemPowerStatus
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SystemBatteryState
        {
            public byte AcOnLine;
            public byte BatteryPresent;
            public byte Charging;
            public byte Discharging;
            public byte Spare0;
            public byte Spare1;
            public byte Spare2;
            public byte Tag;
            public uint MaxCapacity;
            public uint RemainingCapacity;
            public int Rate;
            public uint EstimatedTime;
            public uint DefaultAlert1;
            public uint DefaultAlert2;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

        [DllImport("powrprof.dll")]
        public static extern int CallNtPowerInformation(
            int informationLevel,
            nint inputBuffer,
            uint inputBufferLength,
            out SystemBatteryState outputBuffer,
            uint outputBufferLength);
    }
}
