using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal sealed class MainWindow
{
    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly GpuTelemetryService telemetry;
    private readonly DtrVramEntry dtr;
    private readonly PluginLogBuffer logBuffer;
    private bool isOpen;
    private bool showAllActivity;

    public MainWindow(
        Configuration configuration,
        RenderHookController renderHooks,
        GpuTelemetryService telemetry,
        DtrVramEntry dtr,
        PluginLogBuffer logBuffer)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.telemetry = telemetry;
        this.dtr = dtr;
        this.logBuffer = logBuffer;
    }

    public void Open() => this.isOpen = true;

    public void Draw()
    {
        if (!this.isOpen)
            return;

        ImGui.SetNextWindowSize(new Vector2(940, 560), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin(UiText.WindowTitle, ref this.isOpen))
        {
            ImGui.End();
            return;
        }

        this.DrawRenderPolicyCheckboxes();
        var gpu = this.telemetry.Snapshot;
        ImGui.TextUnformatted(gpu.Available
            ? $"VRAM usage: {gpu.VramMb:N0} MB / budget: {gpu.BudgetMb:N0} MB"
            : $"VRAM unavailable: {gpu.Status}");
        if (ImGui.Button("Manual DXGI Trim"))
        {
            if (this.telemetry.RequestTrim(out var message))
                this.dtr.RecordTrimRequest();
            this.logBuffer.Push(message);
        }

        ImGui.TextWrapped(UiText.TrimHelp);

        // 한 번의 그리기에서는 각 훅 상태를 한 번만 읽어 같은 값으로 표시한다.
        var world3D = this.renderHooks.World3D.Diagnostics;
        var game2D = this.renderHooks.Game2DUi.Diagnostics;
        var worldSpace = this.renderHooks.WorldSpaceUi.Diagnostics;
        var now = DateTime.UtcNow;
        DrawWarning("3D world", this.configuration.World3DEnabled, world3D);
        DrawWarning("Game 2D UI", this.configuration.Game2DUiEnabled, game2D);
        DrawWarning("World-space UI", this.configuration.WorldSpaceUiEnabled, worldSpace);
        if (DiagnosticPresentation.PolicyMismatch(this.configuration.World3DEnabled, world3D) ||
            DiagnosticPresentation.PolicyMismatch(this.configuration.Game2DUiEnabled, game2D) ||
            DiagnosticPresentation.PolicyMismatch(this.configuration.WorldSpaceUiEnabled, worldSpace))
        {
            if (ImGui.Button("Apply saved settings"))
                this.ApplyRenderPolicy("Saved rendering settings requested.");
        }

        this.DrawSettings();
        if (ImGui.CollapsingHeader("Diagnostics"))
            this.DrawDiagnostics(game2D, worldSpace, world3D, gpu, now);
        if (ImGui.CollapsingHeader("Activity log"))
            this.DrawActivityLog();
        if (ImGui.CollapsingHeader("Developer details"))
        {
            DrawDeveloperDetails("Game 2D UI", game2D);
            DrawDeveloperDetails("World-space UI", worldSpace);
            DrawDeveloperDetails("3D world", world3D);
        }

        ImGui.End();
    }

    private static void DrawWarning(string area, bool requested, HookDiagnosticsSnapshot diagnostics)
    {
        var warning = DiagnosticPresentation.Warning(requested, diagnostics);
        if (warning is not null)
            ImGui.TextWrapped($"Warning - {area}: {warning}");
    }

    private void DrawSettings()
    {
        if (!ImGui.CollapsingHeader("Settings"))
            return;

        var showDtr = this.configuration.ShowDtrVram;
        if (ImGui.Checkbox("Show VRAM in server info bar", ref showDtr))
        {
            this.configuration.ShowDtrVram = showDtr;
            this.configuration.Save();
            this.dtr.SetVisible(showDtr);
            this.logBuffer.Push($"DTR VRAM {(showDtr ? "shown" : "hidden")}");
        }

        var autoApply = this.configuration.AutoApplyAfterLogin;
        if (ImGui.Checkbox("Auto apply after login", ref autoApply))
        {
            this.configuration.AutoApplyAfterLogin = autoApply;
            this.configuration.Save();
            this.logBuffer.Push($"Auto apply after login {(autoApply ? "enabled" : "disabled")}");
        }

        var openOnLogin = this.configuration.OpenOnLogin;
        if (ImGui.Checkbox("Open window on login", ref openOnLogin))
        {
            this.configuration.OpenOnLogin = openOnLogin;
            this.configuration.Save();
            this.logBuffer.Push($"Open on login {(openOnLogin ? "enabled" : "disabled")}");
        }
    }

    private void DrawDiagnostics(
        HookDiagnosticsSnapshot game2D,
        HookDiagnosticsSnapshot worldSpace,
        HookDiagnosticsSnapshot world3D,
        GpuTelemetrySnapshot gpu,
        DateTime now)
    {
        if (ImGui.BeginTable("HookDiagnostics", 7,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Area", ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn("Requested", ImGuiTableColumnFlags.WidthStretch, 0.8f);
            ImGui.TableSetupColumn("Runtime", ImGuiTableColumnFlags.WidthStretch, 0.7f);
            ImGui.TableSetupColumn("Hook stage", ImGuiTableColumnFlags.WidthStretch, 2.3f);
            ImGui.TableSetupColumn("Calls", ImGuiTableColumnFlags.WidthStretch, 0.7f);
            ImGui.TableSetupColumn("Suppression branches", ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn("Last call", ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableHeadersRow();
            DrawDiagnosticRow("Game 2D UI", this.configuration.Game2DUiEnabled, game2D, now);
            DrawDiagnosticRow("World-space UI", this.configuration.WorldSpaceUiEnabled, worldSpace, now);
            DrawDiagnosticRow("3D world", this.configuration.World3DEnabled, world3D, now);
            ImGui.EndTable();
        }

        ImGui.TextWrapped(UiText.CounterHelp);
        if (world3D.ObservationTarget > 0)
            ImGui.TextWrapped($"3D world observation: {world3D.ObservationCount:N0} / {world3D.ObservationTarget:N0} calls.");
        DrawError("Game 2D UI", game2D, now);
        DrawError("World-space UI", worldSpace, now);
        DrawError("3D world", world3D, now);
        var sampleAge = gpu.SampledAtUtc is null ? "unavailable" : DiagnosticPresentation.Age(gpu.SampledAtUtc, now);
        ImGui.TextWrapped($"GPU telemetry: {gpu.Status}. Sample age: {sampleAge}.");
        ImGui.TextWrapped(UiText.BudgetHelp);
    }

    private static void DrawDiagnosticRow(string area, bool requested, HookDiagnosticsSnapshot diagnostics, DateTime now)
    {
        ImGui.TableNextRow();
        DrawCell(area);
        DrawCell(DiagnosticPresentation.OnOff(requested));
        DrawCell(DiagnosticPresentation.OnOff(DiagnosticPresentation.RuntimeEnabled(diagnostics)));
        DrawCell(DiagnosticPresentation.Stage(diagnostics));
        DrawCell(diagnostics.CallCount.ToString("N0"));
        DrawCell(diagnostics.SuppressionCount.ToString("N0"));
        DrawCell(DiagnosticPresentation.Age(diagnostics.LastCallUtc, now));
    }

    private static void DrawCell(string text)
    {
        ImGui.TableNextColumn();
        ImGui.TextWrapped(text);
    }

    private static void DrawError(string area, HookDiagnosticsSnapshot diagnostics, DateTime now)
    {
        if (diagnostics.LastErrorUtc is null)
            return;

        var current = DiagnosticPresentation.HasCurrentFailure(diagnostics) &&
            diagnostics.LastErrorCode == diagnostics.Status.DiagnosticCode;
        var label = current ? "Latest error (current failure)" : "Previous error (retained)";
        ImGui.TextWrapped($"{area} - {label}: {diagnostics.LastErrorCode}; " +
            $"{diagnostics.LastErrorUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({DiagnosticPresentation.Age(diagnostics.LastErrorUtc, now)}). " +
            (diagnostics.LastErrorMessage ?? "No error details recorded."));
    }

    private static void DrawDeveloperDetails(string area, HookDiagnosticsSnapshot diagnostics)
    {
        ImGui.TextUnformatted(area);
        ImGui.TextWrapped($"InstallState: {diagnostics.Status.InstallState}; PolicyState: {diagnostics.Status.PolicyState}; " +
            $"DiagnosticCode: {diagnostics.Status.DiagnosticCode}");
        ImGui.TextWrapped($"Last address resolution attempt: {diagnostics.ResolverDiagnostics}");
        ImGui.TextWrapped($"Last suppression UTC: {diagnostics.LastSuppressionUtc?.ToString("O") ?? "never"}");
        ImGui.Separator();
    }

    private void DrawActivityLog()
    {
        ImGui.Checkbox("Show all retained entries (up to 1,000)", ref this.showAllActivity);
        var lines = this.logBuffer.Snapshot(this.showAllActivity ? 1000 : 100);
        if (ImGui.Button("Copy displayed entries"))
            ImGui.SetClipboardText(string.Join(Environment.NewLine, lines));
        ImGui.SameLine();
        if (ImGui.Button("Clear activity log"))
        {
            this.logBuffer.Clear();
            lines = [];
        }

        ImGui.TextUnformatted(this.showAllActivity ? "All retained entries" : "Latest 100 entries");
        if (ImGui.BeginChild("ActivityLines", new Vector2(0, 220), true))
        {
            if (lines.Length == 0)
                ImGui.TextWrapped("No activity recorded yet.");
            ImGui.PushTextWrapPos(0);
            foreach (var line in lines)
                ImGui.TextUnformatted(line);
            ImGui.PopTextWrapPos();
        }

        ImGui.EndChild();
    }

    private void DrawRenderPolicyCheckboxes()
    {
        var game2DUiEnabled = this.configuration.Game2DUiEnabled;
        if (ImGui.Checkbox("Game 2D UI", ref game2DUiEnabled))
        {
            this.configuration.Game2DUiEnabled = game2DUiEnabled;
            this.ApplyRenderPolicy($"Game 2D UI {(game2DUiEnabled ? "ON" : "OFF")} requested.");
        }

        var worldSpaceUiEnabled = this.configuration.WorldSpaceUiEnabled;
        if (ImGui.Checkbox("World-space UI", ref worldSpaceUiEnabled))
        {
            this.configuration.WorldSpaceUiEnabled = worldSpaceUiEnabled;
            this.ApplyRenderPolicy($"World-space UI {(worldSpaceUiEnabled ? "ON" : "OFF")} requested.");
        }

        var world3DEnabled = this.configuration.World3DEnabled;
        if (ImGui.Checkbox("3D world", ref world3DEnabled))
        {
            this.configuration.World3DEnabled = world3DEnabled;
            this.ApplyRenderPolicy($"3D world {(world3DEnabled ? "ON" : "OFF")} requested.");
        }
    }

    private void ApplyRenderPolicy(string logLine)
    {
        this.configuration.Save();
        this.renderHooks.SetPolicy(this.configuration.ToRenderPolicy());
        this.logBuffer.Push(logLine);
    }
}
