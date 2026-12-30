using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal enum ManagementSection
{
    Settings = 0,
    Diagnostics = 1,
}

internal enum SettingsTab
{
    General = 0,
    Automation = 1,
    Shortcuts = 2,
    Recovery = 3,
    View = 4,
}

internal enum DiagnosticsTab
{
    Hooks = 0,
    PolicyTrace = 1,
    ActivityLog = 2,
    Developer = 3,
}

internal sealed class ManagementWindow : Window
{
    private const int RecentActivityLines = 100;
    private static readonly TimeSpan CopyFeedbackDuration = TimeSpan.FromSeconds(2);
    private static readonly string[] DtrModeLabels =
    [
        "Hidden",
        "Compact (Status + VRAM)",
        "VRAM only",
        "Status only",
        "Detailed",
    ];

    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly HotkeyController hotkeys;
    private readonly GpuTelemetryService telemetry;
    private readonly DtrVramEntry dtr;
    private readonly PluginLogBuffer logBuffer;

    private ManagementSection activeSection = ManagementSection.Settings;
    private SettingsTab activeSettingsTab = SettingsTab.General;
    private DiagnosticsTab activeDiagnosticsTab = DiagnosticsTab.Hooks;
    private SettingsTab? pendingSettingsTab;
    private DiagnosticsTab? pendingDiagnosticsTab;

    private PluginLogSnapshot? cachedLog;
    private bool cachedLogShowsAll;
    private bool showAllActivity;
    private bool autoScrollActivity = true;
    private bool scrollActivityToBottom;
    private ActivityLogCategory logCategory = ActivityLogCategory.All;

    private PolicyTraceEntry[]? cachedTrace;
    private long cachedTraceVersion = -1;

    private DateTime? reportCopiedAtUtc;
    private DateTime? logCopiedAtUtc;

    public ManagementWindow(
        Configuration configuration,
        RenderHookController renderHooks,
        RenderPolicyCoordinator coordinator,
        HotkeyController hotkeys,
        GpuTelemetryService telemetry,
        DtrVramEntry dtr,
        PluginLogBuffer logBuffer)
        : base(UiText.ManagementWindowTitle)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.coordinator = coordinator;
        this.hotkeys = hotkeys;
        this.telemetry = telemetry;
        this.dtr = dtr;
        this.logBuffer = logBuffer;

