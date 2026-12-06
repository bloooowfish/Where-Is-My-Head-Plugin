using System;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;

namespace WhereIsMyHead.Ui;

internal sealed class DtrVramEntry : IDisposable
{
    private const string Title = "WhereIsMyHead.Vram";
    private readonly IDtrBarEntry entry;
    private readonly GpuTelemetryService telemetry;
    private readonly World3DHookController world3D;
    private GpuTelemetrySnapshot lastSnapshot;
    private bool worldSuppressed;
    private DateTime? lastTrimUtc;
    private bool disposed;

    public DtrVramEntry(
        GpuTelemetryService telemetry,
        World3DHookController world3D,
        Configuration configuration,
        Action toggleWindow)
    {
        this.telemetry = telemetry;
        this.world3D = world3D;
        this.entry = PluginServices.DtrBar.Get(Title);
        this.entry.Shown = configuration.ShowDtrVram;
        // 서버 정보 바는 게임 2D UI의 일부라 Game 2D UI OFF 상태에서는 보이지 않는다. 복구 수단이 아닌 편의 기능이다.
        this.entry.OnClick = interaction =>
        {
            if (interaction.ClickType == MouseClickType.Left)
                toggleWindow();
        };
        telemetry.SnapshotChanged += this.OnSnapshotChanged;
        telemetry.TrimRequested += this.OnTrimRequested;
        PluginServices.Framework.Update += this.OnFrameworkUpdate;
        this.Update(telemetry.Snapshot, force: true);
    }

    public void SetVisible(bool visible)
    {
        if (!this.disposed)
            this.entry.Shown = visible;
    }

    public void SetWorldSuppressed(bool suppressed)
    {
        if (this.worldSuppressed == suppressed)
            return;

        this.worldSuppressed = suppressed;
        this.UpdateTooltip();
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.telemetry.SnapshotChanged -= this.OnSnapshotChanged;
        this.telemetry.TrimRequested -= this.OnTrimRequested;
        PluginServices.Framework.Update -= this.OnFrameworkUpdate;
        this.entry.Remove();
    }

    private void OnSnapshotChanged(GpuTelemetrySnapshot snapshot) => this.Update(snapshot, force: false);

    private void OnTrimRequested()
    {
        this.lastTrimUtc = DateTime.UtcNow;
        this.UpdateTooltip();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        _ = framework;
        this.SetWorldSuppressed(this.world3D.Status.ShouldUseWorld3DClearOnly);
    }

    private void Update(GpuTelemetrySnapshot snapshot, bool force)
    {
        if (this.disposed || (!force && snapshot.Equals(this.lastSnapshot)))
            return;

        this.lastSnapshot = snapshot;
        var text = snapshot.Available
            ? $"VRAM: {snapshot.VramMb:N0} / {snapshot.BudgetMb:N0} MB"
            : "VRAM: --";
        this.entry.Text = new SeStringBuilder().Append(text).Build();
        this.UpdateTooltip();
    }

    private void UpdateTooltip()
    {
        if (this.disposed)
            return;

        var builder = new SeStringBuilder();
        builder.Append("VRAM usage / DXGI budget\n");
        builder.Append(this.lastSnapshot.Status);
        if (this.worldSuppressed)
            builder.Append("\n3D world suppression policy ready");
        if (this.lastTrimUtc is { } trimTime)
            builder.Append($"\nLast trim request: {trimTime.ToLocalTime():HH:mm:ss}");
        builder.Append("\nClick to toggle the Where Is My Head window.");
        this.entry.Tooltip = builder.Build();
    }
}
