using System;
using System.Threading;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;

namespace WhereIsMyHead.Ui;

// Event-driven server info bar entry backed by TelemetryCoordinator (no per-frame polling).
// Safe against DecisionChanged/StateChanged/SnapshotChanged firing on non-framework threads.
internal sealed class DtrVramEntry : IDisposable
{
    private const string Title = "WhereIsMyHead.Vram";

    private readonly object gate = new();
    private readonly IDtrBarEntry entry;
    private readonly GpuTelemetryService vramTelemetry;
    private readonly TelemetryCoordinator telemetryCoordinator;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly Action<PolicyDecision> decisionHandler;
    private readonly Action stateHandler;
    private readonly Action<TelemetrySnapshot> snapshotHandler;
    private TelemetrySnapshot lastSnapshot;
    private PolicyDecision lastDecision;
    private DtrDisplayMode displayMode;
    private DateTime? lastTrimUtc;
    private int refreshPending;
    private volatile bool disposed;

    public DtrVramEntry(
        GpuTelemetryService vramTelemetry,
        TelemetryCoordinator telemetryCoordinator,
        RenderPolicyCoordinator coordinator,
        Configuration configuration,
        Action toggleWindow,
        Action toggleSaving)
    {
        this.vramTelemetry = vramTelemetry;
        this.telemetryCoordinator = telemetryCoordinator;
        this.coordinator = coordinator;
        this.displayMode = configuration.ShowDtrVram && configuration.DtrDisplayMode == DtrDisplayMode.Hidden
            ? DtrDisplayMode.VramOnly
            : (configuration.ShowDtrVram ? configuration.DtrDisplayMode : DtrDisplayMode.Hidden);
        this.lastSnapshot = telemetryCoordinator.Snapshot;
        this.lastDecision = coordinator.CurrentDecision;

        this.entry = PluginServices.DtrBar.Get(Title);
        this.entry.Shown = this.displayMode != DtrDisplayMode.Hidden;
        // 서버 정보 바는 게임 2D UI의 일부라 Game 2D UI OFF 상태에서는 보이지 않는다.
        this.entry.OnClick = interaction =>
        {
            if (interaction.ClickType == MouseClickType.Left)
                toggleWindow();
            else if (interaction.ClickType == MouseClickType.Right)
                toggleSaving();
        };

        this.decisionHandler = this.OnDecisionChanged;
        this.stateHandler = this.OnStateChanged;
        this.snapshotHandler = this.OnSnapshotChanged;

        vramTelemetry.TrimRequested += this.OnTrimRequested;
        telemetryCoordinator.SnapshotChanged += this.snapshotHandler;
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

    public void RefreshLanguage() => this.ScheduleRefresh();

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.vramTelemetry.TrimRequested -= this.OnTrimRequested;
        this.telemetryCoordinator.SnapshotChanged -= this.snapshotHandler;
        this.coordinator.DecisionChanged -= this.decisionHandler;
        this.coordinator.StateChanged -= this.stateHandler;
        this.entry.Remove();
    }

    private void OnSnapshotChanged(TelemetrySnapshot snapshot)
    {
        _ = snapshot;
        if (this.disposed)
            return;

        lock (this.gate)
            this.lastSnapshot = this.telemetryCoordinator.Snapshot;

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
        TelemetrySnapshot snapshot;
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
        var preset = decision.EffectivePolicy.MatchPreset();
        var presetLabel = DiagnosticPresentation.PresetLabel(preset);
        var text = mode switch
        {
            DtrDisplayMode.VramOnly => snapshot.VramAvailable
                ? $"VRAM: {snapshot.VramMb:N0} / {snapshot.VramBudgetMb:N0} MB"
                : "VRAM: --",
            DtrDisplayMode.StatusOnly => $"WIMH: {statusLabel}",
            DtrDisplayMode.Detailed => $"WIMH [{statusLabel}] {snapshot.PrimaryText} · {snapshot.SecondaryText}",
            _ => decision.IsAnySuppressed
                ? $"WIMH {presetLabel} · {snapshot.DtrCompactText}"
                : $"WIMH · {snapshot.DtrCompactText}",
        };

        this.entry.Text = new SeStringBuilder().Append(text).Build();

        var autoState = this.coordinator.GetAutomationUiState();
        var tooltip = new SeStringBuilder();
        tooltip.Append(Loc.Tf("dtr.title_fmt", statusLabel) + "\n");
        tooltip.Append(Loc.Tf("dtr.policy_line", DiagnosticPresentation.LocalizedStatusHeadline(in decision, in autoState)) + "\n");
        tooltip.Append(Loc.Tf("dtr.gpu_line", snapshot.GpuAvailable ? GpuMetricsMath.FormatGpuPercent(snapshot.GpuPercent) : "--") + "\n");
        tooltip.Append(Loc.Tf("dtr.fps_line", snapshot.FpsAvailable ? GpuMetricsMath.FormatFps(snapshot.Fps) : "--") + "\n");
        tooltip.Append(Loc.Tf("dtr.vram_line", snapshot.SecondaryText) + "\n");
        if (trimTime is { } t)
            tooltip.Append(Loc.Tf("dtr.last_trim", t.ToLocalTime().ToString("HH:mm:ss")) + "\n");
        tooltip.Append(Loc.T("dtr.left_right_hint"));
        this.entry.Tooltip = tooltip.Build();
    }
}
