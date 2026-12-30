using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;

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

    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly ContextCollector contextCollector;
    private readonly HotkeyController hotkeys;
    private readonly GpuTelemetryService telemetry;
    private readonly TelemetryCoordinator telemetryCoordinator;
    private readonly EffectMeasurer effectMeasurer;
    private readonly DtrVramEntry dtr;
    private readonly PluginLogBuffer logBuffer;
    private readonly Action startEffectMeasurement;
    private readonly Action cancelEffectMeasurement;
    private readonly Func<EffectMeasureTickOutput?> getLastEffectTick;
    private readonly Func<GameFpsAdvice> readFpsAdvice;
    private readonly Action<bool> setNvmlEnabled;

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

    private GameFpsAdvice? cachedFpsAdvice;
    private DateTime? reportCopiedAtUtc;
    private DateTime? logCopiedAtUtc;

    public ManagementWindow(
        Configuration configuration,
        RenderHookController renderHooks,
        RenderPolicyCoordinator coordinator,
        ContextCollector contextCollector,
        HotkeyController hotkeys,
        GpuTelemetryService telemetry,
        TelemetryCoordinator telemetryCoordinator,
        EffectMeasurer effectMeasurer,
        DtrVramEntry dtr,
        PluginLogBuffer logBuffer,
        Action startEffectMeasurement,
        Action cancelEffectMeasurement,
        Func<EffectMeasureTickOutput?> getLastEffectTick,
        Func<GameFpsAdvice> readFpsAdvice,
        Action<bool> setNvmlEnabled)
        : base(UiText.ManagementWindowTitle)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.coordinator = coordinator;
        this.contextCollector = contextCollector;
        this.hotkeys = hotkeys;
        this.telemetry = telemetry;
        this.telemetryCoordinator = telemetryCoordinator;
        this.effectMeasurer = effectMeasurer;
        this.dtr = dtr;
        this.logBuffer = logBuffer;
        this.startEffectMeasurement = startEffectMeasurement;
        this.cancelEffectMeasurement = cancelEffectMeasurement;
        this.getLastEffectTick = getLastEffectTick;
        this.readFpsAdvice = readFpsAdvice;
        this.setNvmlEnabled = setNvmlEnabled;

        this.AllowBackgroundBlur = false;
        this.AllowClickthrough = false;
        this.Size = new Vector2(780f, 600f);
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
        if (tab == SettingsTab.Automation)
            this.cachedFpsAdvice = this.readFpsAdvice();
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
        var sectionWidth = WimhWidgets.Px(116f);
        if (WimhWidgets.PresetButton(Loc.T("common.settings"), this.activeSection == ManagementSection.Settings, sectionWidth))
            this.activeSection = ManagementSection.Settings;
        ImGui.SameLine();
        if (WimhWidgets.PresetButton(Loc.T("common.diagnostics"), this.activeSection == ManagementSection.Diagnostics, sectionWidth))
            this.activeSection = ManagementSection.Diagnostics;

        var copyLabel = Loc.T("mgmt.copy_report");
        var rightButtonWidth = Math.Max(WimhWidgets.Px(110f), ImGui.CalcTextSize(copyLabel).X + WimhWidgets.Px(20f));
        var showCopied = this.reportCopiedAtUtc is { } t && DateTime.UtcNow - t < CopyFeedbackDuration;
        var copiedLabel = Loc.T("common.copied");
        var copiedWidth = showCopied ? ImGui.CalcTextSize(copiedLabel).X + WimhWidgets.Px(12f) : 0f;
        var targetX = ImGui.GetWindowContentRegionMax().X - rightButtonWidth - copiedWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SameLine(targetX);
        else
            ImGui.SameLine();

        if (showCopied)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.SuccessForeground, copiedLabel);
            ImGui.SameLine();
        }

        if (ImGui.Button(copyLabel, new Vector2(rightButtonWidth, 0f)))
        {
            var report = this.BuildDiagnosticReport();
            ImGui.SetClipboardText(report);
            this.reportCopiedAtUtc = DateTime.UtcNow;
            this.logBuffer.Push("Diagnostic report copied to clipboard.");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("mgmt.copy_report_tooltip"));
    }

    private void DrawSettingsSection()
    {
        if (ImGui.BeginTabBar("WimhSettingsTabs"))
        {
            if (this.BeginSettingsTab(Loc.T("mgmt.tab_general"), SettingsTab.General))
            {
                this.DrawGeneralTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab(Loc.T("mgmt.tab_automation"), SettingsTab.Automation))
            {
                this.DrawAutomationTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab(Loc.T("mgmt.tab_shortcuts"), SettingsTab.Shortcuts))
            {
                this.DrawShortcutsTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab(Loc.T("mgmt.tab_recovery"), SettingsTab.Recovery))
            {
                this.DrawRecoveryTab();
                ImGui.EndTabItem();
            }

            if (this.BeginSettingsTab(Loc.T("mgmt.tab_view"), SettingsTab.View))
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

        if (ImGui.BeginTabItem($"{label}###SettingsTab_{tab}", flags))
        {
            this.activeSettingsTab = tab;
            return true;
        }

        return false;
    }

    private void DrawGeneralTab()
    {
        var autoApply = this.configuration.AutoApplyAfterLogin;
        if (ImGui.Checkbox(Loc.T("general.auto_apply"), ref autoApply))
        {
            this.configuration.AutoApplyAfterLogin = autoApply;
            this.configuration.Save();
            this.coordinator.Evaluate();
            this.logBuffer.Push($"Auto apply after login {(autoApply ? "enabled" : "disabled")}");
        }

        var openOnLogin = this.configuration.OpenOnLogin;
        if (ImGui.Checkbox(Loc.T("general.open_on_login"), ref openOnLogin))
        {
            this.configuration.OpenOnLogin = openOnLogin;
            this.configuration.Save();
            this.logBuffer.Push($"Open on login {(openOnLogin ? "enabled" : "disabled")}");
        }

        WimhWidgets.VerticalSpace(8f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(6f);

        ImGui.TextUnformatted(Loc.Tf("general.saved_preset", DiagnosticPresentation.PresetLabel(this.coordinator.SavedPolicy.MatchPreset())));
        WimhWidgets.VerticalSpace(3f);

        if (ImGui.Button(Loc.T("general.reset_full")))
        {
            this.configuration.Game2DUiEnabled = true;
            this.configuration.WorldSpaceUiEnabled = true;
            this.configuration.World3DEnabled = true;
            this.configuration.Save();
            this.coordinator.Evaluate();
            this.logBuffer.Push("Saved defaults reset to Full.");
        }

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("general.show_onboarding")))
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

        var enabled = rules.Enabled;
        if (ImGui.Checkbox(Loc.T("auto.enable"), ref enabled))
        {
            rules.Enabled = enabled;
            this.coordinator.SetAutomationSettings(rules, "settings");
        }

        ImGui.TextColored(ImGuiColors.DalamudGrey, Loc.Tf("auto.live_status", this.coordinator.GetAutomationStatusLine()));
        this.DrawLiveContextChips();

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted(Loc.T("auto.targets_header"));
        ImGui.BulletText(Loc.T("auto.target_3d_bullet"));
        var suppressWs = rules.SuppressWorldSpaceUi;
        if (ImGui.Checkbox(Loc.T("auto.target_ws"), ref suppressWs))
        {
            rules.SuppressWorldSpaceUi = suppressWs;
            changed = true;
        }
        WimhWidgets.DrawHelp(UiText.Game2DAutoSaveNote);

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted(Loc.T("auto.group_off"));

        var bg = rules.BackgroundEnabled;
        if (ImGui.Checkbox(Loc.T("auto.bg"), ref bg)) { rules.BackgroundEnabled = bg; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var bgDelay = rules.BackgroundDelaySeconds;
        if (ImGui.InputInt($"{Loc.T("auto.bg_delay")}##BgDelay", ref bgDelay))
        {
            rules.BackgroundDelaySeconds = Math.Clamp(bgDelay, 0, 600);
            changed = true;
        }

        var minOnly = rules.MinimizedOnly;
        if (ImGui.Checkbox(Loc.T("auto.minimized_only"), ref minOnly)) { rules.MinimizedOnly = minOnly; changed = true; }

        var afk = rules.AfkEnabled;
        if (ImGui.Checkbox(Loc.T("auto.afk"), ref afk)) { rules.AfkEnabled = afk; changed = true; }

        var idle = rules.IdleEnabled;
        if (ImGui.Checkbox(Loc.T("auto.idle"), ref idle)) { rules.IdleEnabled = idle; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var idleDelay = rules.IdleDelaySeconds;
        if (ImGui.InputInt($"{Loc.T("auto.idle_delay")}##IdleDelay", ref idleDelay))
        {
            rules.IdleDelaySeconds = Math.Clamp(idleDelay, 10, 3600);
            changed = true;
        }

        var crafting = rules.CraftingEnabled;
        if (ImGui.Checkbox(Loc.T("auto.crafting"), ref crafting)) { rules.CraftingEnabled = crafting; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var craftDelay = rules.CraftingDelaySeconds;
        if (ImGui.InputInt($"{Loc.T("auto.craft_delay")}##CraftDelay", ref craftDelay))
        {
            rules.CraftingDelaySeconds = Math.Clamp(craftDelay, 0, 300);
            changed = true;
        }

        var battery = rules.BatteryOnlyAuto;
        if (ImGui.Checkbox(Loc.T("auto.battery"), ref battery)) { rules.BatteryOnlyAuto = battery; changed = true; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WimhWidgets.Px(90f));
        var batteryDelay = rules.BatteryDelaySeconds;
        if (ImGui.InputInt($"{Loc.T("auto.battery_delay")}##BatteryDelay", ref batteryDelay))
        {
            rules.BatteryDelaySeconds = Math.Clamp(batteryDelay, 0, 600);
            changed = true;
        }
        WimhWidgets.DrawHelp(Loc.T("auto.battery_help"));

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        ImGui.TextUnformatted(Loc.T("auto.group_on"));

        var rCombat = rules.RestoreOnCombat;
        if (ImGui.Checkbox(Loc.T("auto.restore_combat"), ref rCombat)) { rules.RestoreOnCombat = rCombat; changed = true; }
        ImGui.SameLine();
        var rDuty = rules.RestoreOnDuty;
        if (ImGui.Checkbox(Loc.T("auto.restore_duty"), ref rDuty)) { rules.RestoreOnDuty = rDuty; changed = true; }
        ImGui.SameLine();
        var rCutscene = rules.RestoreOnCutscene;
        if (ImGui.Checkbox(Loc.T("auto.restore_cutscene"), ref rCutscene)) { rules.RestoreOnCutscene = rCutscene; changed = true; }
        ImGui.SameLine();
        var rGpose = rules.RestoreOnGpose;
        if (ImGui.Checkbox(Loc.T("auto.restore_gpose"), ref rGpose)) { rules.RestoreOnGpose = rGpose; changed = true; }
        ImGui.SameLine();
        var rPortrait = rules.RestoreOnPortrait;
        if (ImGui.Checkbox(Loc.T("auto.restore_portrait"), ref rPortrait)) { rules.RestoreOnPortrait = rPortrait; changed = true; }

        if (changed)
            this.coordinator.SetAutomationSettings(rules, "settings");

        WimhWidgets.VerticalSpace(8f);
        ImGui.Separator();
        this.DrawFpsAdvisorAndLimiter();
    }

    private void DrawLiveContextChips()
    {
        var ctx = this.contextCollector.LastSnapshot;
        ImGui.TextColored(ImGuiColors.DalamudGrey2, $"{Loc.T("auto.live_context")}:");
        ImGui.SameLine();
        WimhWidgets.StatusBadge(!ctx.IsWindowActive ? "BG" : "Active", !ctx.IsWindowActive ? ImGuiColors.WarningForeground : ImGuiColors.DalamudGrey);
        if (ctx.IsWindowMinimized) { ImGui.SameLine(); WimhWidgets.StatusBadge("Minimized", ImGuiColors.WarningForeground); }
        if (ctx.IsAfk) { ImGui.SameLine(); WimhWidgets.StatusBadge("AFK", ImGuiColors.WarningForeground); }
        if (ctx.IsIdle) { ImGui.SameLine(); WimhWidgets.StatusBadge($"Idle {ctx.IdleSeconds:0}s", ImGuiColors.WarningForeground); }
        if (ctx.IsCrafting) { ImGui.SameLine(); WimhWidgets.StatusBadge("Crafting", ImGuiColors.InfoForeground); }
        if (ctx.IsInCombat) { ImGui.SameLine(); WimhWidgets.StatusBadge("Combat", ImGuiColors.ErrorForeground); }
        if (ctx.IsInDuty) { ImGui.SameLine(); WimhWidgets.StatusBadge("Duty", ImGuiColors.InfoForeground); }
        if (ctx.IsInCutscene) { ImGui.SameLine(); WimhWidgets.StatusBadge("Cutscene", ImGuiColors.InfoForeground); }
        if (ctx.IsInGpose) { ImGui.SameLine(); WimhWidgets.StatusBadge("GPose", ImGuiColors.InfoForeground); }
        if (ctx.IsInPortrait) { ImGui.SameLine(); WimhWidgets.StatusBadge("Portrait", ImGuiColors.InfoForeground); }
        if (ctx.IsBetweenAreas) { ImGui.SameLine(); WimhWidgets.StatusBadge("Loading", ImGuiColors.WarningForeground); }
    }

    private void DrawFpsAdvisorAndLimiter()
    {
        this.cachedFpsAdvice ??= this.readFpsAdvice();
        var advice = this.cachedFpsAdvice.Value;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Loc.T("auto.fps_advisor_title"));
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.T("common.refresh")))
        {
            this.cachedFpsAdvice = this.readFpsAdvice();
            advice = this.cachedFpsAdvice.Value;
        }

        var color = advice.Severity switch
        {
            GameFpsAdviceSeverity.Good => ImGuiColors.SuccessForeground,
            GameFpsAdviceSeverity.Hint => ImGuiColors.WarningForeground,
            _ => ImGuiColors.InfoForeground,
        };
        WimhWidgets.DrawWrapped(color, advice.Summary);
        foreach (var rec in advice.Recommendations)
            ImGui.BulletText(rec);

        if (advice.ChillFramesLoaded)
        {
            WimhWidgets.VerticalSpace(2f);
            WimhWidgets.DrawWrapped(ImGuiColors.InfoForeground, Loc.T("auto.chillframes_notice"));
        }

        WimhWidgets.VerticalSpace(6f);
        var ecoFps = this.configuration.EcoFpsLimitEnabled;
        if (ImGui.Checkbox(Loc.T("auto.eco_fps_enable"), ref ecoFps))
        {
            this.configuration.EcoFpsLimitEnabled = ecoFps;
            this.configuration.Save();
            this.logBuffer.Push($"Eco FPS limiter {(ecoFps ? "enabled" : "disabled")}.");
        }

        ImGui.SetNextItemWidth(WimhWidgets.Px(160f));
        var fps = EcoFpsLimiterPolicy.ClampTargetFps(this.configuration.EcoFpsLimit);
        if (ImGui.SliderInt(Loc.T("auto.eco_fps_target"), ref fps, EcoFpsLimiterPolicy.MinTargetFps, EcoFpsLimiterPolicy.MaxTargetFps))
        {
            this.configuration.EcoFpsLimit = fps;
            this.configuration.Save();
        }

        WimhWidgets.DrawHelp(Loc.T("auto.eco_fps_help"));
    }

    private void DrawShortcutsTab()
    {
        if (ImGui.BeginTable("WimhShortcutsTable", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthStretch, 1.4f);
            ImGui.TableSetupColumn("Binding", ImGuiTableColumnFlags.WidthStretch, 1.1f);

            foreach (var action in HotkeyController.Actions)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(HotkeyController.Label(action));
                ImGui.TableNextColumn();
                this.hotkeys.DrawBinding(action);
            }

            ImGui.EndTable();
        }

        var conflicts = this.hotkeys.GetConflicts();
        if (conflicts.Count > 0)
        {
            WimhWidgets.VerticalSpace(4f);
            foreach (var conflict in conflicts)
            {
                WimhWidgets.DrawWrapped(
                    ImGuiColors.WarningForeground,
                    Loc.Tf(
                        "shortcuts.conflict_warning",
                        HotkeyController.Label(conflict.First),
                        HotkeyController.Label(conflict.Second),
                        this.hotkeys.Describe(conflict.First)));
            }
        }

        WimhWidgets.VerticalSpace(8f);
        WimhWidgets.DrawHelp(UiText.RestoreAllHelp);
        WimhWidgets.DrawHelp(UiText.HotkeyHelp);
    }

    private void DrawRecoveryTab()
    {
        var showRecoveryBar = this.configuration.ShowRecoveryBar;
        if (ImGui.Checkbox(Loc.T("recovery.show_bar"), ref showRecoveryBar))
        {
            this.configuration.ShowRecoveryBar = showRecoveryBar;
            this.configuration.Save();
            this.logBuffer.Push($"Recovery bar {(showRecoveryBar ? "enabled" : "disabled")}");
        }

        var cornerLabels = RecoveryBarLayout.GetLocalizedCornerLabels();
        ImGui.SetNextItemWidth(WimhWidgets.Px(180f));
        var cornerIndex = (int)RecoveryBarLayout.Normalize(this.configuration.RecoveryBarCorner);
        if (ImGui.Combo(Loc.T("recovery.corner"), ref cornerIndex, cornerLabels, cornerLabels.Length))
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
        if (ImGui.Checkbox(Loc.T("recovery.confirm_2d"), ref confirm))
        {
            this.configuration.ConfirmGame2DOff = confirm;
            this.configuration.Save();
        }

        if (this.configuration.HasConfirmedGame2DOffOnce)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.T("recovery.ask_again")))
            {
                this.configuration.HasConfirmedGame2DOffOnce = false;
                this.configuration.Save();
            }
        }

        WimhWidgets.DrawHelp(Loc.T("recovery.forced_note"));

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(6f);

        var blackoutStandby = this.configuration.ShowBlackoutStandby;
        if (ImGui.Checkbox(Loc.T("recovery.standby_overlay"), ref blackoutStandby))
        {
            this.configuration.ShowBlackoutStandby = blackoutStandby;
            this.configuration.Save();
            this.logBuffer.Push($"Blackout standby screen {(blackoutStandby ? "enabled" : "disabled")}.");
        }
        WimhWidgets.DrawHelp(Loc.T("recovery.standby_help"));
    }

    private void DrawViewTab()
    {
        string[] dtrLabels =
        [
            Loc.T("view.dtr_hidden"),
            Loc.T("view.dtr_compact"),
            Loc.T("view.dtr_vram_only"),
            Loc.T("view.dtr_status_only"),
            Loc.T("view.dtr_detailed"),
        ];

        ImGui.SetNextItemWidth(WimhWidgets.Px(260f));
        var modeIndex = Math.Clamp((int)this.configuration.DtrDisplayMode, 0, dtrLabels.Length - 1);
        if (ImGui.Combo(Loc.T("view.dtr_mode"), ref modeIndex, dtrLabels, dtrLabels.Length))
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
        ImGui.TextColored(ImGuiColors.DalamudGrey, Loc.T("view.future_header"));

        var autoTrim = this.configuration.AutoTrimOnMinimize;
        if (ImGui.Checkbox(Loc.T("view.auto_trim"), ref autoTrim))
        {
            this.configuration.AutoTrimOnMinimize = autoTrim;
            this.configuration.Save();
            this.logBuffer.Push($"Auto DXGI Trim on minimize {(autoTrim ? "enabled" : "disabled")}.");
        }
        WimhWidgets.DrawHelp(Loc.T("view.auto_trim_help"));

        var nvml = this.configuration.EnableNvmlPower;
        if (ImGui.Checkbox(Loc.T("view.nvml"), ref nvml))
        {
            this.configuration.EnableNvmlPower = nvml;
            this.configuration.Save();
            this.setNvmlEnabled(nvml);
            this.logBuffer.Push($"NVML board power telemetry {(nvml ? "enabled" : "disabled")}.");
        }
        WimhWidgets.DrawHelp(Loc.T("view.nvml_help"));
    }

    private void DrawDiagnosticsSection()
    {
        if (ImGui.BeginTabBar("WimhDiagnosticsTabs"))
        {
            if (this.BeginDiagnosticsTab(Loc.T("mgmt.tab_hooks"), DiagnosticsTab.Hooks))
            {
                this.DrawHooksTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab(Loc.T("mgmt.tab_trace"), DiagnosticsTab.PolicyTrace))
            {
                this.DrawPolicyTraceTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab(Loc.T("mgmt.tab_activity"), DiagnosticsTab.ActivityLog))
            {
                this.DrawActivityLogTab();
                ImGui.EndTabItem();
            }

            if (this.BeginDiagnosticsTab(Loc.T("mgmt.tab_developer"), DiagnosticsTab.Developer))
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

        if (ImGui.BeginTabItem($"{label}###DiagnosticsTab_{tab}", flags))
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
        var snap = this.telemetryCoordinator.Snapshot;

        if (ImGui.BeginTable("WimhHooksTable", 8,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn(Loc.T("diag.col_area"), ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn(Loc.T("diag.col_saved"), ImGuiTableColumnFlags.WidthStretch, 0.55f);
            ImGui.TableSetupColumn(Loc.T("diag.col_effective"), ImGuiTableColumnFlags.WidthStretch, 0.65f);
            ImGui.TableSetupColumn(Loc.T("diag.col_source"), ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn(Loc.T("diag.col_hook"), ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn(Loc.T("diag.col_calls"), ImGuiTableColumnFlags.WidthStretch, 0.7f);
            ImGui.TableSetupColumn(Loc.T("diag.col_suppressions"), ImGuiTableColumnFlags.WidthStretch, 0.9f);
            ImGui.TableSetupColumn(Loc.T("diag.col_last_call"), ImGuiTableColumnFlags.WidthStretch, 0.85f);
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

        ImGui.TextUnformatted($"{snap.PrimaryText}   |   {snap.SecondaryText}");
        ImGui.TextColored(ImGuiColors.DalamudGrey, $"GPU: {snap.GpuStatus} ({snap.GpuEngineInstanceCount} engines) | DXGI: {snap.VramStatus}");
        WimhWidgets.DrawHelp(UiText.BudgetHelp);

        if (ImGui.Button(Loc.T("diag.manual_trim")))
        {
            this.telemetry.RequestTrim(out var message);
            this.logBuffer.Push(message);
        }

        ImGui.SameLine();
        WimhWidgets.DrawHelp(UiText.TrimHelp);

        WimhWidgets.VerticalSpace(6f);
        ImGui.Separator();
        this.DrawMeasureEffectSection();

        var leases = this.coordinator.ExternalLeases.ActiveOwners(now);
        if (leases.Length > 0)
        {
            WimhWidgets.VerticalSpace(6f);
            ImGui.Separator();
            ImGui.TextUnformatted(Loc.T("diag.active_leases"));
            foreach (var (owner, expiresUtc) in leases)
                ImGui.BulletText($"{owner} until {expiresUtc.ToLocalTime():HH:mm:ss}");
        }
    }

    private void DrawMeasureEffectSection()
    {
        ImGui.TextUnformatted(Loc.T("diag.measure_title"));
        WimhWidgets.DrawHelp(Loc.T("diag.measure_help"));

        var isRunning = this.effectMeasurer.IsRunning;
        if (!isRunning)
        {
            if (ImGui.Button(Loc.T("diag.measure_start")))
                this.startEffectMeasurement();
        }
        else
        {
            var tick = this.getLastEffectTick();
            var progress = tick is { } t ? (float)Math.Clamp(t.Progress, 0.0, 1.0) : 0f;
            var status = tick?.StatusText ?? "Measuring...";
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, ImGuiColors.InfoForeground);
            ImGui.ProgressBar(progress, new Vector2(WimhWidgets.Px(320f), WimhWidgets.Px(18f)), status);
            ImGui.PopStyleColor();
            ImGui.SameLine();
            if (ImGui.Button(Loc.T("common.cancel")))
                this.cancelEffectMeasurement();
        }

        if (this.effectMeasurer.LastResult is { } result)
        {
            WimhWidgets.VerticalSpace(3f);
            if (!string.IsNullOrWhiteSpace(result.AbortReason))
            {
                WimhWidgets.DrawWrapped(ImGuiColors.WarningForeground, result.AbortReason);
            }
            else
            {
                var onGpu = GpuMetricsMath.FormatGpuPercent(result.OnGpuMedian);
                var offGpu = GpuMetricsMath.FormatGpuPercent(result.OffGpuMedian);
                var onFps = result.OnFpsMedian > 0 ? GpuMetricsMath.FormatFps(result.OnFpsMedian) : "-- FPS";
                var offFps = result.OffFpsMedian > 0 ? GpuMetricsMath.FormatFps(result.OffFpsMedian) : "-- FPS";
                var onVram = GpuMetricsMath.FormatVramShort(result.OnVramMedianMb.HasValue, result.OnVramMedianMb ?? 0);
                var offVram = GpuMetricsMath.FormatVramShort(result.OffVramMedianMb.HasValue, result.OffVramMedianMb ?? 0);
                var delta = GpuMetricsMath.ComputeVramDeltaMb(result.OnVramMedianMb, result.OffVramMedianMb);
                var deltaText = delta is { } d ? $"{(d >= 0 ? "+" : "")}{d:N0} MB" : "--";

                ImGui.BulletText(Loc.Tf("diag.measure_result_gpu", onGpu, offGpu));
                ImGui.BulletText(Loc.Tf("diag.measure_result_fps", onFps, offFps));
                ImGui.BulletText(Loc.Tf("diag.measure_result_vram", onVram, offVram, deltaText));
                ImGui.TextColored(ImGuiColors.DalamudGrey, Loc.Tf("diag.measure_samples", result.OnSamples, result.OffSamples));
                WimhWidgets.DrawHelp(Loc.T("diag.measure_note"));
            }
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
        if (ImGui.Button(Loc.T("diag.clear_trace")))
        {
            this.coordinator.Trace.Clear();
            this.cachedTrace = null;
            this.cachedTraceVersion = -1;
        }

        var entries = this.RefreshTrace();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Loc.Tf("diag.trace_count", entries.Length, PolicyTraceBuffer.DefaultCapacity));

        if (ImGui.BeginTable("WimhTraceTable", 6,
            ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
            ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp,
            new Vector2(0f, -1f)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn(Loc.T("diag.col_time"), ImGuiTableColumnFlags.WidthFixed, WimhWidgets.Px(72f));
            ImGui.TableSetupColumn(Loc.T("diag.col_area"), ImGuiTableColumnFlags.WidthStretch, 0.9f);
            ImGui.TableSetupColumn(Loc.T("diag.col_state"), ImGuiTableColumnFlags.WidthFixed, WimhWidgets.Px(54f));
            ImGui.TableSetupColumn(Loc.T("diag.col_source"), ImGuiTableColumnFlags.WidthStretch, 0.8f);
            ImGui.TableSetupColumn(Loc.T("diag.col_reason"), ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableSetupColumn(Loc.T("diag.col_detail"), ImGuiTableColumnFlags.WidthStretch, 1.6f);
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
        var categoryLabels = DiagnosticPresentation.GetActivityCategoryLabels();
        for (var i = 0; i < categoryLabels.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();
            var cat = (ActivityLogCategory)i;
            if (WimhWidgets.FilterChip(categoryLabels[i], this.logCategory == cat))
                this.logCategory = cat;
        }

        WimhWidgets.VerticalSpace(3f);

        ImGui.Checkbox(Loc.Tf("diag.log_all", PluginLogBuffer.Capacity.ToString("N0")), ref this.showAllActivity);
        ImGui.SameLine();
        if (ImGui.Checkbox(Loc.T("diag.log_autoscroll"), ref this.autoScrollActivity) && this.autoScrollActivity)
            this.scrollActivityToBottom = true;

        var snapshot = this.RefreshActivity();
        var filtered = this.logCategory == ActivityLogCategory.All
            ? snapshot.Lines
            : snapshot.Lines.Where(line => DiagnosticPresentation.MatchesLogCategory(line, this.logCategory)).ToArray();

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("common.copy")))
        {
            ImGui.SetClipboardText(string.Join(Environment.NewLine, filtered));
            this.logCopiedAtUtc = DateTime.UtcNow;
        }

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("common.clear")))
        {
            this.logBuffer.Clear();
            snapshot = this.RefreshActivity();
            filtered = [];
        }

        if (this.logCopiedAtUtc is { } copiedAt && DateTime.UtcNow - copiedAt < CopyFeedbackDuration)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.SuccessForeground, Loc.T("common.copied"));
        }

        ImGui.TextColored(
            ImGuiColors.DalamudGrey,
            Loc.Tf("diag.log_count", filtered.Length.ToString("N0"), snapshot.TotalCount.ToString("N0")));

        if (ImGui.BeginChild("WimhActivityLines", new Vector2(0f, -1f), true))
        {
            if (filtered.Length == 0)
                ImGui.TextWrapped(Loc.T("diag.log_empty"));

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
        var snap = this.telemetryCoordinator.Snapshot;
        var gpuSummary = $"{snap.PrimaryText} | {snap.SecondaryText} (PDH: {snap.GpuStatus}, DXGI: {snap.VramStatus})";

        var input = new DiagnosticReportInput(
            GeneratedUtc: now,
            PluginVersion: typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "unknown",
            GameVersion: null,
            Decision: this.coordinator.CurrentDecision,
            SavedPolicy: this.coordinator.SavedPolicy,
            AutomationSummary: this.coordinator.GetAutomationStatusLine(),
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
