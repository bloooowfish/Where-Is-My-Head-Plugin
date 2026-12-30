using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Telemetry;

internal readonly record struct NvmlPowerSnapshot(
    bool Enabled,
    bool Available,
    double? BoardPowerWatts,
    uint? TemperatureCelsius,
    string Status,
    DateTime? SampledAtUtc = null);

/// <summary>
/// Pure formatting helpers for optional NVML GPU board power telemetry.
/// Always labeled honestly as GPU board power (includes other apps).
/// </summary>
internal static class NvmlPowerMath
{
    public static double? MilliWattsToWatts(uint milliWatts)
    {
        if (milliWatts == 0)
            return null;

        var watts = milliWatts / 1000.0;
        return double.IsFinite(watts) && watts > 0.0 ? watts : null;
    }

    public static string? FormatBoardPower(double? watts, uint? temperatureCelsius)
    {
        var hasWatts = watts is { } w && double.IsFinite(w) && w > 0.0;
        var hasTemp = temperatureCelsius is { } t && t > 0;

        if (hasWatts && hasTemp)
        {
            var roundedW = (int)Math.Round(watts!.Value, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture, $"GPU board {roundedW} W · {temperatureCelsius!.Value}°C");
        }

        if (hasWatts)
        {
            var roundedW = (int)Math.Round(watts!.Value, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture, $"GPU board {roundedW} W");
        }

        if (hasTemp)
            return string.Create(CultureInfo.InvariantCulture, $"GPU {temperatureCelsius!.Value}°C");

        return null;
    }
}

