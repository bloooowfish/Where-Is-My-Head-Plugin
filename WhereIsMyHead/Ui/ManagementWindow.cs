using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
        this.Size = new Vector2(840f, 600f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(660f, 500f),
            MaximumSize = new Vector2(1440f, 1000f),
        };
    }

    public void OpenSettings(SettingsTab tab = SettingsTab.General)
    {
        this.activeSection = ManagementSection.Settings;
        this.activeSettingsTab = tab;
        if (tab == SettingsTab.Automation)
            this.cachedFpsAdvice = this.readFpsAdvice();
        this.IsOpen = true;
    }

    public void OpenDiagnostics(DiagnosticsTab tab = DiagnosticsTab.Hooks)
    {
        this.activeSection = ManagementSection.Diagnostics;
        this.activeDiagnosticsTab = tab;
        this.IsOpen = true;
    }

    public override bool DrawConditions() =>
        !RecoveryVisibilityPolicy.ShouldHideNormalWindows(
            PluginServices.GameGui.GameUiHidden,
            MainWindow.IsCutsceneActive());

    public override void PreDraw()
    {
        this.WindowName = $"{Loc.T("mgmt.window_title")}###WhereIsMyHeadManagement";
        WimhTheme.PushForWindow(this.configuration.UseCustomDarkTheme);
    }

    public override void PostDraw() =>
        WimhTheme.PopForWindow();

    public override void OnClose()
    {
        this.hotkeys.CancelRecording();
        base.OnClose();
    }

    public override void Draw()
    {
        WimhTheme.TitleBarAccent();
        using var content = WimhTheme.WindowContent();

        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            this.hotkeys.CancelRecording();

        var sidebarWidth = WimhWidgets.Px(188f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(12f, 12f));
        const ImGuiWindowFlags sidebarFlags =
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.AlwaysUseWindowPadding;

        if (ImGui.BeginChild("WimhMgmtSidebar", new Vector2(sidebarWidth, 0f), false, sidebarFlags))
        {
            DrawSidebarBackground();

            WimhWidgets.DrawIcon(FontAwesomeIcon.Cube, WimhTheme.AccentHover);
            ImGui.SameLine(0f, WimhWidgets.Px(8f));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, "Where Is My Head");
            ImGui.TextColored(WimhTheme.ActiveTextMuted, Loc.T("mgmt.sidebar_subtitle"));

            ImGui.Spacing();
            WimhTheme.GradientDivider();
            ImGui.Spacing();

            var navWidth = MathF.Max(WimhWidgets.Px(60f), ImGui.GetContentRegionAvail().X);
            var autoEnabled = this.configuration.Automation?.Enabled ?? false;
            var anyHookFault = this.HasAnyHookFailure();

            var footerBtnH = ImGui.GetFrameHeight() + WimhWidgets.Px(4f);
            var footerReserve = footerBtnH + WimhWidgets.Px(14f);
            var navAreaH = MathF.Max(WimhWidgets.Px(40f), ImGui.GetContentRegionAvail().Y - footerReserve);

            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, WimhWidgets.Px(8f, 3f));
            if (ImGui.BeginChild("WimhMgmtNavScroll", new Vector2(navWidth, navAreaH), false))
            {
                var innerNavW = MathF.Max(WimhWidgets.Px(50f), ImGui.GetContentRegionAvail().X);
                ImGui.TextColored(WimhTheme.ActiveTextFaint, Loc.T("common.settings"));
                this.DrawSettingsNav(SettingsTab.General, FontAwesomeIcon.SlidersH, Loc.T("mgmt.tab_general"), innerNavW);
                this.DrawSettingsNav(SettingsTab.Automation, FontAwesomeIcon.Bolt, Loc.T("mgmt.tab_automation"), innerNavW, autoEnabled ? WimhTheme.Success : null);
                this.DrawSettingsNav(SettingsTab.Shortcuts, FontAwesomeIcon.Keyboard, Loc.T("mgmt.tab_shortcuts"), innerNavW);
                this.DrawSettingsNav(SettingsTab.Recovery, FontAwesomeIcon.ShieldAlt, Loc.T("mgmt.tab_recovery"), innerNavW);
                this.DrawSettingsNav(SettingsTab.View, FontAwesomeIcon.Eye, Loc.T("mgmt.tab_view"), innerNavW);

                WimhWidgets.VerticalSpace(6f);
                ImGui.TextColored(WimhTheme.ActiveTextFaint, Loc.T("common.diagnostics"));
                this.DrawDiagnosticsNav(DiagnosticsTab.Hooks, FontAwesomeIcon.Stethoscope, Loc.T("mgmt.tab_hooks"), innerNavW, anyHookFault ? WimhTheme.Danger : null);
                this.DrawDiagnosticsNav(DiagnosticsTab.PolicyTrace, FontAwesomeIcon.History, Loc.T("mgmt.tab_trace"), innerNavW);
                this.DrawDiagnosticsNav(DiagnosticsTab.ActivityLog, FontAwesomeIcon.List, Loc.T("mgmt.tab_activity"), innerNavW);
                this.DrawDiagnosticsNav(DiagnosticsTab.Developer, FontAwesomeIcon.Wrench, Loc.T("mgmt.tab_developer"), innerNavW);
            }

            ImGui.EndChild();
            ImGui.PopStyleVar();

            this.DrawSidebarFooter(navWidth);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar();

        ImGui.SameLine(0f, WimhWidgets.Px(12f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(4f, 2f));
        if (ImGui.BeginChild("WimhMgmtContent", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (this.activeSection == ManagementSection.Settings)
            {
                switch (this.activeSettingsTab)
                {
                    case SettingsTab.General:
                        this.DrawGeneralTab();
                        break;
                    case SettingsTab.Automation:
                        this.DrawAutomationTab();
                        break;
                    case SettingsTab.Shortcuts:
                        this.DrawShortcutsTab();
                        break;
                    case SettingsTab.Recovery:
                        this.DrawRecoveryTab();
                        break;
                    case SettingsTab.View:
                        this.DrawViewTab();
                        break;
                }
            }
            else
            {
                switch (this.activeDiagnosticsTab)
                {
                    case DiagnosticsTab.Hooks:
                        this.DrawHooksTab();
                        break;
                    case DiagnosticsTab.PolicyTrace:
                        this.DrawPolicyTraceTab();
                        break;
                    case DiagnosticsTab.ActivityLog:
                        this.DrawActivityLogTab();
                        break;
                    case DiagnosticsTab.Developer:
                        this.DrawDeveloperTab();
                        break;
                }
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleVar();

        this.hotkeys.EndFrame();
    }

    private bool HasAnyHookFailure() =>
        DiagnosticPresentation.HasCurrentFailure(this.renderHooks.Game2DUi.Diagnostics) ||
        DiagnosticPresentation.HasCurrentFailure(this.renderHooks.WorldSpaceUi.Diagnostics) ||
        DiagnosticPresentation.HasCurrentFailure(this.renderHooks.World3D.Diagnostics);

    private void DrawSettingsNav(SettingsTab tab, FontAwesomeIcon icon, string label, float width, Vector4? dotColor = null)
    {
        var selected = this.activeSection == ManagementSection.Settings && this.activeSettingsTab == tab;
        if (WimhWidgets.NavItem($"##WimhNavS_{(int)tab}", icon, label, selected, width, dotColor))
        {
            this.activeSection = ManagementSection.Settings;
            this.activeSettingsTab = tab;
            if (tab == SettingsTab.Automation)
                this.cachedFpsAdvice = this.readFpsAdvice();
        }
    }

    private void DrawDiagnosticsNav(DiagnosticsTab tab, FontAwesomeIcon icon, string label, float width, Vector4? dotColor = null)
    {
        var selected = this.activeSection == ManagementSection.Diagnostics && this.activeDiagnosticsTab == tab;
        if (WimhWidgets.NavItem($"##WimhNavD_{(int)tab}", icon, label, selected, width, dotColor))
        {
            this.activeSection = ManagementSection.Diagnostics;
            this.activeDiagnosticsTab = tab;
        }
    }

    private void DrawSidebarFooter(float width)
    {
        var style = ImGui.GetStyle();
        var bottomPad = style.WindowPadding.Y;
        var btnH = ImGui.GetFrameHeight() + WimhWidgets.Px(4f);
        var dividerGap = WimhWidgets.Px(8f);
        var targetBtnY = MathF.Max(ImGui.GetCursorPosY() + dividerGap, ImGui.GetWindowHeight() - bottomPad - btnH);

        var winPos = ImGui.GetWindowPos();
        var divY = winPos.Y + targetBtnY - dividerGap;
        var leftX = winPos.X + style.WindowPadding.X;
        ImGui.GetWindowDrawList().AddLine(
            new Vector2(leftX, divY),
            new Vector2(leftX + width, divY),
            WimhTheme.U32(WimhTheme.ActiveBorder),
            1f);

        ImGui.SetCursorPosY(targetBtnY);

        var showCopied = this.reportCopiedAtUtc is { } t && DateTime.UtcNow - t < CopyFeedbackDuration;
        var btnLabel = showCopied ? Loc.T("common.copied") : Loc.T("mgmt.copy_report");
        if (showCopied)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.Success with { W = 0.22f });
            ImGui.PushStyleColor(ImGuiCol.Border, WimhTheme.Success);
            ImGui.PushStyleColor(ImGuiCol.Text, WimhTheme.Success);
        }

        if (ImGui.Button(btnLabel, new Vector2(width, btnH)))
        {
            var report = this.BuildDiagnosticReport();
            ImGui.SetClipboardText(report);
            this.reportCopiedAtUtc = DateTime.UtcNow;
            this.logBuffer.Push("Diagnostic report copied to clipboard.");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(Loc.T("mgmt.copy_report_tooltip"));
        }

        if (showCopied)
            ImGui.PopStyleColor(3);
    }

    private static void DrawSidebarBackground()
    {
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var rounding = WimhWidgets.Px(WimhTheme.RadiusLg);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, WimhTheme.U32(WimhTheme.ActiveSidebar), rounding);

        if (WimhTheme.IsCustomDarkActive)
        {
            var inset = new Vector2(1f, 1f);
            var washStart = min + inset;
            var peakY = MathF.Min(max.Y - 1f, min.Y + WimhWidgets.Px(34f));
            var endY = MathF.Min(max.Y - 1f, min.Y + MathF.Min(WimhWidgets.Px(140f), (max.Y - min.Y) * 0.45f));
            var zeroWash = WimhTheme.U32(WimhTheme.AccentSoft with { W = 0f });
            var peakWash = WimhTheme.U32(WimhTheme.AccentSoft with { W = 0.09f });

            if (peakY > washStart.Y + 1f && endY > peakY + 1f)
            {
                draw.AddRectFilledMultiColor(washStart, new Vector2(max.X - 1f, peakY), zeroWash, zeroWash, peakWash, peakWash);
                draw.AddRectFilledMultiColor(new Vector2(washStart.X, peakY), new Vector2(max.X - 1f, endY), peakWash, peakWash, zeroWash, zeroWash);
            }
        }

        draw.AddRect(min, max, WimhTheme.U32(WimhTheme.ActiveBorder), rounding);
    }

    private void DrawGeneralTab()
    {
        using (WimhTheme.Card("gen_startup", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.SlidersH, Loc.T("general.card_startup"));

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

            WimhTheme.SubtleDivider();
            ImGui.TextColored(
                WimhTheme.ActiveTextMuted,
                Loc.Tf("general.saved_preset", DiagnosticPresentation.PresetLabel(this.coordinator.SavedPolicy.MatchPreset())));

            WimhWidgets.VerticalSpace(2f);
            if (WimhWidgets.SecondaryButton(Loc.T("general.reset_full")))
            {
                this.configuration.Game2DUiEnabled = true;
                this.configuration.WorldSpaceUiEnabled = true;
                this.configuration.World3DEnabled = true;
                this.configuration.Save();
                this.coordinator.Evaluate();
                this.logBuffer.Push("Saved defaults reset to Full.");
            }

            ImGui.SameLine();
            if (WimhWidgets.SecondaryButton(Loc.T("general.show_onboarding")))
            {
                this.configuration.OnboardingCompleted = false;
                this.configuration.Save();
                this.logBuffer.Push("Onboarding card reset.");
            }
        }
    }

    private void DrawAutomationTab()
    {
        var rules = this.configuration.Automation ??= new AutomationSettings();
        var changed = false;
        var autoState = this.coordinator.GetAutomationUiState(DateTime.UtcNow);

        // Card 1: Master switch + localized live status + context pills
        using (WimhTheme.Card("auto_master", 14f))
        {
            WimhWidgets.DrawIcon(FontAwesomeIcon.Bolt, rules.Enabled ? WimhTheme.Success : WimhTheme.ActiveTextFaint);
            ImGui.SameLine(0f, WimhWidgets.Px(7f));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("auto.enable"));

            var switchW = WimhWidgets.Px(38f);
            ImGui.SameLine();
            var rightX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - switchW;
            if (rightX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(rightX);
            var next = WimhWidgets.ToggleSwitch("##AutoTabMasterSwitch", rules.Enabled, out var clicked);
            if (clicked)
            {
                rules.Enabled = next;
                this.coordinator.SetAutomationSettings(rules, "settings");
            }

            ImGui.TextColored(WimhTheme.ActiveTextMuted, DiagnosticPresentation.FormatAutomationStatus(in autoState));
            WimhTheme.SubtleDivider();
            this.DrawLiveContextChips();
        }

        // Card 2: Target layers
        using (WimhTheme.Card("auto_targets", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.LayerGroup, Loc.T("auto.targets_header"));
            ImGui.BulletText(Loc.T("auto.target_3d_bullet"));
            var suppressWs = rules.SuppressWorldSpaceUi;
            if (ImGui.Checkbox(Loc.T("auto.target_ws"), ref suppressWs))
            {
                rules.SuppressWorldSpaceUi = suppressWs;
                changed = true;
            }
            WimhWidgets.DrawHelp(UiText.Game2DAutoSaveNote);
        }

        // Card 3: Aligned 2-column triggers table (Checkbox left | right-aligned InputInt + unit)
        using (WimhTheme.Card("auto_off_triggers", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.Moon, Loc.T("auto.group_off"));
            if (ImGui.BeginTable("WimhAutoTriggersTable", 2, ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Trigger", ImGuiTableColumnFlags.WidthStretch, 1.8f);
                ImGui.TableSetupColumn("Delay", ImGuiTableColumnFlags.WidthFixed, WimhWidgets.Px(160f));

                var bg = rules.BackgroundEnabled;
                var bgDelay = rules.BackgroundDelaySeconds;
                if (DrawTriggerRow(Loc.T("auto.bg"), ref bg, Loc.T("auto.bg_delay"), "##BgDelay", ref bgDelay, 0, 600))
                {
                    rules.BackgroundEnabled = bg;
                    rules.BackgroundDelaySeconds = bgDelay;
                    changed = true;
                }

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Indent(WimhWidgets.Px(20f));
                var minOnly = rules.MinimizedOnly;
                if (ImGui.Checkbox(Loc.T("auto.minimized_only"), ref minOnly))
                {
                    rules.MinimizedOnly = minOnly;
                    changed = true;
                }
                ImGui.Unindent(WimhWidgets.Px(20f));
                ImGui.TableNextColumn();

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var afk = rules.AfkEnabled;
                if (ImGui.Checkbox(Loc.T("auto.afk"), ref afk))
                {
                    rules.AfkEnabled = afk;
                    changed = true;
                }
                ImGui.TableNextColumn();

                var idle = rules.IdleEnabled;
                var idleDelay = rules.IdleDelaySeconds;
                if (DrawTriggerRow(Loc.T("auto.idle"), ref idle, Loc.T("auto.idle_delay"), "##IdleDelay", ref idleDelay, 10, 3600))
                {
                    rules.IdleEnabled = idle;
                    rules.IdleDelaySeconds = idleDelay;
                    changed = true;
                }

                var crafting = rules.CraftingEnabled;
                var craftDelay = rules.CraftingDelaySeconds;
                if (DrawTriggerRow(Loc.T("auto.crafting"), ref crafting, Loc.T("auto.craft_delay"), "##CraftDelay", ref craftDelay, 0, 300))
                {
                    rules.CraftingEnabled = crafting;
                    rules.CraftingDelaySeconds = craftDelay;
                    changed = true;
                }

                var battery = rules.BatteryOnlyAuto;
                var batteryDelay = rules.BatteryDelaySeconds;
                if (DrawTriggerRow(Loc.T("auto.battery"), ref battery, Loc.T("auto.battery_delay"), "##BatteryDelay", ref batteryDelay, 0, 600))
                {
                    rules.BatteryOnlyAuto = battery;
                    rules.BatteryDelaySeconds = batteryDelay;
                    changed = true;
                }

                ImGui.EndTable();
            }

            WimhWidgets.DrawHelp(Loc.T("auto.battery_help"));
        }

        // Card 4: Tidy 2-column checkbox grid for auto-restore triggers
        using (WimhTheme.Card("auto_restore_triggers", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.ShieldAlt, Loc.T("auto.group_on"), Loc.T("auto.group_on_sub"));
            if (ImGui.BeginTable("WimhRestoreGrid", 2, ImGuiTableFlags.SizingStretchSame))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var rCombat = rules.RestoreOnCombat;
                if (ImGui.Checkbox(Loc.T("auto.restore_combat"), ref rCombat)) { rules.RestoreOnCombat = rCombat; changed = true; }
                ImGui.TableNextColumn();
                var rDuty = rules.RestoreOnDuty;
                if (ImGui.Checkbox(Loc.T("auto.restore_duty"), ref rDuty)) { rules.RestoreOnDuty = rDuty; changed = true; }

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var rCutscene = rules.RestoreOnCutscene;
                if (ImGui.Checkbox(Loc.T("auto.restore_cutscene"), ref rCutscene)) { rules.RestoreOnCutscene = rCutscene; changed = true; }
                ImGui.TableNextColumn();
                var rGpose = rules.RestoreOnGpose;
                if (ImGui.Checkbox(Loc.T("auto.restore_gpose"), ref rGpose)) { rules.RestoreOnGpose = rGpose; changed = true; }

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var rPortrait = rules.RestoreOnPortrait;
                if (ImGui.Checkbox(Loc.T("auto.restore_portrait"), ref rPortrait)) { rules.RestoreOnPortrait = rPortrait; changed = true; }
                ImGui.TableNextColumn();

                ImGui.EndTable();
            }
        }

        if (changed)
            this.coordinator.SetAutomationSettings(rules, "settings");

        // Card 5: 100% localized GameFpsAdvisor + Eco FPS limiter
        this.DrawFpsAdvisorCard();
    }

    private static bool DrawTriggerRow(
        string checkboxLabel,
        ref bool enabled,
        string unitHint,
        string inputId,
        ref int value,
        int min,
        int max)
    {
        var changed = false;
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (ImGui.Checkbox($"##Chk_{inputId}", ref enabled))
            changed = true;
        ImGui.SameLine(0f, WimhWidgets.Px(6f));
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(checkboxLabel);

        ImGui.TableNextColumn();
        var unitText = Loc.T("common.seconds_unit");
        var unitW = ImGui.CalcTextSize(unitText).X;
        var inputW = WimhWidgets.Px(92f);
        var availRight = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), availRight - inputW - WimhWidgets.Px(5f) - unitW));
        ImGui.SetNextItemWidth(inputW);
        if (ImGui.InputInt(inputId, ref value))
        {
            value = Math.Clamp(value, min, max);
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(unitHint);

        ImGui.SameLine(0f, WimhWidgets.Px(5f));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(WimhTheme.ActiveTextMuted, unitText);
        return changed;
    }

    private void DrawLiveContextChips()
    {
        var ctx = this.contextCollector.LastSnapshot;
        var chips = new (string Label, Vector4 Color)[]
        {
            (DiagnosticPresentation.ContextChipLabel(!ctx.IsWindowActive ? "bg" : "active"), !ctx.IsWindowActive ? WimhTheme.Warning : WimhTheme.ActiveTextMuted),
        };

        var extra = new System.Collections.Generic.List<(string Label, Vector4 Color)>(10);
        extra.AddRange(chips);
        if (ctx.IsWindowMinimized) extra.Add((DiagnosticPresentation.ContextChipLabel("minimized"), WimhTheme.Warning));
        if (ctx.IsAfk) extra.Add((DiagnosticPresentation.ContextChipLabel("afk"), WimhTheme.Warning));
        if (ctx.IsIdle) extra.Add((DiagnosticPresentation.ContextChipLabel("idle", (int)ctx.IdleSeconds), WimhTheme.Warning));
        if (ctx.IsCrafting) extra.Add((DiagnosticPresentation.ContextChipLabel("crafting"), WimhTheme.Info));
        if (ctx.IsInCombat) extra.Add((DiagnosticPresentation.ContextChipLabel("combat"), WimhTheme.Danger));
        if (ctx.IsInDuty) extra.Add((DiagnosticPresentation.ContextChipLabel("duty"), WimhTheme.Info));
        if (ctx.IsInCutscene) extra.Add((DiagnosticPresentation.ContextChipLabel("cutscene"), WimhTheme.Info));
        if (ctx.IsInGpose) extra.Add((DiagnosticPresentation.ContextChipLabel("gpose"), WimhTheme.Info));
        if (ctx.IsInPortrait) extra.Add((DiagnosticPresentation.ContextChipLabel("portrait"), WimhTheme.Info));
        if (ctx.IsBetweenAreas) extra.Add((DiagnosticPresentation.ContextChipLabel("loading"), WimhTheme.Warning));

        var maxLineX = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        for (var i = 0; i < extra.Count; i++)
        {
            var (label, color) = extra[i];
            if (i > 0)
            {
                var nextW = ImGui.CalcTextSize(label).X + WimhWidgets.Px(18f);
                var lastEnd = ImGui.GetItemRectMax().X;
                if (lastEnd + WimhWidgets.Px(6f) + nextW < maxLineX)
                    ImGui.SameLine(0f, WimhWidgets.Px(6f));
            }

            WimhWidgets.PillBadge(label, color);
        }
    }

    private void DrawFpsAdvisorCard()
    {
        this.cachedFpsAdvice ??= this.readFpsAdvice();
        var advice = this.cachedFpsAdvice.Value;

        using (WimhTheme.Card("auto_fps_advisor", 14f))
        {
            WimhWidgets.DrawIcon(FontAwesomeIcon.TachometerAlt, WimhTheme.AccentHover);
            ImGui.SameLine(0f, WimhWidgets.Px(7f));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("auto.fps_advisor_title"));
            ImGui.SameLine();

            var refreshLabel = Loc.T("common.refresh");
            var refreshW = MathF.Max(WimhWidgets.Px(64f), ImGui.CalcTextSize(refreshLabel).X + WimhWidgets.Px(14f));
            var targetX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - refreshW;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (WimhWidgets.SecondaryButton(refreshLabel, new Vector2(refreshW, 0f)))
            {
                this.cachedFpsAdvice = this.readFpsAdvice();
                advice = this.cachedFpsAdvice.Value;
            }

            var color = advice.Severity switch
            {
                GameFpsAdviceSeverity.Good => WimhTheme.Success,
                GameFpsAdviceSeverity.Hint => WimhTheme.Warning,
                _ => WimhTheme.Info,
            };
            WimhWidgets.DrawWrapped(color, DiagnosticPresentation.FormatFpsAdviceSummary(in advice));
            foreach (var rec in DiagnosticPresentation.FormatFpsAdviceRecommendations(in advice))
                ImGui.BulletText(rec);

            WimhTheme.SubtleDivider();
            var ecoFps = this.configuration.EcoFpsLimitEnabled;
            if (ImGui.Checkbox(Loc.T("auto.eco_fps_enable"), ref ecoFps))
            {
                this.configuration.EcoFpsLimitEnabled = ecoFps;
                this.configuration.Save();
                this.logBuffer.Push($"Eco FPS limiter {(ecoFps ? "enabled" : "disabled")}.");
            }

            ImGui.SetNextItemWidth(WimhWidgets.Px(180f));
            var fps = EcoFpsLimiterPolicy.ClampTargetFps(this.configuration.EcoFpsLimit);
            if (ImGui.SliderInt(Loc.T("auto.eco_fps_target"), ref fps, EcoFpsLimiterPolicy.MinTargetFps, EcoFpsLimiterPolicy.MaxTargetFps))
            {
                this.configuration.EcoFpsLimit = fps;
                this.configuration.Save();
            }

            WimhWidgets.DrawHelp(Loc.T("auto.eco_fps_help"));
        }
    }

    private void DrawShortcutsTab()
    {
        using (WimhTheme.Card("shortcuts_main", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.Keyboard, Loc.T("shortcuts.card_title"));
            if (ImGui.BeginTable("WimhShortcutsTable", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn(Loc.T("shortcuts.col_action"), ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn(Loc.T("shortcuts.col_binding"), ImGuiTableColumnFlags.WidthStretch, 1.15f);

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
                WimhTheme.SubtleDivider();
                foreach (var conflict in conflicts)
                {
                    WimhWidgets.DrawWrapped(
                        WimhTheme.Warning,
                        Loc.Tf(
                            "shortcuts.conflict_warning",
                            HotkeyController.Label(conflict.First),
                            HotkeyController.Label(conflict.Second),
                            this.hotkeys.Describe(conflict.First)));
                }
            }

            WimhTheme.SubtleDivider();
            WimhWidgets.DrawHelp(UiText.RestoreAllHelp);
            WimhWidgets.DrawHelp(UiText.HotkeyHelp);
        }
    }

    private void DrawRecoveryTab()
    {
        using (WimhTheme.Card("recovery_bar_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.ShieldAlt, Loc.T("recovery.card_bar"));
            var showRecoveryBar = this.configuration.ShowRecoveryBar;
            if (ImGui.Checkbox(Loc.T("recovery.show_bar"), ref showRecoveryBar))
            {
                this.configuration.ShowRecoveryBar = showRecoveryBar;
                this.configuration.Save();
                this.logBuffer.Push($"Recovery bar {(showRecoveryBar ? "enabled" : "disabled")}");
            }

            var cornerLabels = RecoveryBarLayout.GetLocalizedCornerLabels();
            ImGui.SetNextItemWidth(WimhWidgets.Px(190f));
            var cornerIndex = (int)RecoveryBarLayout.Normalize(this.configuration.RecoveryBarCorner);
            if (ImGui.Combo(Loc.T("recovery.corner"), ref cornerIndex, cornerLabels, cornerLabels.Length))
            {
                this.configuration.RecoveryBarCorner = RecoveryBarLayout.Normalize((RecoveryBarCorner)cornerIndex);
                this.configuration.Save();
                this.logBuffer.Push($"Recovery bar corner set to {RecoveryBarLayout.Label(this.configuration.RecoveryBarCorner)}");
            }

            WimhWidgets.DrawHelp(UiText.RecoveryBarHelp);
        }

        using (WimhTheme.Card("recovery_safety_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.ExclamationTriangle, Loc.T("recovery.card_safety"));
            var confirm = this.configuration.ConfirmGame2DOff;
            if (ImGui.Checkbox(Loc.T("recovery.confirm_2d"), ref confirm))
            {
                this.configuration.ConfirmGame2DOff = confirm;
                this.configuration.Save();
            }

            if (this.configuration.HasConfirmedGame2DOffOnce)
            {
                ImGui.SameLine();
                if (WimhWidgets.SecondaryButton(Loc.T("recovery.ask_again")))
                {
                    this.configuration.HasConfirmedGame2DOffOnce = false;
                    this.configuration.Save();
                }
            }

            WimhWidgets.DrawHelp(Loc.T("recovery.forced_note"));

            WimhTheme.SubtleDivider();

            var blackoutStandby = this.configuration.ShowBlackoutStandby;
            if (ImGui.Checkbox(Loc.T("recovery.standby_overlay"), ref blackoutStandby))
            {
                this.configuration.ShowBlackoutStandby = blackoutStandby;
                this.configuration.Save();
                this.logBuffer.Push($"Blackout standby screen {(blackoutStandby ? "enabled" : "disabled")}.");
            }
            WimhWidgets.DrawHelp(Loc.T("recovery.standby_help"));
        }
    }

    private void DrawViewTab()
    {
        using (WimhTheme.Card("view_theme_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.Palette, Loc.T("view.card_theme"));

            var customDark = this.configuration.UseCustomDarkTheme;
            if (ImGui.Checkbox(Loc.T("view.custom_dark_theme"), ref customDark))
            {
                this.configuration.UseCustomDarkTheme = customDark;
                this.configuration.Save();
                WimhTheme.InvalidateCardHeights();
                this.logBuffer.Push($"Custom dark theme {(customDark ? "enabled" : "disabled")}.");
            }
            WimhWidgets.DrawHelp(Loc.T("view.custom_dark_theme_help"));

            WimhTheme.SubtleDivider();

            string[] dtrLabels =
            [
                Loc.T("view.dtr_hidden"),
                Loc.T("view.dtr_compact"),
                Loc.T("view.dtr_vram_only"),
                Loc.T("view.dtr_status_only"),
                Loc.T("view.dtr_detailed"),
            ];

            ImGui.SetNextItemWidth(WimhWidgets.Px(280f));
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
        }

        using (WimhTheme.Card("view_optional_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.TachometerAlt, Loc.T("view.future_header"));

            var autoTrim = this.configuration.AutoTrimOnMinimize;
            if (ImGui.Checkbox(Loc.T("view.auto_trim"), ref autoTrim))
            {
                this.configuration.AutoTrimOnMinimize = autoTrim;
                this.configuration.Save();
                this.logBuffer.Push($"Auto DXGI Trim on minimize {(autoTrim ? "enabled" : "disabled")}.");
            }
            WimhWidgets.DrawHelp(Loc.T("view.auto_trim_help"));

            WimhTheme.SubtleDivider();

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

        using (WimhTheme.Card("diag_hooks_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.Stethoscope, Loc.T("diag.card_hooks"));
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

            var leases = this.coordinator.ExternalLeases.ActiveOwners(now);
            if (leases.Length > 0)
            {
                WimhTheme.SubtleDivider();
                ImGui.TextUnformatted(Loc.T("diag.active_leases"));
                foreach (var (owner, expiresUtc) in leases)
                    ImGui.BulletText($"{owner} until {expiresUtc.ToLocalTime():HH:mm:ss}");
            }
        }

        using (WimhTheme.Card("diag_resources_card", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.TachometerAlt, Loc.T("diag.card_resources"));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, $"{snap.PrimaryText}   ·   {snap.SecondaryText}");
            ImGui.TextColored(WimhTheme.ActiveTextMuted, $"GPU: {snap.GpuStatus} ({snap.GpuEngineInstanceCount} engines) | DXGI: {snap.VramStatus}");
            WimhWidgets.DrawHelp(UiText.BudgetHelp);

            if (WimhWidgets.SecondaryButton(Loc.T("diag.manual_trim")))
            {
                this.telemetry.RequestTrim(out var message);
                this.logBuffer.Push(message);
            }
            ImGui.SameLine();
            WimhWidgets.DrawHelp(UiText.TrimHelp);

            WimhTheme.SubtleDivider();
            this.DrawMeasureEffectSection();
        }
    }

    private void DrawMeasureEffectSection()
    {
        ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("diag.measure_title"));
        WimhWidgets.DrawHelp(Loc.T("diag.measure_help"));

        var isRunning = this.effectMeasurer.IsRunning;
        if (!isRunning)
        {
            if (WimhWidgets.PrimaryButton(Loc.T("diag.measure_start")))
                this.startEffectMeasurement();
        }
        else
        {
            var tick = this.getLastEffectTick();
            var progress = tick is { } t ? (float)Math.Clamp(t.Progress, 0.0, 1.0) : 0f;
            var status = tick is { } t2 ? DiagnosticPresentation.FormatMeasurePhase(in t2) : Loc.T("measure.phase_ready");
            ImGui.TextColored(WimhTheme.Info, status);
            WimhWidgets.ThinProgressBar(progress, 6f, WimhTheme.Info);
            WimhWidgets.VerticalSpace(2f);
            if (WimhWidgets.SecondaryButton(Loc.T("common.cancel")))
                this.cancelEffectMeasurement();
        }

        if (this.effectMeasurer.LastResult is { } result)
        {
            WimhWidgets.VerticalSpace(4f);
            if (!string.IsNullOrWhiteSpace(result.AbortReason))
            {
                WimhWidgets.DrawWrapped(WimhTheme.Warning, DiagnosticPresentation.LocalizeAbortReason(result.AbortReason));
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
                ImGui.TextColored(WimhTheme.ActiveTextMuted, Loc.Tf("diag.measure_samples", result.OnSamples, result.OffSamples));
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
        ImGui.TextColored(savedEnabled ? WimhTheme.Success : WimhTheme.ActiveTextFaint, DiagnosticPresentation.OnOff(savedEnabled));

        ImGui.TableNextColumn();
        WimhWidgets.PillBadge(
            DiagnosticPresentation.OnOff(area.Enabled),
            area.Enabled ? WimhTheme.Success : WimhTheme.Warning);

        ImGui.TableNextColumn();
        ImGui.TextColored(WimhWidgets.PolicySourceColor(area.Source), DiagnosticPresentation.SourceTag(area));

        ImGui.TableNextColumn();
        var hookColor = DiagnosticPresentation.HasCurrentFailure(hook)
            ? WimhTheme.Danger
            : hook.CallCount == 0
                ? WimhTheme.Info
                : WimhTheme.Success;
        WimhWidgets.PillBadge(DiagnosticPresentation.StageBadge(hook), hookColor);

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
            current ? WimhTheme.Danger : WimhTheme.ActiveTextFaint,
            $"{area} - {label}: {diagnostics.LastErrorCode}; " +
            $"{diagnostics.LastErrorUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({DiagnosticPresentation.Age(diagnostics.LastErrorUtc, now)}). " +
            (diagnostics.LastErrorMessage ?? "No error details recorded."));
    }

    private void DrawPolicyTraceTab()
    {
        using (WimhTheme.Card("diag_trace_header", 12f))
        {
            if (WimhWidgets.SecondaryButton(Loc.T("diag.clear_trace")))
            {
                this.coordinator.Trace.Clear();
                this.cachedTrace = null;
                this.cachedTraceVersion = -1;
            }

            var count = this.RefreshTrace().Length;
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(WimhTheme.ActiveTextMuted, Loc.Tf("diag.trace_count", count, PolicyTraceBuffer.DefaultCapacity));
        }

        var entries = this.RefreshTrace();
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
                ImGui.TextColored(entry.Enabled ? WimhTheme.Success : WimhTheme.Warning, DiagnosticPresentation.OnOff(entry.Enabled));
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
        PluginLogSnapshot snapshot;
        string[] filtered;

        using (WimhTheme.Card("diag_log_controls", 12f))
        {
            var categoryLabels = DiagnosticPresentation.GetActivityCategoryLabels();
            for (var i = 0; i < categoryLabels.Length; i++)
            {
                if (i > 0)
                    ImGui.SameLine(0f, WimhWidgets.Px(5f));
                var cat = (ActivityLogCategory)i;
                if (WimhWidgets.FilterChip(categoryLabels[i], this.logCategory == cat))
                    this.logCategory = cat;
            }

            WimhWidgets.VerticalSpace(2f);
            ImGui.Checkbox(Loc.Tf("diag.log_all", PluginLogBuffer.Capacity.ToString("N0")), ref this.showAllActivity);
            ImGui.SameLine();
            if (ImGui.Checkbox(Loc.T("diag.log_autoscroll"), ref this.autoScrollActivity) && this.autoScrollActivity)
                this.scrollActivityToBottom = true;

            snapshot = this.RefreshActivity();
            filtered = this.logCategory == ActivityLogCategory.All
                ? snapshot.Lines
                : snapshot.Lines.Where(line => DiagnosticPresentation.MatchesLogCategory(line, this.logCategory)).ToArray();

            ImGui.SameLine();
            if (WimhWidgets.SecondaryButton(Loc.T("common.copy")))
            {
                ImGui.SetClipboardText(string.Join(Environment.NewLine, filtered));
                this.logCopiedAtUtc = DateTime.UtcNow;
            }

            ImGui.SameLine();
            if (WimhWidgets.SecondaryButton(Loc.T("common.clear")))
            {
                this.logBuffer.Clear();
                snapshot = this.RefreshActivity();
                filtered = [];
            }

            if (this.logCopiedAtUtc is { } copiedAt && DateTime.UtcNow - copiedAt < CopyFeedbackDuration)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(WimhTheme.Success, Loc.T("common.copied"));
            }

            ImGui.TextColored(
                WimhTheme.ActiveTextMuted,
                Loc.Tf("diag.log_count", filtered.Length.ToString("N0"), snapshot.TotalCount.ToString("N0")));
        }

        if (ImGui.BeginChild("WimhActivityLines", new Vector2(0f, -1f), true))
        {
            if (filtered.Length == 0)
                WimhWidgets.DrawHelp(Loc.T("diag.log_empty"));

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

        using (WimhTheme.Card("diag_dev_runtime", 14f))
        {
            WimhTheme.CardHeader(FontAwesomeIcon.Wrench, Loc.T("mgmt.tab_developer"));
            ImGui.TextUnformatted($"SavedAppliedThisLogin: {this.coordinator.SavedAppliedThisLogin}");
            ImGui.TextUnformatted($"ManualOverride: TempRestored={manual.IsTemporarilyRestored}, ExpiresUtc={manual.RestoreExpiresUtc?.ToString("O") ?? "none"}, G2D={manual.Game2DUiOverride}, WS={manual.WorldSpaceUiOverride}, W3D={manual.World3DOverride}");
            ImGui.TextWrapped($"Context: LoggedIn={ctx.IsLoggedIn}, Active={ctx.IsWindowActive}, Minimized={ctx.IsWindowMinimized}, AFK={ctx.IsAfk}, Idle={ctx.IsIdle} ({ctx.IdleSeconds:0}s), Crafting={ctx.IsCrafting}, Combat={ctx.IsInCombat}, Duty={ctx.IsInDuty}, Cutscene={ctx.IsInCutscene}, GPose={ctx.IsInGpose}, Portrait={ctx.IsInPortrait}, BetweenAreas={ctx.IsBetweenAreas}, Battery={ctx.IsOnBattery}, DutyPopUtc={ctx.DutyPopUtc?.ToString("O") ?? "none"}, ExternalLease={ctx.HasExternalRestoreLease}");
        }

        using (WimhTheme.Card("diag_dev_hooks", 14f))
        {
            DrawDeveloperHook("Game 2D UI", game2D);
            WimhTheme.SubtleDivider();
            DrawDeveloperHook("World-space UI", worldSpace);
            WimhTheme.SubtleDivider();
            DrawDeveloperHook("3D world", world3D);
        }
    }

    private static void DrawDeveloperHook(string area, HookDiagnosticsSnapshot diagnostics)
    {
        ImGui.TextColored(WimhTheme.ActiveTextStrong, area);
        ImGui.TextWrapped(
            $"InstallState: {diagnostics.Status.InstallState}; PolicyState: {diagnostics.Status.PolicyState}; " +
            $"DiagnosticCode: {diagnostics.Status.DiagnosticCode}");
        ImGui.TextWrapped($"Last address resolution attempt: {diagnostics.ResolverDiagnostics}");
        ImGui.TextWrapped($"Last suppression UTC: {diagnostics.LastSuppressionUtc?.ToString("O") ?? "never"}");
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
