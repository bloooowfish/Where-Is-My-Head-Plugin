using System;
using System.Threading;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

// Event-driven server info bar entry (no per-frame Framework.Update polling).
// Safe against DecisionChanged/StateChanged firing on the render thread during hook quarantine.
internal sealed class DtrVramEntry : IDisposable
{
    private const string Title = "WhereIsMyHead.Vram";

    private readonly object gate = new();
    private readonly IDtrBarEntry entry;
    private readonly GpuTelemetryService telemetry;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly Action<PolicyDecision> decisionHandler;
    private readonly Action stateHandler;
    private GpuTelemetrySnapshot lastSnapshot;
    private PolicyDecision lastDecision;
    private DtrDisplayMode displayMode;
    private DateTime? lastTrimUtc;
    private int refreshPending;
    private volatile bool disposed;

    public DtrVramEntry(
        GpuTelemetryService telemetry,
        RenderPolicyCoordinator coordinator,
        Configuration configuration,
        Action toggleWindow)
    {
        this.telemetry = telemetry;
        this.coordinator = coordinator;
        this.displayMode = configuration.ShowDtrVram && configuration.DtrDisplayMode == DtrDisplayMode.Hidden
            ? DtrDisplayMode.Compact
            : (configuration.ShowDtrVram ? configuration.DtrDisplayMode : DtrDisplayMode.Hidden);
        this.lastSnapshot = telemetry.Snapshot;
        this.lastDecision = coordinator.CurrentDecision;

        this.entry = PluginServices.DtrBar.Get(Title);
        this.entry.Shown = this.displayMode != DtrDisplayMode.Hidden;
        // 서버 정보 바는 게임 2D UI의 일부라 Game 2D UI OFF 상태에서는 보이지 않는다.
        this.entry.OnClick = interaction =>
        {
            if (interaction.ClickType == MouseClickType.Left)
            {
                toggleWindow();
            }
            else if (interaction.ClickType == MouseClickType.Right)
            {
                var decision = this.coordinator.CurrentDecision;
                if (decision.IsAnySuppressed)
                    this.coordinator.RestoreAllTemporary(source: "dtr");
                else if (this.coordinator.GetManualOverrideSnapshot().IsTemporarilyRestored)
                    this.coordinator.ResumeSaving("dtr");
                else
                    this.coordinator.SetManualArea(RenderArea.World3D, false, "dtr");
            }
        };

        this.decisionHandler = this.OnDecisionChanged;
        this.stateHandler = this.OnStateChanged;

        telemetry.SnapshotChanged += this.OnSnapshotChanged;
        telemetry.TrimRequested += this.OnTrimRequested;
        coordinator.DecisionChanged += this.decisionHandler;
        coordinator.StateChanged += this.stateHandler;

        this.ApplyRender();
    }

    public void SetDisplayMode(DtrDisplayMode mode)
    {
        if (this.disposed)
            return;

        lock (this.gate)
            this.displayMode = mode;

        this.ScheduleRefresh();
    }

    public void SetVisible(bool visible)
    {
        if (this.disposed)
            return;

        lock (this.gate)
        {
            this.displayMode = visible
                ? (this.displayMode == DtrDisplayMode.Hidden ? DtrDisplayMode.Compact : this.displayMode)
                : DtrDisplayMode.Hidden;
        }

        this.ScheduleRefresh();
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.telemetry.SnapshotChanged -= this.OnSnapshotChanged;
        this.telemetry.TrimRequested -= this.OnTrimRequested;
        this.coordinator.DecisionChanged -= this.decisionHandler;
        this.coordinator.StateChanged -= this.stateHandler;
        this.entry.Remove();
    }

    private void OnSnapshotChanged(GpuTelemetrySnapshot snapshot)
    {
        if (this.disposed)
            return;

        lock (this.gate)
            this.lastSnapshot = snapshot;

        this.ScheduleRefresh();
    }

    private void OnTrimRequested()
    {
        if (this.disposed)
            return;

        lock (this.gate)
            this.lastTrimUtc = DateTime.UtcNow;

        this.ScheduleRefresh();
    }

    private void OnDecisionChanged(PolicyDecision decision)
    {
        _ = decision;
        if (this.disposed)
            return;

        lock (this.gate)
            this.lastDecision = this.coordinator.CurrentDecision;

        this.ScheduleRefresh();
    }

    private void OnStateChanged()
    {
        if (this.disposed)
            return;

        lock (this.gate)
            this.lastDecision = this.coordinator.CurrentDecision;

        this.ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (this.disposed)
            return;

        if (Interlocked.Exchange(ref this.refreshPending, 1) != 0)
            return;

        _ = PluginServices.Framework.RunOnFrameworkThread(() =>
        {
            Interlocked.Exchange(ref this.refreshPending, 0);
            if (!this.disposed)
                this.ApplyRender();
        });
    }

    private void ApplyRender()
    {
        GpuTelemetrySnapshot snapshot;
        PolicyDecision decision;
        DtrDisplayMode mode;
        DateTime? trimTime;

        lock (this.gate)
        {
            snapshot = this.lastSnapshot;
            decision = this.lastDecision;
            mode = this.displayMode;
            trimTime = this.lastTrimUtc;
        }

        this.entry.Shown = mode != DtrDisplayMode.Hidden;
        if (mode == DtrDisplayMode.Hidden)
            return;

        var statusLabel = DiagnosticPresentation.OverallStatusLabel(decision.Status);
        var vramShort = snapshot.Available ? $"{snapshot.VramMb:N0} MB" : "--";
        var vramFull = snapshot.Available ? $"{snapshot.VramMb:N0} / {snapshot.BudgetMb:N0} MB" : "--";

        var text = mode switch
        {
            DtrDisplayMode.VramOnly => $"VRAM: {vramShort}",
            DtrDisplayMode.StatusOnly => $"WIMH: {statusLabel}",
            DtrDisplayMode.Detailed => $"WIMH [{statusLabel}] {vramFull}",
            _ => decision.IsAnySuppressed ? $"{statusLabel} · {vramShort}" : $"VRAM: {vramShort}",
        };

        this.entry.Text = new SeStringBuilder().Append(text).Build();

        var tooltip = new SeStringBuilder();
        tooltip.Append($"Where Is My Head — {statusLabel}\n");
        tooltip.Append($"Policy: {decision.Summary}\n");
        tooltip.Append($"VRAM: {vramFull} (DXGI process budget)\n");
        tooltip.Append(snapshot.Status);
        if (trimTime is { } t)
            tooltip.Append($"\nLast trim request: {t.ToLocalTime():HH:mm:ss}");
        tooltip.Append("\nLeft-click: toggle window | Right-click: quick restore/3D off");
        this.entry.Tooltip = tooltip.Build();
    }
}