/// <summary>
/// Opt-in (default OFF) background NVML monitor loaded dynamically via <see cref="NativeLibrary.TryLoad"/>.
/// Silently degrades on AMD/Intel or systems without nvml.dll.
/// </summary>
internal sealed class NvmlPowerProvider : IDisposable
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);
    private const int NvmlSuccess = 0;
    private const int NvmlTemperatureGpu = 0;

    private readonly CancellationToken externalToken;
    private readonly TimeSpan pollInterval;
    private readonly PluginLogBuffer? activity;
    private readonly object gate = new();

    private CancellationTokenSource? activeCts;
    private Task? activeTask;
    private Task? lastTask;
    private long generation;
    private bool enabled;
    private bool disposed;
    private bool unavailableLogged;
    private NvmlPowerSnapshot snapshot = new(false, false, null, null, "Disabled (opt-in).");

    public NvmlPowerProvider(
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
    public event Action<NvmlPowerSnapshot>? SnapshotChanged;

    public NvmlPowerSnapshot Snapshot
    {
        get
        {
            lock (this.gate)
                return this.snapshot;
        }
    }

    public bool IsEnabled
    {
        get
        {
            lock (this.gate)
                return this.enabled;
        }
    }

    public void SetEnabled(bool enable)
    {
        CancellationTokenSource? toCancel = null;
        Task? previousTask = null;
        NvmlPowerSnapshot? notifySnapshot = null;

        lock (this.gate)
        {
            if (this.disposed || this.enabled == enable)
                return;

            this.enabled = enable;
            var gen = ++this.generation;
            toCancel = this.activeCts;
            previousTask = this.activeTask;
            this.activeCts = null;
            this.activeTask = null;

            var next = enable
                ? new NvmlPowerSnapshot(true, false, null, null, "Initializing NVML...")
                : new NvmlPowerSnapshot(false, false, null, null, "Disabled (opt-in).");
            if ((this.snapshot with { SampledAtUtc = null }) != (next with { SampledAtUtc = null }))
            {
                this.snapshot = next;
                notifySnapshot = next;
            }

            if (enable)
            {
                var newCts = CancellationTokenSource.CreateLinkedTokenSource(this.externalToken);
                this.activeCts = newCts;
                var token = newCts.Token;
                var waitBeforeStart = this.lastTask;
                // Omit scheduling token so rapid true -> false -> true still awaits previousTask cleanly.
                var nextTask = Task.Run(() => this.RunLoopAsync(token, waitBeforeStart, gen));
                this.activeTask = nextTask;
                this.lastTask = nextTask;
            }
        }

        CancelAndScheduleDispose(toCancel, previousTask);

        if (notifySnapshot is { } changedSnapshot)
            this.RaiseSnapshotChanged(changedSnapshot);
    }

    public void Dispose()
    {
        CancellationTokenSource? toCancel;
        Task? task;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            this.enabled = false;
            this.generation++;
            toCancel = this.activeCts;
            task = this.activeTask;
            this.activeCts = null;
            this.activeTask = null;
        }

        CancelAndScheduleDispose(toCancel, task);
    }

    private static void CancelAndScheduleDispose(CancellationTokenSource? cts, Task? task)
    {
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

    private async Task RunLoopAsync(CancellationToken token, Task? previousTask, long runGeneration)
    {
        if (previousTask is not null)
        {
            try
            {
                await previousTask.ConfigureAwait(false);
            }
            catch
            {
                // Previous shutdown completed.
            }
        }

        if (token.IsCancellationRequested)
            return;

        if (!OperatingSystem.IsWindows())
        {
            this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML unavailable (non-Windows)."));
            return;
        }

        nint libraryHandle = 0;
        var initialized = false;
        NvmlFunctions funcs = default;

        try
        {
            if (!NativeLibrary.TryLoad("nvml.dll", out libraryHandle) || libraryHandle == 0)
            {
                this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML not found (NVIDIA driver required)."));
                this.LogUnavailableOnce("nvml.dll not found.");
                return;
            }

            if (!TryResolveFunctions(libraryHandle, out funcs))
            {
                this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML entry points unavailable."));
                this.LogUnavailableOnce("Required NVML exports missing.");
                return;
            }

            if (CallInit(funcs) != NvmlSuccess)
            {
                this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML initialization failed."));
                this.LogUnavailableOnce("nvmlInit failed.");
                return;
            }

            initialized = true;

            if (!TryGetDevice0(funcs, out var deviceHandle) || deviceHandle == 0)
            {
                this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML GPU device 0 unavailable."));
                this.LogUnavailableOnce("nvmlDeviceGetHandleByIndex(0) failed.");
                return;
            }

            while (!token.IsCancellationRequested)
            {
                var watts = TryReadPowerWatts(funcs, deviceHandle);
                var temp = TryReadTemperatureC(funcs, deviceHandle);

                if (watts is null && temp is null)
                {
                    this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(
                        Enabled: true,
                        Available: false,
                        BoardPowerWatts: null,
                        TemperatureCelsius: null,
                        Status: "NVML sensors unavailable."));
                }
                else
                {
                    this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(
                        Enabled: true,
                        Available: true,
                        BoardPowerWatts: watts,
                        TemperatureCelsius: temp,
                        Status: "GPU board power (includes other apps)",
                        SampledAtUtc: DateTime.UtcNow));
                }

                await Task.Delay(this.pollInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal disable/shutdown.
        }
        catch (Exception ex)
        {
            this.SetWorkerSnapshot(runGeneration, token, new NvmlPowerSnapshot(true, false, null, null, "NVML monitor unavailable."));
            this.LogUnavailableOnce(ex.Message);
        }
        finally
        {
            if (initialized && funcs.Shutdown != 0)
            {
                try
                {
                    CallShutdown(funcs);
                }
                catch
                {
                    // Ignore shutdown failures.
                }
            }

            if (libraryHandle != 0)
            {
                try
                {
                    NativeLibrary.Free(libraryHandle);
                }
                catch
                {
                    // Ignore free failures.
                }
            }
        }
    }

    private void SetWorkerSnapshot(long runGeneration, CancellationToken token, NvmlPowerSnapshot next)
    {
        bool changed;
        lock (this.gate)
        {
            if (this.disposed || !this.enabled || this.generation != runGeneration || token.IsCancellationRequested)
                return;

            changed = (this.snapshot with { SampledAtUtc = null }) != (next with { SampledAtUtc = null });
            this.snapshot = next;
        }

        if (changed)
            this.RaiseSnapshotChanged(next);
    }

    private void RaiseSnapshotChanged(NvmlPowerSnapshot next)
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

    private void LogUnavailableOnce(string reason)
    {
        if (this.unavailableLogged)
            return;

        this.unavailableLogged = true;
        this.activity?.Push($"[GPU] NVML fallback: {reason}");
    }

    private static bool TryResolveFunctions(nint handle, out NvmlFunctions funcs)
    {
        funcs = default;

        if (!NativeLibrary.TryGetExport(handle, "nvmlInit_v2", out funcs.Init) &&
            !NativeLibrary.TryGetExport(handle, "nvmlInit", out funcs.Init))
            return false;

        if (!NativeLibrary.TryGetExport(handle, "nvmlShutdown", out funcs.Shutdown))
            return false;

        if (!NativeLibrary.TryGetExport(handle, "nvmlDeviceGetHandleByIndex_v2", out funcs.GetDeviceByIndex) &&
            !NativeLibrary.TryGetExport(handle, "nvmlDeviceGetHandleByIndex", out funcs.GetDeviceByIndex))
            return false;

        _ = NativeLibrary.TryGetExport(handle, "nvmlDeviceGetPowerUsage", out funcs.GetPowerUsage);
        _ = NativeLibrary.TryGetExport(handle, "nvmlDeviceGetTemperature", out funcs.GetTemperature);

        return funcs.GetPowerUsage != 0 || funcs.GetTemperature != 0;
    }

    private static unsafe int CallInit(NvmlFunctions funcs)
    {
        var fn = (delegate* unmanaged[Cdecl]<int>)funcs.Init;
        return fn();
    }

    private static unsafe void CallShutdown(NvmlFunctions funcs)
    {
        var fn = (delegate* unmanaged[Cdecl]<int>)funcs.Shutdown;
        _ = fn();
    }

    private static unsafe bool TryGetDevice0(NvmlFunctions funcs, out nint deviceHandle)
    {
        nint handle = 0;
        var fn = (delegate* unmanaged[Cdecl]<uint, nint*, int>)funcs.GetDeviceByIndex;
        var result = fn(0, &handle);
        deviceHandle = handle;
        return result == NvmlSuccess;
    }

    private static unsafe double? TryReadPowerWatts(NvmlFunctions funcs, nint deviceHandle)
    {
        if (funcs.GetPowerUsage == 0)
            return null;

        uint milliWatts = 0;
        var fn = (delegate* unmanaged[Cdecl]<nint, uint*, int>)funcs.GetPowerUsage;
        return fn(deviceHandle, &milliWatts) == NvmlSuccess
            ? NvmlPowerMath.MilliWattsToWatts(milliWatts)
            : null;
    }

    private static unsafe uint? TryReadTemperatureC(NvmlFunctions funcs, nint deviceHandle)
    {
        if (funcs.GetTemperature == 0)
            return null;

        uint tempC = 0;
        var fn = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)funcs.GetTemperature;
        return fn(deviceHandle, NvmlTemperatureGpu, &tempC) == NvmlSuccess && tempC > 0
            ? tempC
            : null;
    }

    private struct NvmlFunctions
    {
        public nint Init;
        public nint Shutdown;
        public nint GetDeviceByIndex;
        public nint GetPowerUsage;
        public nint GetTemperature;
    }
}
