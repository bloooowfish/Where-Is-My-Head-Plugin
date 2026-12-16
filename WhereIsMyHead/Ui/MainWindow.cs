using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal sealed class MainWindow
{
    private const int RecentActivityLines = 100;
    private static readonly TimeSpan CopyFeedbackDuration = TimeSpan.FromSeconds(2);

    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly RenderControl renderControl;
    private readonly HotkeyController hotkeys;
    private readonly GpuTelemetryService telemetry;
    private readonly DtrVramEntry dtr;
    private readonly PluginLogBuffer logBuffer;
    private PluginLogSnapshot? activity;
    private bool activityShowsAll;
    private bool isOpen;
    private bool showAllActivity;
    private bool autoScrollActivity = true;
    private bool scrollActivityToBottom;
    private DateTime? copiedAtUtc;

    public MainWindow(
        Configuration configuration,
        RenderHookController renderHooks,
        RenderControl renderControl,
        HotkeyController hotkeys,
        GpuTelemetryService telemetry,
        DtrVramEntry dtr,
        PluginLogBuffer logBuffer)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.renderControl = renderControl;
        this.hotkeys = hotkeys;
        this.telemetry = telemetry;
        this.dtr = dtr;
        this.logBuffer = logBuffer;
    }

    public void Open() => this.isOpen = true;

    public void Toggle() => this.isOpen = !this.isOpen;

    public void ResetHotkeyInput() => this.hotkeys.ResetInput();

    public void Draw()
    {
        // 플러그인 창을 닫아도 단축키 입력은 계속 처리한다.
        this.hotkeys.Update();
        if (!this.isOpen)
        {
            this.hotkeys.CancelRecording();
            return;
        }

        ImGui.SetNextWindowSize(new Vector2(940, 560), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin(UiText.WindowTitle, ref this.isOpen))
        {
            this.hotkeys.CancelRecording();
            ImGui.End();
            return;
        }

        if (!this.isOpen || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            this.hotkeys.CancelRecording();

        this.DrawRenderPolicyCheckboxes();
        this.DrawHotkeyConflict();
        this.DrawGame2DUiNotice();
        var gpu = this.telemetry.Snapshot;
        ImGui.TextUnformatted(gpu.Available
            ? $"VRAM usage: {gpu.VramMb:N0} MB / budget: {gpu.BudgetMb:N0} MB"
            : $"VRAM unavailable: {gpu.Status}");
        if (ImGui.Button("Manual DXGI Trim"))
        {
            this.telemetry.RequestTrim(out var message);
            this.logBuffer.Push(message);
        }

        DrawHelp(UiText.TrimHelp);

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
                this.renderControl.ApplySaved("window");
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

        this.hotkeys.EndFrame();
        ImGui.End();
    }

    private static void DrawWrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private static void DrawHelp(string text) => DrawWrapped(ImGuiColors.DalamudGrey, text);

    private static void DrawWarning(string area, bool requested, HookDiagnosticsSnapshot diagnostics)
    {
        var warning = DiagnosticPresentation.Warning(requested, diagnostics);
        if (warning is null)
            return;

        var color = DiagnosticPresentation.HasCurrentFailure(diagnostics)
            ? ImGuiColors.DalamudRed
            : ImGuiColors.DalamudYellow;
        DrawWrapped(color, $"Warning - {area}: {warning}");
    }

    private void DrawRenderPolicyCheckboxes()
    {
        this.DrawAreaCheckbox(RenderArea.Game2DUi);
        this.DrawAreaCheckbox(RenderArea.WorldSpaceUi);
        this.DrawAreaCheckbox(RenderArea.World3D);
        ImGui.SameLine();
        this.hotkeys.DrawBinding(HotkeyAction.ToggleWorld3D);
    }

    private void DrawAreaCheckbox(RenderArea area)
    {
        var enabled = this.renderControl.SavedPolicy.IsEnabled(area);
        if (ImGui.Checkbox(RenderPolicy.Label(area), ref enabled))
            this.renderControl.Set(area, enabled, "window");
    }

    private void DrawGame2DUiNotice()
    {
        if (this.renderControl.RuntimePolicy.Game2DUiEnabled)
            return;

        var restore = this.hotkeys.Get(HotkeyAction.RestoreAll);
        var restoreText = restore.IsSet ? this.hotkeys.Describe(HotkeyAction.RestoreAll) : null;
        DrawWrapped(
            ImGuiColors.DalamudOrange,
            RecoveryBarLayout.BuildGame2DUiNotice(
                this.configuration.ShowRecoveryBar,
                this.configuration.RecoveryBarCorner,
                restoreText));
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

        var showRecoveryBar = this.configuration.ShowRecoveryBar;
        if (ImGui.Checkbox("Show floating recovery bar when Game 2D UI is OFF", ref showRecoveryBar))
        {
            this.configuration.ShowRecoveryBar = showRecoveryBar;
            this.configuration.Save();
            this.logBuffer.Push($"Recovery bar {(showRecoveryBar ? "enabled" : "disabled")}");
        }

        if (this.configuration.ShowRecoveryBar)
        {
            ImGui.SetNextItemWidth(160f);
            var cornerIndex = (int)RecoveryBarLayout.Normalize(this.configuration.RecoveryBarCorner);
            if (ImGui.Combo("Recovery bar corner", ref cornerIndex, RecoveryBarLayout.CornerLabels, RecoveryBarLayout.CornerLabels.Length))
            {
                this.configuration.RecoveryBarCorner = RecoveryBarLayout.Normalize((RecoveryBarCorner)cornerIndex);
                this.configuration.Save();
                this.logBuffer.Push($"Recovery bar corner set to {RecoveryBarLayout.Label(this.configuration.RecoveryBarCorner)}");
            }
        }

        DrawHelp(UiText.RecoveryBarHelp);

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Restore all rendering:");
        ImGui.SameLine();
        this.hotkeys.DrawBinding(HotkeyAction.RestoreAll);
        DrawHelp(UiText.RestoreAllHelp);
        DrawHelp(UiText.HotkeyHelp);
    }

    // Settings가 접혀 있어도 보이도록 체크박스 바로 아래에 표시한다.
    private void DrawHotkeyConflict()
    {
        var world3DHotkey = this.hotkeys.Get(HotkeyAction.ToggleWorld3D);
        if (world3DHotkey.IsSet && world3DHotkey == this.hotkeys.Get(HotkeyAction.RestoreAll))
            DrawWrapped(ImGuiColors.DalamudYellow, "The 3D world and restore-all hotkeys are the same key; both actions run together.");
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

        DrawHelp(UiText.CounterHelp);
        DrawError("Game 2D UI", game2D, now);
        DrawError("World-space UI", worldSpace, now);
        DrawError("3D world", world3D, now);
        var sampleAge = gpu.SampledAtUtc is null ? "unavailable" : DiagnosticPresentation.Age(gpu.SampledAtUtc, now);
        ImGui.TextWrapped($"GPU telemetry: {gpu.Status}. Sample age: {sampleAge}.");
        DrawHelp(UiText.BudgetHelp);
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
        DrawWrapped(current ? ImGuiColors.DalamudRed : ImGuiColors.DalamudGrey,
            $"{area} - {label}: {diagnostics.LastErrorCode}; " +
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
        ImGui.Checkbox($"Show all retained entries (up to {PluginLogBuffer.Capacity:N0})", ref this.showAllActivity);
        ImGui.SameLine();
        // 다시 켠 프레임에는 현재 위치와 관계없이 맨 아래로 한 번 이동한다.
        if (ImGui.Checkbox("Auto-scroll", ref this.autoScrollActivity) && this.autoScrollActivity)
            this.scrollActivityToBottom = true;

        var snapshot = this.RefreshActivity();
        if (ImGui.Button("Copy displayed entries"))
        {
            ImGui.SetClipboardText(string.Join(Environment.NewLine, snapshot.Lines));
            this.copiedAtUtc = DateTime.UtcNow;
        }

        ImGui.SameLine();
        if (ImGui.Button("Clear activity log"))
        {
            this.logBuffer.Clear();
            snapshot = this.RefreshActivity();
        }

        if (this.copiedAtUtc is { } copiedAt && DateTime.UtcNow - copiedAt < CopyFeedbackDuration)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.HealerGreen, "Copied");
        }

        var lines = snapshot.Lines;
        ImGui.TextUnformatted(lines.Length == snapshot.TotalCount
            ? $"Showing all {lines.Length:N0} entries"
            : $"Showing latest {lines.Length:N0} of {snapshot.TotalCount:N0} entries");
        if (ImGui.BeginChild("ActivityLines", new Vector2(0, 220), true))
        {
            if (lines.Length == 0)
                ImGui.TextWrapped("No activity recorded yet.");
            ImGui.PushTextWrapPos(0);
            foreach (var line in lines)
                ImGui.TextUnformatted(line);
            ImGui.PopTextWrapPos();

            // 맨 아래를 보고 있을 때만 새 기록을 따라 내려가고, 위로 올려 읽는 중에는 위치를 유지한다.
            // UI 배율과 부동소수점 오차로 맨 아래에서도 몇 픽셀 모자랄 수 있어 여유를 둔다.
            if (this.scrollActivityToBottom ||
                (this.autoScrollActivity && ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 2.0f))
                ImGui.SetScrollHereY(1.0f);
            this.scrollActivityToBottom = false;
        }

        ImGui.EndChild();
    }

    // 로그가 바뀌었거나 표시 범위를 바꿨을 때만 복사본을 새로 만든다.
    private PluginLogSnapshot RefreshActivity()
    {
        if (this.activity is not { } cached ||
            cached.Version != this.logBuffer.Version ||
            this.activityShowsAll != this.showAllActivity)
        {
            cached = this.logBuffer.Snapshot(this.showAllActivity ? PluginLogBuffer.Capacity : RecentActivityLines);
            this.activity = cached;
            this.activityShowsAll = this.showAllActivity;
        }

        return cached;
    }
}
