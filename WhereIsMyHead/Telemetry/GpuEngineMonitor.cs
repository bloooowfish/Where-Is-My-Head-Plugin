using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Telemetry;

internal readonly record struct GpuEngineSnapshot(
    bool Available,
    double? UtilizationPercent,
    int InstanceCount,
    string Status,
    DateTime? SampledAtUtc = null);

/// <summary>
/// Background-thread Windows PDH monitor that polls only the current process's 3D GPU Engine instances.
/// Never blocks Framework.Update or the render thread.
/// </summary>
internal sealed class GpuEngineMonitor : IDisposable
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EmptyRetryInterval = TimeSpan.FromSeconds(6);

    private readonly CancellationToken externalToken;
    private readonly int processId;
    private readonly TimeSpan pollInterval;
    private readonly TimeSpan refreshInterval;
    private readonly PluginLogBuffer? activity;
    private readonly object gate = new();

    private CancellationTokenSource? stopCts;
    private Task? workerTask;
    private bool started;
    private bool disposed;
    private bool unavailableLogged;
    private GpuEngineSnapshot snapshot = new(false, null, 0, "Waiting to start.");

    public GpuEngineMonitor(
        CancellationToken externalToken,
        int? processId = null,
        TimeSpan? pollInterval = null,
        TimeSpan? refreshInterval = null,
        PluginLogBuffer? activity = null)
    {
        this.externalToken = externalToken;
        this.processId = processId ?? Environment.ProcessId;
        this.pollInterval = pollInterval is { } pi && pi > TimeSpan.Zero ? pi : DefaultPollInterval;
        this.refreshInterval = refreshInterval is { } ri && ri > TimeSpan.Zero ? ri : DefaultRefreshInterval;
        this.activity = activity;
    }

    /// <summary>
    /// Raised on the background monitor thread whenever snapshot content changes.
    /// Subscribers must be thread-safe.
    /// </summary>
    public event Action<GpuEngineSnapshot>? SnapshotChanged;

    public GpuEngineSnapshot Snapshot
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
            this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "PDH unavailable (non-Windows)."));
            return;
        }

        nint queryHandle = 0;
        var counters = new List<nint>();
        var subscribedPaths = new List<string>();
        var sampleBuffer = new List<double>();
        var wildcard = GpuMetricsMath.BuildPdhWildcardQuery(this.processId);
        var nextRefreshUtc = DateTime.MinValue;
        var hasBaseline = false;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                if (queryHandle == 0 || now >= nextRefreshUtc)
                {
                    var previousQuery = queryHandle;
                    if (!this.TryRefreshQuery(wildcard, ref queryHandle, counters, subscribedPaths, ref hasBaseline, out var status))
                    {
                        this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, status));
                        nextRefreshUtc = now + (status.StartsWith("No 3D", StringComparison.Ordinal) ? EmptyRetryInterval : this.refreshInterval);
                        await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
                        continue;
                    }

                    nextRefreshUtc = now + this.refreshInterval;
                    // When a new query was just opened and primed, wait one poll interval for a real rate delta.
                    if (queryHandle != previousQuery && hasBaseline)
                    {
                        await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
                        continue;
                    }
                }

                if (counters.Count == 0)
                {
                    this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "No 3D GPU engine instances for this process."));
                    await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
                    continue;
                }

                var collectStatus = PdhNative.PdhCollectQueryData(queryHandle);
                if (collectStatus != PdhNative.ErrorSuccess)
                {
                    CloseQuery(ref queryHandle, counters, subscribedPaths, ref hasBaseline);
                    this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "PDH query collection failed."));
                    nextRefreshUtc = DateTime.UtcNow + EmptyRetryInterval;
                    await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
                    continue;
                }

                if (!hasBaseline)
                {
                    hasBaseline = true;
                    await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
                    continue;
                }

                sampleBuffer.Clear();
                for (var i = 0; i < counters.Count; i++)
                {
                    var getStatus = PdhNative.PdhGetFormattedCounterValue(
                        counters[i],
                        PdhNative.PdhFmtDouble | PdhNative.PdhFmtNocap100,
                        out _,
                        out var value);

                    if (getStatus == PdhNative.ErrorSuccess &&
                        (value.CStatus == PdhNative.PdhCstatusValidData || value.CStatus == PdhNative.PdhCstatusNewData) &&
                        double.IsFinite(value.DoubleValue))
                    {
                        sampleBuffer.Add(value.DoubleValue);
                    }
                }

                var maxUtil = GpuMetricsMath.ComputeMaxUtilization(sampleBuffer);
                if (maxUtil is null)
                {
                    this.SetSnapshot(new GpuEngineSnapshot(false, null, counters.Count, "Waiting for valid 3D GPU sample."));
                }
                else
                {
                    this.SetSnapshot(new GpuEngineSnapshot(
                        Available: true,
                        UtilizationPercent: maxUtil.Value,
                        InstanceCount: counters.Count,
                        Status: "OK",
                        SampledAtUtc: DateTime.UtcNow));
                }

                await DelaySafely(this.pollInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (DllNotFoundException ex)
        {
            this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "PDH library unavailable."));
            this.LogUnavailableOnce(ex.Message);
        }
        catch (EntryPointNotFoundException ex)
        {
            this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "PDH entry point unavailable."));
            this.LogUnavailableOnce(ex.Message);
        }
        catch (Exception ex)
        {
            this.SetSnapshot(new GpuEngineSnapshot(false, null, 0, "GPU 3D monitor unavailable."));
            this.LogUnavailableOnce(ex.Message);
        }
        finally
        {
            CloseQuery(ref queryHandle, counters, subscribedPaths, ref hasBaseline);
        }
    }

    private bool TryRefreshQuery(
        string wildcard,
        ref nint queryHandle,
        List<nint> counters,
        List<string> subscribedPaths,
        ref bool hasBaseline,
        out string status)
    {
        var expanded = this.ExpandMatching3DPaths(wildcard, out status);
        if (expanded is null)
        {
            CloseQuery(ref queryHandle, counters, subscribedPaths, ref hasBaseline);
            return false;
        }

        if (expanded.Count == 0)
        {
            CloseQuery(ref queryHandle, counters, subscribedPaths, ref hasBaseline);
            status = "No 3D GPU engine instances for this process.";
            return false;
        }

        if (queryHandle != 0 && ListsEqual(subscribedPaths, expanded))
        {
            status = "OK";
            return true;
        }

        CloseQuery(ref queryHandle, counters, subscribedPaths, ref hasBaseline);

        var openStatus = PdhNative.PdhOpenQueryW(null, 0, out var newQuery);
        if (openStatus != PdhNative.ErrorSuccess || newQuery == 0)
        {
            status = "PDH query open failed.";
            return false;
        }

        var newCounters = new List<nint>(expanded.Count);
        var addedPaths = new List<string>(expanded.Count);
        for (var i = 0; i < expanded.Count; i++)
        {
            var path = expanded[i];
            if (PdhNative.PdhAddEnglishCounterW(newQuery, path, 0, out var counter) == PdhNative.ErrorSuccess && counter != 0)
            {
                newCounters.Add(counter);
                addedPaths.Add(path);
            }
        }

        if (newCounters.Count == 0)
        {
            _ = PdhNative.PdhCloseQuery(newQuery);
            status = "No 3D GPU engine counters could be added.";
            return false;
        }

        queryHandle = newQuery;
        counters.AddRange(newCounters);
        subscribedPaths.AddRange(addedPaths);

        // Prime rate counters immediately so the next scheduled poll yields a real sample.
        if (PdhNative.PdhCollectQueryData(queryHandle) == PdhNative.ErrorSuccess)
            hasBaseline = true;

        status = "OK";
        return true;
    }

    private unsafe List<string>? ExpandMatching3DPaths(string wildcard, out string status)
    {
        uint requiredLength = 0;
        var probeStatus = PdhNative.PdhExpandWildCardPathW(null, wildcard, null, ref requiredLength, 0);
        if (probeStatus != PdhNative.ErrorSuccess && probeStatus != PdhNative.PdhMoreData)
        {
            status = "PDH wildcard expansion unavailable.";
            return null;
        }

        if (requiredLength == 0)
        {
            status = "No 3D GPU engine instances for this process.";
            return new List<string>(0);
        }

        var buffer = new char[requiredLength];
        fixed (char* ptr = buffer)
        {
            var expandStatus = PdhNative.PdhExpandWildCardPathW(null, wildcard, ptr, ref requiredLength, 0);
            if (expandStatus != PdhNative.ErrorSuccess)
            {
                status = "PDH wildcard expansion failed.";
                return null;
            }
        }

        var matches = new List<string>();
        var idx = 0;
        var limit = Math.Min((int)requiredLength, buffer.Length);
        while (idx < limit && buffer[idx] != '\0')
        {
            var end = idx;
            while (end < limit && buffer[end] != '\0')
                end++;

            var path = new string(buffer, idx, end - idx);
            if (GpuMetricsMath.IsMatchingPid3DEngineInstance(path, this.processId))
                matches.Add(path);

            idx = end + 1;
        }

        matches.Sort(StringComparer.OrdinalIgnoreCase);
        status = "OK";
        return matches;
    }

    private static void CloseQuery(
        ref nint queryHandle,
        List<nint> counters,
        List<string> subscribedPaths,
        ref bool hasBaseline)
    {
        counters.Clear();
        subscribedPaths.Clear();
        hasBaseline = false;

        if (queryHandle == 0)
            return;

        var handle = queryHandle;
        queryHandle = 0;
        try
        {
            _ = PdhNative.PdhCloseQuery(handle);
        }
        catch
        {
            // Ignore cleanup failures during shutdown.
        }
    }

    private static bool ListsEqual(List<string> a, List<string> b)
    {
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static async Task DelaySafely(TimeSpan delay, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return;

        await Task.Delay(delay, token).ConfigureAwait(false);
    }

    private void SetSnapshot(GpuEngineSnapshot next)
    {
        GpuEngineSnapshot previous;
        bool changed;
        lock (this.gate)
        {
            previous = this.snapshot;
            changed = (previous with { SampledAtUtc = null }) != (next with { SampledAtUtc = null });
            this.snapshot = next;
        }

        if (previous.Available != next.Available || !string.Equals(previous.Status, next.Status, StringComparison.Ordinal))
            this.activity?.Push($"[GPU] 3D monitor {(next.Available ? "available" : "unavailable")}: {next.Status}");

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
        this.activity?.Push($"[GPU] PDH 3D monitor fallback: {reason}");
    }

    private static unsafe class PdhNative
    {
        public const int ErrorSuccess = 0;
        public const int PdhMoreData = unchecked((int)0x800007D2);
        public const uint PdhCstatusValidData = 0x00000000;
        public const uint PdhCstatusNewData = 0x00000001;
        public const uint PdhFmtDouble = 0x00000200;
        public const uint PdhFmtNocap100 = 0x00008000;

        [StructLayout(LayoutKind.Explicit)]
        public struct PdhFmtCounterValue
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double DoubleValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int PdhOpenQueryW(string? szDataSource, nint dwUserData, out nint phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int PdhAddEnglishCounterW(nint hQuery, string szFullCounterPath, nint dwUserData, out nint phCounter);

        [DllImport("pdh.dll", ExactSpelling = true)]
        public static extern int PdhCollectQueryData(nint hQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        public static extern int PdhExpandWildCardPathW(
            string? szDataSource,
            string szWildCardPath,
            char* mszExpandedPathList,
            ref uint pcchPathListLength,
            uint dwFlags);

        [DllImport("pdh.dll", ExactSpelling = true)]
        public static extern int PdhGetFormattedCounterValue(
            nint hCounter,
            uint dwFormat,
            out uint lpdwType,
            out PdhFmtCounterValue pValue);

        [DllImport("pdh.dll", ExactSpelling = true)]
        public static extern int PdhCloseQuery(nint hQuery);
    }
}
