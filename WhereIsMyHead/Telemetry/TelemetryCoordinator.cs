using System;
using WhereIsMyHead.Gpu;

namespace WhereIsMyHead.Telemetry;

/// <summary>
/// Combines DXGI VRAM telemetry, background PDH 3D GPU %, and rolling FPS into a cached 1/sec <see cref="TelemetrySnapshot"/>.
/// <see cref="OnFrameworkUpdate(TimeSpan)"/> is strictly O(1) and performs zero PDH calls.
/// </summary>
internal sealed class TelemetryCoordinator : IDisposable
{
    private static readonly TimeSpan PublishInterval = TimeSpan.FromSeconds(1);

    private readonly object gate = new();
    private readonly GpuTelemetryService vramService;
    private readonly GpuEngineMonitor gpuMonitor;
    private readonly FpsTracker fpsTracker;

    private GpuTelemetrySnapshot latestVram;
    private GpuEngineSnapshot latestGpu;
    private DateTime? savingStartedUtc;
    private DateTime lastPublishUtc = DateTime.MinValue;
    private TelemetrySnapshot snapshot = TelemetrySnapshot.Empty;
    private bool disposed;

    public TelemetryCoordinator(
        GpuTelemetryService vramService,
        GpuEngineMonitor gpuMonitor,
        FpsTracker? fpsTracker = null)
    {
        this.vramService = vramService ?? throw new ArgumentNullException(nameof(vramService));
        this.gpuMonitor = gpuMonitor ?? throw new ArgumentNullException(nameof(gpuMonitor));
        this.fpsTracker = fpsTracker ?? new FpsTracker();

        this.latestVram = vramService.Snapshot;
        this.latestGpu = gpuMonitor.Snapshot;
        this.snapshot = TelemetrySnapshot.Build(this.latestGpu, this.fpsTracker.Snapshot, this.latestVram, null, DateTime.UtcNow);

        vramService.SnapshotChanged += this.OnVramChanged;
        gpuMonitor.SnapshotChanged += this.OnGpuChanged;
    }

    public event Action<TelemetrySnapshot>? SnapshotChanged;

    public TelemetrySnapshot Snapshot
    {
        get
        {
            lock (this.gate)
                return this.snapshot;
        }
    }

    public FpsTracker FpsTracker => this.fpsTracker;

    public void OnFrameworkUpdate(TimeSpan updateDelta) =>
        this.OnFrameworkUpdate(updateDelta, DateTime.UtcNow);

    public void OnFrameworkUpdate(TimeSpan updateDelta, DateTime utcNow)
    {
        if (this.disposed)
            return;

        var fpsUpdated = this.fpsTracker.RecordFrame(updateDelta, utcNow);

        bool shouldPublish;
        lock (this.gate)
        {
            shouldPublish = fpsUpdated ||
                this.lastPublishUtc == DateTime.MinValue ||
                (utcNow - this.lastPublishUtc) >= PublishInterval;
        }

        if (shouldPublish)
            this.RebuildAndPublish(utcNow);
    }

    public void SetSavingStartedUtc(DateTime? utcNow)
    {
        bool changed;
        lock (this.gate)
        {
            changed = this.savingStartedUtc != utcNow;
            this.savingStartedUtc = utcNow;
        }

        if (changed)
            this.RebuildAndPublish(DateTime.UtcNow);
    }

    public void RefreshNow(DateTime? utcNow = null) =>
        this.RebuildAndPublish(utcNow ?? DateTime.UtcNow);

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
        }

        this.vramService.SnapshotChanged -= this.OnVramChanged;
        this.gpuMonitor.SnapshotChanged -= this.OnGpuChanged;
    }

    private void OnVramChanged(GpuTelemetrySnapshot vram)
    {
        lock (this.gate)
            this.latestVram = vram;
    }

    private void OnGpuChanged(GpuEngineSnapshot gpu)
    {
        lock (this.gate)
            this.latestGpu = gpu;
    }

    private void RebuildAndPublish(DateTime utcNow)
    {
        TelemetrySnapshot next;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            next = TelemetrySnapshot.Build(
                this.latestGpu,
                this.fpsTracker.Snapshot,
                this.latestVram,
                this.savingStartedUtc,
                utcNow);
            this.snapshot = next;
            this.lastPublishUtc = utcNow;
        }

        try
        {
            this.SnapshotChanged?.Invoke(next);
        }
        catch
        {
            // Keep telemetry publication resilient against subscriber exceptions.
        }
    }
}