        this.AllowBackgroundBlur = false;
        this.AllowClickthrough = false;
        this.Size = new Vector2(760f, 560f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560f, 420f),
            MaximumSize = new Vector2(1400f, 1000f),
        };
    }

    public void OpenSettings(SettingsTab tab = SettingsTab.General)
    {
        this.activeSection = ManagementSection.Settings;
        this.activeSettingsTab = tab;
        this.pendingSettingsTab = tab;
        this.IsOpen = true;
    }

    public void OpenDiagnostics(DiagnosticsTab tab = DiagnosticsTab.Hooks)
    {
        this.activeSection = ManagementSection.Diagnostics;
        this.activeDiagnosticsTab = tab;
        this.pendingDiagnosticsTab = tab;
        this.IsOpen = true;
    }

    public override bool DrawConditions() =>
        !RecoveryVisibilityPolicy.ShouldHideNormalWindows(
            PluginServices.GameGui.GameUiHidden,
            MainWindow.IsCutsceneActive());

    public override void OnClose()
    {
        this.hotkeys.CancelRecording();
        base.OnClose();
    }

    public override void Draw()
    {
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            this.hotkeys.CancelRecording();

        this.DrawHeaderBar();
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        if (this.activeSection == ManagementSection.Settings)
            this.DrawSettingsSection();
        else
            this.DrawDiagnosticsSection();

        this.hotkeys.EndFrame();
    }

    private void DrawHeaderBar()
    {
        var sectionWidth = WimhWidgets.Px(110f);
        if (WimhWidgets.PresetButton("Settings", this.activeSection == ManagementSection.Settings, sectionWidth))
            this.activeSection = ManagementSection.Settings;
        ImGui.SameLine();
        if (WimhWidgets.PresetButton("Diagnostics", this.activeSection == ManagementSection.Diagnostics, sectionWidth))
            this.activeSection = ManagementSection.Diagnostics;

        var rightButtonWidth = WimhWidgets.Px(110f);
        var copiedWidth = this.reportCopiedAtUtc is { } t && DateTime.UtcNow - t < CopyFeedbackDuration
            ? WimhWidgets.Px(60f)
            : 0f;
        var targetX = ImGui.GetWindowContentRegionMax().X - rightButtonWidth - copiedWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SameLine(targetX);
        else
            ImGui.SameLine();

        if (copiedWidth > 0f)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.SuccessForeground, "Copied");
            ImGui.SameLine();
        }

        if (ImGui.Button("Copy report", new Vector2(rightButtonWidth, 0f)))
        {
            var report = this.BuildDiagnosticReport();
            ImGui.SetClipboardText(report);
            this.reportCopiedAtUtc = DateTime.UtcNow;
            this.logBuffer.Push("Diagnostic report copied to clipboard.");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copy a Markdown diagnostic report (no secrets or PII) to clipboard.");
    }

    private void DrawSettingsSection()
    {
        if (ImGui.BeginTabBar("WimhSettingsTabs"))
        {
            if (this.BeginSettingsTab("General", SettingsTab.General))
            {
                this.DrawGeneralTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab("Automation", SettingsTab.Automation))
            {
                this.DrawAutomationTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab("Shortcuts", SettingsTab.Shortcuts))
            {
                this.DrawShortcutsTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab("Recovery", SettingsTab.Recovery))
            {
                this.DrawRecoveryTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab("View", SettingsTab.View))
            {
                this.DrawViewTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
    }

    private bool BeginSettingsTab(string label, SettingsTab tab)
    {
        var flags = ImGuiTabItemFlags.None;
        if (this.pendingSettingsTab == tab)
        {
            flags = ImGuiTabItemFlags.SetSelected;
            this.pendingSettingsTab = null;
        }

        if (ImGui.BeginTabItem(label, flags))
        {
            this.activeSettingsTab = tab;
            return true;
        }

        return false;
    }

    private void DrawGeneralTab()
    {
        var autoApply = this.configuration.AutoApplyAfterLogin;
        if (ImGui.Checkbox("Auto apply saved defaults after login", ref autoApply))
        {
            this.configuration.AutoApplyAfterLogin = autoApply;
            this.configuration.Save();
            this.coordinator.Evaluate();
            this.logBuffer.Push($"Auto apply after login {(autoApply ? "enabled" : "disabled")}");
        }

        var openOnLogin = this.configuration.OpenOnLogin;
        if (ImGui.Checkbox("Open compact control window on login", ref openOnLogin))
        {
            this.configuration.OpenOnLogin = openOnLogin;
            this.configuration.Save();
            this.logBuffer.Push($"Open on login {(openOnLogin ? "enabled" : "disabled")}");
        }

        WimhWidgets.VerticalSpace(8f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(6f);

        ImGui.TextUnformatted($"Saved default preset: {RenderPolicy.PresetLabel(this.coordinator.SavedPolicy.MatchPreset())}");
        WimhWidgets.VerticalSpace(3f);

        if (ImGui.Button("Reset saved defaults to Full"))
        {
            this.configuration.Game2DUiEnabled = true;
            this.configuration.WorldSpaceUiEnabled = true;
            this.configuration.World3DEnabled = true;
            this.configuration.Save();
            this.coordinator.Evaluate();
            this.logBuffer.Push("Saved defaults reset to Full.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Show onboarding card again"))
        {
            this.configuration.OnboardingCompleted = false;
            this.configuration.Save();
            this.logBuffer.Push("Onboarding card reset.");
        }
    }

    private void DrawAutomationTab()
    {
        var rules = this.configuration.Automation ??= new AutomationSettings();
        var changed = false;

        WimhWidgets.DrawIcon(FontAwesomeIcon.InfoCircle, ImGuiColors.InfoForeground);
        ImGui.SameLine();
        WimhWidgets.DrawWrapped(ImGuiColors.InfoForeground, UiText.AutomationPhase2Note);
        WimhWidgets.VerticalSpace(4f);

        var enabled = rules.Enabled;
        if (ImGui.Checkbox("Enable automatic saving", ref enabled))
        {
            this.coordinator.SetAutomationEnabled(enabled, "settings");
        }

        ImGui.TextColored(ImGuiColors.DalamudGrey, $"Current status: {this.coordinator.AutomationSummary}");

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted("Target layers");
        ImGui.BulletText("3D world (always included when auto-saving)");
        var suppressWs = rules.SuppressWorldSpaceUi;
        if (ImGui.Checkbox("Also suppress World-space UI", ref suppressWs))
        {
            rules.SuppressWorldSpaceUi = suppressWs;
            changed = true;
        }
        WimhWidgets.DrawHelp(UiText.Game2DAutoSaveNote);

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted("Auto-save triggers");

        var bg = rules.BackgroundEnabled;
        if (ImGui.Checkbox("When window is in background", ref bg)) { rules.BackgroundEnabled = bg; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var bgDelay = rules.BackgroundDelaySeconds;
        if (ImGui.InputInt("Delay (s)##BgDelay", ref bgDelay))
        {
            rules.BackgroundDelaySeconds = Math.Clamp(bgDelay, 0, 600);
            changed = true;
        }

        var minOnly = rules.MinimizedOnly;
        if (ImGui.Checkbox("Background trigger: minimized window only", ref minOnly)) { rules.MinimizedOnly = minOnly; changed = true; }

        var afk = rules.AfkEnabled;
        if (ImGui.Checkbox("When AFK", ref afk)) { rules.AfkEnabled = afk; changed = true; }

        var idle = rules.IdleEnabled;
        if (ImGui.Checkbox("When idle", ref idle)) { rules.IdleEnabled = idle; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var idleDelay = rules.IdleDelaySeconds;
        if (ImGui.InputInt("Idle (s)##IdleDelay", ref idleDelay))
        {
            rules.IdleDelaySeconds = Math.Clamp(idleDelay, 10, 3600);
            changed = true;
        }

        var crafting = rules.CraftingEnabled;
        if (ImGui.Checkbox("While crafting", ref crafting)) { rules.CraftingEnabled = crafting; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var craftDelay = rules.CraftingDelaySeconds;
        if (ImGui.InputInt("Delay (s)##CraftDelay", ref craftDelay))
        {
            rules.CraftingDelaySeconds = Math.Clamp(craftDelay, 0, 300);
            changed = true;
        }

        var battery = rules.BatteryOnlyAuto;
        if (ImGui.Checkbox("Battery power only", ref battery)) { rules.BatteryOnlyAuto = battery; changed = true; }

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted("Auto-restore triggers (manual OFF still takes priority)");

        var rCombat = rules.RestoreOnCombat;
        if (ImGui.Checkbox("Combat", ref rCombat)) { rules.RestoreOnCombat = rCombat; changed = true; }
        ImGui.SameLine();
        var rDuty = rules.RestoreOnDuty;
        if (ImGui.Checkbox("Duty", ref rDuty)) { rules.RestoreOnDuty = rDuty; changed = true; }
        ImGui.SameLine();
        var rCutscene = rules.RestoreOnCutscene;
        if (ImGui.Checkbox("Cutscene", ref rCutscene)) { rules.RestoreOnCutscene = rCutscene; changed = true; }
        ImGui.SameLine();
        var rGpose = rules.RestoreOnGpose;
        if (ImGui.Checkbox("GPose", ref rGpose)) { rules.RestoreOnGpose = rGpose; changed = true; }
        ImGui.SameLine();
        var rPortrait = rules.RestoreOnPortrait;
        if (ImGui.Checkbox("Portrait", ref rPortrait)) { rules.RestoreOnPortrait = rPortrait; changed = true; }

        if (changed)
        {
            this.configuration.Save();
            this.coordinator.Evaluate();
        }
    }

    private void DrawShortcutsTab()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Toggle 3D world:");
        ImGui.SameLine();
        this.hotkeys.DrawBinding(HotkeyAction.ToggleWorld3D);

        WimhWidgets.VerticalSpace(6f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Restore all rendering (temporary pause):");
        ImGui.SameLine();
        this.hotkeys.DrawBinding(HotkeyAction.RestoreAll);

        var world3DHotkey = this.hotkeys.Get(HotkeyAction.ToggleWorld3D);
        if (world3DHotkey.IsSet && world3DHotkey == this.hotkeys.Get(HotkeyAction.RestoreAll))
        {
            WimhWidgets.VerticalSpace(4f);
            WimhWidgets.DrawWrapped(ImGuiColors.WarningForeground, "The 3D world and Restore All hotkeys are identical; both actions run together.");
        }

        WimhWidgets.VerticalSpace(8f);
        WimhWidgets.DrawHelp(UiText.RestoreAllHelp);
        WimhWidgets.DrawHelp(UiText.HotkeyHelp);
    }

    private void DrawRecoveryTab()
    {
        var showRecoveryBar = this.configuration.ShowRecoveryBar;
        if (ImGui.Checkbox("Show floating recovery bar when Game 2D UI is OFF", ref showRecoveryBar))
        {
            this.configuration.ShowRecoveryBar = showRecoveryBar;
            this.configuration.Save();
            this.logBuffer.Push($"Recovery bar {(showRecoveryBar ? "enabled" : "disabled")}");
        }

        ImGui.SetNextItemWidth(WimhWidgets.Px(180f));
        var cornerIndex = (int)RecoveryBarLayout.Normalize(this.configuration.RecoveryBarCorner);
        if (ImGui.Combo("Recovery bar corner", ref cornerIndex, RecoveryBarLayout.CornerLabels, RecoveryBarLayout.CornerLabels.Length))
        {
            this.configuration.RecoveryBarCorner = RecoveryBarLayout.Normalize((RecoveryBarCorner)cornerIndex);
            this.configuration.Save();
            this.logBuffer.Push($"Recovery bar corner set to {RecoveryBarLayout.Label(this.configuration.RecoveryBarCorner)}");
        }

        WimhWidgets.DrawHelp(UiText.RecoveryBarHelp);

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(6f);

        var confirm = this.configuration.ConfirmGame2DOff;
        if (ImGui.Checkbox("Require 15s confirmation before keeping Game 2D UI OFF", ref confirm))
        {
            this.configuration.ConfirmGame2DOff = confirm;
            this.configuration.Save();
        }

        if (this.configuration.HasConfirmedGame2DOffOnce)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Ask again next time"))
            {
                this.configuration.HasConfirmedGame2DOffOnce = false;
                this.configuration.Save();
            }
        }

        WimhWidgets.DrawHelp("If no Restore All hotkey is bound, the corner recovery bar is forced visible whenever Game 2D UI is OFF.");
    }

    private void DrawViewTab()
    {
        ImGui.SetNextItemWidth(WimhWidgets.Px(220f));
        var modeIndex = Math.Clamp((int)this.configuration.DtrDisplayMode, 0, DtrModeLabels.Length - 1);
        if (ImGui.Combo("Server info bar (DTR)", ref modeIndex, DtrModeLabels, DtrModeLabels.Length))
        {
            var mode = (DtrDisplayMode)modeIndex;
            this.configuration.DtrDisplayMode = mode;
            this.configuration.ShowDtrVram = mode != DtrDisplayMode.Hidden;
            this.configuration.Save();
            this.dtr.SetDisplayMode(mode);
            this.logBuffer.Push($"DTR display mode set to {mode}.");
        }

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextColored(ImGuiColors.DalamudGrey, "Upcoming Phase 2 options (saved now)");

        var blackoutStandby = this.configuration.ShowBlackoutStandby;
        if (ImGui.Checkbox("Show blackout standby screen", ref blackoutStandby))
        {
            this.configuration.ShowBlackoutStandby = blackoutStandby;
            this.configuration.Save();
        }

        var autoTrim = this.configuration.AutoTrimOnMinimize;
        if (ImGui.Checkbox("Auto-request DXGI Trim when minimized", ref autoTrim))
        {
            this.configuration.AutoTrimOnMinimize = autoTrim;
            this.configuration.Save();
        }

        var nvml = this.configuration.EnableNvmlPower;
        if (ImGui.Checkbox("Enable NVML GPU power/utilization telemetry", ref nvml))
        {
            this.configuration.EnableNvmlPower = nvml;
            this.configuration.Save();
        }

        var ecoFps = this.configuration.EcoFpsLimitEnabled;
        if (ImGui.Checkbox("Enable eco FPS limit", ref ecoFps))
        {
            this.configuration.EcoFpsLimitEnabled = ecoFps;
            this.configuration.Save();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var fps = this.configuration.EcoFpsLimit;
        if (ImGui.InputInt("FPS##EcoFps", ref fps))
        {
            this.configuration.EcoFpsLimit = Math.Clamp(fps, 1, 240);
            this.configuration.Save();
        }
    }

    private void DrawDiagnosticsSection()
    {
        if (ImGui.BeginTabBar("WimhDiagnosticsTabs"))
        {
            if (this.BeginDiagnosticsTab("Hooks", DiagnosticsTab.Hooks))
            {
                this.DrawHooksTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab("Policy trace", DiagnosticsTab.PolicyTrace))
            {
                this.DrawPolicyTraceTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab("Activity log", DiagnosticsTab.ActivityLog))
            {
                this.DrawActivityLogTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab("Developer", DiagnosticsTab.Developer))
            {
                this.DrawDeveloperTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
    }

    private bool BeginDiagnosticsTab(string label, DiagnosticsTab tab)
    {
        var flags = ImGuiTabItemFlags.None;
        if (this.pendingDiagnosticsTab == tab)
        {
            flags = ImGuiTabItemFlags.SetSelected;
            this.pendingDiagnosticsTab = null;
        }

        if (ImGui.BeginTabItem(label, flags))
        {
            this.activeDiagnosticsTab = tab;
            return true;
        }

        return false;
    }

    private void DrawHooksTab()
    {
        var now = DateTime.UtcNow;
        var decision = this.coordinator.CurrentDecision;
        var saved = this.coordinator.SavedPolicy;
        var game2D = this.renderHooks.Game2DUi.Diagnostics;
        var worldSpace = this.renderHooks.WorldSpaceUi.Diagnostics;
        var world3D = this.renderHooks.World3D.Diagnostics;
        var gpu = this.telemetry.Snapshot;

        if (ImGui.BeginTable("WimhHooksTable", 8,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Area", ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn("Saved", ImGuiTableColumnFlags.WidthStretch, 0.55f);
            ImGui.TableSetupColumn("Effective", ImGuiTableColumnFlags.WidthStretch, 0.65f);
            ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn("Hook", ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn("Calls", ImGuiTableColumnFlags.WidthStretch, 0.7f);
            ImGui.TableSetupColumn("Suppressions", ImGuiTableColumnFlags.WidthStretch, 0.9f);
            ImGui.TableSetupColumn("Last call", ImGuiTableColumnFlags.WidthStretch, 0.85f);
            ImGui.TableHeadersRow();

            DrawHookRow("Game 2D UI", saved.Game2DUiEnabled, decision.Game2DUi, game2D, now);
            DrawHookRow("World-space UI", saved.WorldSpaceUiEnabled, decision.WorldSpaceUi, worldSpace, now);
            DrawHookRow("3D world", saved.World3DEnabled, decision.World3D, world3D, now);
            ImGui.EndTable();
        }

        WimhWidgets.VerticalSpace(4f);
        WimhWidgets.DrawHelp(UiText.CounterHelp);
        DrawError("Game 2D UI", game2D, now);
        DrawError("World-space UI", worldSpace, now);
        DrawError("3D world", world3D, now);

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        var sampleAge = gpu.SampledAtUtc is null ? "unavailable" : DiagnosticPresentation.Age(gpu.SampledAtUtc, now);
        ImGui.TextWrapped(gpu.Available
            ? $"GPU telemetry: {gpu.VramMb:N0} MB / budget {gpu.BudgetMb:N0} MB ({gpu.Status}). Sample age: {sampleAge}."
            : $"GPU telemetry unavailable: {gpu.Status}. Sample age: {sampleAge}.");
        WimhWidgets.DrawHelp(UiText.BudgetHelp);

        if (ImGui.Button("Manual DXGI Trim"))
        {
            this.telemetry.RequestTrim(out var message);
            this.logBuffer.Push(message);
        }

        ImGui.SameLine();
        WimhWidgets.DrawHelp(UiText.TrimHelp);

        var leases = this.coordinator.ExternalLeases.ActiveOwners(now);
        if (leases.Length > 0)
        {
            WimhWidgets.VerticalSpace(6f);
            ImGui.Separator();
            ImGui.TextUnformatted("Active external restore leases:");
            foreach (var (owner, expiresUtc) in leases)
                ImGui.BulletText($"{owner} until {expiresUtc.ToLocalTime():HH:mm:ss}");
        }
    }

    private static void DrawHookRow(
        string label,
        bool savedEnabled,
        AreaDecision area,
        HookDiagnosticsSnapshot hook,
        DateTime now)
    {
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);

        ImGui.TableNextColumn();
        ImGui.TextColored(savedEnabled ? ImGuiColors.SuccessForeground : ImGuiColors.DalamudGrey, DiagnosticPresentation.OnOff(savedEnabled));

        ImGui.TableNextColumn();
        WimhWidgets.StatusBadge(
            DiagnosticPresentation.OnOff(area.Enabled),
            area.Enabled ? ImGuiColors.SuccessForeground : ImGuiColors.WarningForeground);

        ImGui.TableNextColumn();
        ImGui.TextColored(WimhWidgets.PolicySourceColor(area.Source), DiagnosticPresentation.SourceTag(area));

        ImGui.TableNextColumn();
        var hookColor = DiagnosticPresentation.HasCurrentFailure(hook)
            ? ImGuiColors.ErrorForeground
            : hook.CallCount == 0
                ? ImGuiColors.InfoForeground
                : ImGuiColors.SuccessForeground;
        WimhWidgets.StatusBadge(DiagnosticPresentation.StageBadge(hook), hookColor);

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(hook.CallCount.ToString("N0"));

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(hook.SuppressionCount.ToString("N0"));

        ImGui.TableNextColumn();
        ImGui.TextUnformatted(DiagnosticPresentation.Age(hook.LastCallUtc, now));
    }

    private static void DrawError(string area, HookDiagnosticsSnapshot diagnostics, DateTime now)
    {
        if (diagnostics.LastErrorUtc is null)
            return;

        var current = DiagnosticPresentation.HasCurrentFailure(diagnostics) &&
                      diagnostics.LastErrorCode == diagnostics.Status.DiagnosticCode;
        var label = current ? "Latest error (current failure)" : "Previous error (retained)";
        WimhWidgets.DrawWrapped(
            current ? ImGuiColors.ErrorForeground : ImGuiColors.DalamudGrey,
            $"{area} - {label}: {diagnostics.LastErrorCode}; " +
            $"{diagnostics.LastErrorUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({DiagnosticPresentation.Age(diagnostics.LastErrorUtc, now)}). " +
            (diagnostics.LastErrorMessage ?? "No error details recorded."));
    }

    private void DrawPolicyTraceTab()
    {
        if (ImGui.Button("Clear trace"))
        {
            this.coordinator.Trace.Clear();
            this.cachedTrace = null;
            this.cachedTraceVersion = -1;
        }

        var entries = this.RefreshTrace();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"Showing {entries.Length} of max {PolicyTraceBuffer.DefaultCapacity} transitions");

        if (ImGui.BeginTable("WimhTraceTable", 6,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp,
            new Vector2(0f, -1f)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, WimhWidgets.Px(72f));
            ImGui.TableSetupColumn("Area", ImGuiTableColumnFlags.WidthStretch, 0.9f);
            ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed, WimhWidgets.Px(54f));
            ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthStretch, 0.8f);
            ImGui.TableSetupColumn("Reason", ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableSetupColumn("Detail", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableHeadersRow();

            for (var i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(RenderPolicy.Label(entry.Area));
                ImGui.TableNextColumn();
                ImGui.TextColored(entry.Enabled ? ImGuiColors.SuccessForeground : ImGuiColors.WarningForeground, DiagnosticPresentation.OnOff(entry.Enabled));
                ImGui.TableNextColumn();
                ImGui.TextColored(WimhWidgets.PolicySourceColor(entry.Source), entry.Source.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(DiagnosticPresentation.ReasonShort(entry.Reason));
                ImGui.TableNextColumn();
                ImGui.TextWrapped(entry.Detail);
            }

            ImGui.EndTable();
        }
    }

    private void DrawActivityLogTab()
    {
        for (var i = 0; i < DiagnosticPresentation.ActivityCategoryLabels.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();
            var cat = (ActivityLogCategory)i;
            if (WimhWidgets.FilterChip(DiagnosticPresentation.ActivityCategoryLabels[i], this.logCategory == cat))
                this.logCategory = cat;
        }

        WimhWidgets.VerticalSpace(3f);

        ImGui.Checkbox($"Show all ({PluginLogBuffer.Capacity:N0})", ref this.showAllActivity);
        ImGui.SameLine();
        if (ImGui.Checkbox("Auto-scroll", ref this.autoScrollActivity) && this.autoScrollActivity)
            this.scrollActivityToBottom = true;

        var snapshot = this.RefreshActivity();
        var filtered = this.logCategory == ActivityLogCategory.All
            ? snapshot.Lines
            : snapshot.Lines.Where(line => DiagnosticPresentation.MatchesLogCategory(line, this.logCategory)).ToArray();

        ImGui.SameLine();
        if (ImGui.Button("Copy"))
        {
            ImGui.SetClipboardText(string.Join(Environment.NewLine, filtered));
            this.logCopiedAtUtc = DateTime.UtcNow;
        }

        ImGui.SameLine();
        if (ImGui.Button("Clear"))
        {
            this.logBuffer.Clear();
            snapshot = this.RefreshActivity();
            filtered = [];
        }

        if (this.logCopiedAtUtc is { } copiedAt && DateTime.UtcNow - copiedAt < CopyFeedbackDuration)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.SuccessForeground, "Copied");
        }

        ImGui.TextColored(
            ImGuiColors.DalamudGrey,
            $"Showing {filtered.Length:N0} entries (buffer total: {snapshot.TotalCount:N0})");

        if (ImGui.BeginChild("WimhActivityLines", new Vector2(0f, -1f), true))
        {
            if (filtered.Length == 0)
                ImGui.TextWrapped("No matching activity recorded.");

            ImGui.PushTextWrapPos(0f);
            foreach (var line in filtered)
                ImGui.TextUnformatted(line);
            ImGui.PopTextWrapPos();

            if (this.scrollActivityToBottom ||
                (this.autoScrollActivity && ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 2.0f))
                ImGui.SetScrollHereY(1.0f);
            this.scrollActivityToBottom = false;
        }

        ImGui.EndChild();
    }

    private void DrawDeveloperTab()
    {
        var game2D = this.renderHooks.Game2DUi.Diagnostics;
        var worldSpace = this.renderHooks.WorldSpaceUi.Diagnostics;
        var world3D = this.renderHooks.World3D.Diagnostics;
        var ctx = this.coordinator.CurrentContext;
        var manual = this.coordinator.GetManualOverrideSnapshot();

        ImGui.TextUnformatted($"SavedAppliedThisLogin: {this.coordinator.SavedAppliedThisLogin}");
        ImGui.TextUnformatted($"ManualOverride: TempRestored={manual.IsTemporarilyRestored}, ExpiresUtc={manual.RestoreExpiresUtc?.ToString("O") ?? "none"}, G2D={manual.Game2DUiOverride}, WS={manual.WorldSpaceUiOverride}, W3D={manual.World3DOverride}");
        ImGui.TextWrapped($"Context: LoggedIn={ctx.IsLoggedIn}, Active={ctx.IsWindowActive}, Minimized={ctx.IsWindowMinimized}, AFK={ctx.IsAfk}, Idle={ctx.IsIdle} ({ctx.IdleSeconds:0}s), Crafting={ctx.IsCrafting}, Combat={ctx.IsInCombat}, Duty={ctx.IsInDuty}, Cutscene={ctx.IsInCutscene}, GPose={ctx.IsInGpose}, Portrait={ctx.IsInPortrait}, BetweenAreas={ctx.IsBetweenAreas}, Battery={ctx.IsOnBattery}, DutyPopUtc={ctx.DutyPopUtc?.ToString("O") ?? "none"}, ExternalLease={ctx.HasExternalRestoreLease}");

        ImGui.Separator();
        DrawDeveloperHook("Game 2D UI", game2D);
        DrawDeveloperHook("World-space UI", worldSpace);
        DrawDeveloperHook("3D world", world3D);
    }

    private static void DrawDeveloperHook(string area, HookDiagnosticsSnapshot diagnostics)
    {
        ImGui.TextUnformatted(area);
        ImGui.TextWrapped(
            $"InstallState: {diagnostics.Status.InstallState}; PolicyState: {diagnostics.Status.PolicyState}; " +
            $"DiagnosticCode: {diagnostics.Status.DiagnosticCode}");
        ImGui.TextWrapped($"Last address resolution attempt: {diagnostics.ResolverDiagnostics}");
        ImGui.TextWrapped($"Last suppression UTC: {diagnostics.LastSuppressionUtc?.ToString("O") ?? "never"}");
        ImGui.Separator();
    }

    private PluginLogSnapshot RefreshActivity()
    {
        if (this.cachedLog is not { } cached ||
            cached.Version != this.logBuffer.Version ||
            this.cachedLogShowsAll != this.showAllActivity)
        {
            cached = this.logBuffer.Snapshot(this.showAllActivity ? PluginLogBuffer.Capacity : RecentActivityLines);
            this.cachedLog = cached;
            this.cachedLogShowsAll = this.showAllActivity;
        }

        return cached;
    }

    private PolicyTraceEntry[] RefreshTrace()
    {
        var version = this.coordinator.Trace.Version;
        if (this.cachedTrace is null || this.cachedTraceVersion != version)
        {
            this.cachedTrace = this.coordinator.Trace.Snapshot(PolicyTraceBuffer.DefaultCapacity);
            this.cachedTraceVersion = version;
        }

        return this.cachedTrace;
    }

    private string BuildDiagnosticReport()
    {
        var now = DateTime.UtcNow;
        var gpu = this.telemetry.Snapshot;
        var gpuSummary = gpu.Available
            ? $"VRAM {gpu.VramMb:N0} / {gpu.BudgetMb:N0} MB ({gpu.Status})"
            : $"Unavailable ({gpu.Status})";

        var input = new DiagnosticReportInput(
            GeneratedUtc: now,
            PluginVersion: typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "unknown",
            GameVersion: null,
            Decision: this.coordinator.CurrentDecision,
            SavedPolicy: this.coordinator.SavedPolicy,
            AutomationSummary: this.coordinator.AutomationSummary,
            AutomationEnabled: this.configuration.Automation?.Enabled ?? false,
            Game2D: this.renderHooks.Game2DUi.Diagnostics,
            WorldSpaceUi: this.renderHooks.WorldSpaceUi.Diagnostics,
            World3D: this.renderHooks.World3D.Diagnostics,
            GpuSummary: gpuSummary,
            ActiveLeases: this.coordinator.ExternalLeases.ActiveOwners(now),
            RecentTrace: this.coordinator.Trace.Snapshot(PolicyTraceBuffer.DefaultCapacity),
            RecentLogLines: this.logBuffer.Snapshot(50).Lines);

        return DiagnosticReportBuilder.Build(in input);
    }
}
