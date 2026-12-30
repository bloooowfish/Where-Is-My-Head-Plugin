using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;

namespace WhereIsMyHead.Ui;

internal sealed class MainWindow : Window
{
    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly HotkeyController hotkeys;
    private readonly GpuTelemetryService telemetry;
    private readonly TelemetryCoordinator telemetryCoordinator;
    private readonly PluginLogBuffer logBuffer;
    private readonly Action<SettingsTab> openSettings;
    private readonly Action<DiagnosticsTab> openDiagnostics;
    private readonly Action<Action> applyGame2DOffWithConfirm;

    private DateTime? warmupStartedUtc;

    public MainWindow(
        Configuration configuration,
        RenderHookController renderHooks,
        RenderPolicyCoordinator coordinator,
        HotkeyController hotkeys,
        GpuTelemetryService telemetry,
        TelemetryCoordinator telemetryCoordinator,
        PluginLogBuffer logBuffer,
        Action<SettingsTab> openSettings,
        Action<DiagnosticsTab> openDiagnostics,
        Action<Action> applyGame2DOffWithConfirm)
        : base(UiText.WindowTitle)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.coordinator = coordinator;
        this.hotkeys = hotkeys;
        this.telemetry = telemetry;
        this.telemetryCoordinator = telemetryCoordinator;
        this.logBuffer = logBuffer;
        this.openSettings = openSettings;
        this.openDiagnostics = openDiagnostics;
        this.applyGame2DOffWithConfirm = applyGame2DOffWithConfirm;

        this.AllowBackgroundBlur = false;
        this.AllowClickthrough = false;
        this.Size = new Vector2(375f, 450f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340f, 260f),
            MaximumSize = new Vector2(580f, 820f),
        };

        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            ShowTooltip = () => ImGui.SetTooltip(Loc.T("main.tooltip_settings")),
            Click = _ => this.openSettings(SettingsTab.General),
        });
        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Stethoscope,
            ShowTooltip = () => ImGui.SetTooltip(Loc.T("main.tooltip_diagnostics")),
            Click = _ => this.openDiagnostics(DiagnosticsTab.Hooks),
        });
    }

    public void Open() => this.IsOpen = true;

    public new void Toggle() => this.IsOpen = !this.IsOpen;

    public override bool DrawConditions() =>
        !RecoveryVisibilityPolicy.ShouldHideNormalWindows(
            PluginServices.GameGui.GameUiHidden,
            IsCutsceneActive());

    public override void Draw()
    {
        var now = DateTime.UtcNow;
        var decision = this.coordinator.CurrentDecision;
        var saved = this.coordinator.SavedPolicy;
        var effective = decision.EffectivePolicy;
        var world3D = this.renderHooks.World3D.Diagnostics;
        var game2D = this.renderHooks.Game2DUi.Diagnostics;
        var worldSpace = this.renderHooks.WorldSpaceUi.Diagnostics;

        this.DrawStatusHeader(decision, now);
        this.DrawWarmupBarIfNeeded(decision, world3D, now);
        this.DrawAttentionBannerIfNeeded(game2D, worldSpace, world3D);

        if (!this.configuration.OnboardingCompleted)
            this.DrawOnboardingCard();

        if (!this.coordinator.SavedAppliedThisLogin && saved != effective)
            this.DrawSavedNotAppliedBanner();

        WimhWidgets.VerticalSpace(4f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        this.DrawPresetBar(saved, effective);

        WimhWidgets.VerticalSpace(4f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        this.DrawRenderLayers(decision);
        this.DrawHotkeyConflict();
        this.DrawGame2DUiNotice(decision);

        WimhWidgets.VerticalSpace(4f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        this.DrawAutomationRow();

        WimhWidgets.VerticalSpace(4f);
        ImGui.Separator();
        WimhWidgets.VerticalSpace(4f);

        this.DrawTelemetryStrip();

        WimhWidgets.VerticalSpace(6f);
        this.DrawActionBar(decision);
    }

    internal static bool IsCutsceneActive() =>
        PluginServices.Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
        PluginServices.Condition[ConditionFlag.WatchingCutscene78];

    private void DrawStatusHeader(PolicyDecision decision, DateTime now)
    {
        var statusLabel = DiagnosticPresentation.OverallStatusLabel(decision.Status);
        var statusColor = WimhWidgets.OverallStatusColor(decision.Status);

        WimhWidgets.StatusBadge(statusLabel, statusColor);
        ImGui.SameLine();

        var suffix = string.Empty;
        if (decision.Status == OverallStatus.Saving && this.coordinator.SavingStartedUtc is { } started)
        {
            suffix = $" · {DiagnosticPresentation.FormatDuration(now - started)}";
        }
        else
        {
            var manual = this.coordinator.GetManualOverrideSnapshot();
            if (manual.IsTemporarilyRestored &&
                manual.RestoreExpiresUtc is { } expires &&
                expires > now)
                suffix = $" · {Loc.Tf("status.left_suffix", DiagnosticPresentation.FormatDuration(expires - now))}";
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{decision.Summary}{suffix}");
    }

    private void DrawWarmupBarIfNeeded(PolicyDecision decision, HookDiagnosticsSnapshot world3D, DateTime now)
    {
        var observing = world3D.Status.InstallState == InstallState.Resolved && world3D.ObservationTarget > 0;
        var waitingForFirstCall = decision.Status == OverallStatus.Starting && world3D.CallCount == 0;
        if (!observing && !waitingForFirstCall)
        {
            this.warmupStartedUtc = null;
            return;
        }

        if (world3D.CallCount == 0)
            this.warmupStartedUtc ??= now;
        else
            this.warmupStartedUtc = null;

        WimhWidgets.VerticalSpace(3f);
        var stalled = this.warmupStartedUtc is { } start &&
                      DiagnosticPresentation.IsWarmupStalled(world3D, now - start);

        if (stalled)
        {
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, ImGuiColors.WarningForeground);
            ImGui.ProgressBar(0f, new Vector2(-1f, WimhWidgets.Px(16f)), Loc.T("main.warmup_waiting"));
            ImGui.PopStyleColor();
        }
        else
        {
            var target = Math.Max(1u, world3D.ObservationTarget == 0 ? 120u : world3D.ObservationTarget);
            var count = Math.Min(world3D.ObservationCount, target);
            var fraction = count / (float)target;
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, ImGuiColors.InfoForeground);
            ImGui.ProgressBar(fraction, new Vector2(-1f, WimhWidgets.Px(16f)), Loc.Tf("main.warmup_progress", count, target));
            ImGui.PopStyleColor();
        }
    }

    private void DrawAttentionBannerIfNeeded(
        HookDiagnosticsSnapshot game2D,
        HookDiagnosticsSnapshot worldSpace,
        HookDiagnosticsSnapshot world3D)
    {
        var anyFailure =
            DiagnosticPresentation.HasCurrentFailure(game2D) ||
            DiagnosticPresentation.HasCurrentFailure(worldSpace) ||
            DiagnosticPresentation.HasCurrentFailure(world3D);
        if (!anyFailure)
            return;

        WimhWidgets.VerticalSpace(3f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.32f, 0.12f, 0.12f, 0.65f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, WimhWidgets.Px(4f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(8f, 6f));
        if (ImGui.BeginChild("WimhAttentionBanner", new Vector2(-1f, WimhWidgets.Px(44f)), true, ImGuiWindowFlags.NoScrollbar))
        {
            WimhWidgets.DrawIcon(FontAwesomeIcon.ExclamationTriangle, ImGuiColors.ErrorForeground);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.T("main.hook_issue"));
            ImGui.SameLine();
            var diagLabel = Loc.T("common.diagnostics");
            var diagWidth = Math.Max(WimhWidgets.Px(74f), ImGui.CalcTextSize(diagLabel).X + WimhWidgets.Px(14f));
            var targetX = ImGui.GetWindowContentRegionMax().X - diagWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton(diagLabel))
                this.openDiagnostics(DiagnosticsTab.Hooks);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void DrawOnboardingCard()
    {
        var body = UiText.OnboardingBody;
        var pad = WimhWidgets.Px(10f, 8f);
        var wrapWidth = Math.Max(WimhWidgets.Px(120f), ImGui.GetContentRegionAvail().X - pad.X * 2f);
        var bodyHeight = ImGui.CalcTextSize(body, false, wrapWidth).Y;
        var lineHeight = ImGui.GetTextLineHeight();
        var frameHeight = ImGui.GetFrameHeight();
        var cardHeight = pad.Y * 2f + lineHeight + bodyHeight + frameHeight * 2f + WimhWidgets.Px(18f);

        WimhWidgets.VerticalSpace(4f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.14f, 0.22f, 0.34f, 0.65f));
        ImGui.PushStyleColor(ImGuiCol.Border, ImGuiColors.InfoForeground);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, WimhWidgets.Px(5f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, WimhWidgets.Px(1f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, pad);

        if (ImGui.BeginChild("WimhOnboardingCard", new Vector2(-1f, cardHeight), true, ImGuiWindowFlags.NoScrollbar))
        {
            ImGui.TextColored(ImGuiColors.InfoForeground, Loc.T("main.onboarding_title"));
            ImGui.TextWrapped(body);
            WimhWidgets.VerticalSpace(3f);

            if (ImGui.SmallButton(Loc.T("main.onboarding_auto_3d")))
            {
                this.configuration.Automation ??= new AutomationSettings();
                this.configuration.Automation.SuppressWorldSpaceUi = false;
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(true, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: Auto-save 3D only.");
            }

            ImGui.SameLine();
            if (ImGui.SmallButton(Loc.T("main.onboarding_stay_manual")))
            {
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(false, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: stay manual.");
            }

            WimhWidgets.VerticalSpace(2f);
            if (ImGui.SmallButton(Loc.T("main.onboarding_configure")))
            {
                this.configuration.OnboardingCompleted = true;
                this.configuration.Save();
                this.openSettings(SettingsTab.Automation);
                this.logBuffer.Push("[Policy] Onboarding completed: opened automation settings.");
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(2);
    }

    private void DrawSavedNotAppliedBanner()
    {
        WimhWidgets.VerticalSpace(3f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.28f, 0.23f, 0.10f, 0.65f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, WimhWidgets.Px(4f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(8f, 6f));
        if (ImGui.BeginChild("WimhSavedBanner", new Vector2(-1f, WimhWidgets.Px(42f)), true, ImGuiWindowFlags.NoScrollbar))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ImGuiColors.WarningForeground, Loc.T("main.saved_not_applied"));
            ImGui.SameLine();
            var applyLabel = Loc.T("common.apply_saved");
            var applyWidth = Math.Max(WimhWidgets.Px(80f), ImGui.CalcTextSize(applyLabel).X + WimhWidgets.Px(14f));
            var targetX = ImGui.GetWindowContentRegionMax().X - applyWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton(applyLabel))
                this.coordinator.ApplySaved("window");
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void DrawPresetBar(RenderPolicy saved, RenderPolicy effective)
    {
        var currentPreset = effective.MatchPreset();
        var avail = ImGui.GetContentRegionAvail().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var showSave = effective != saved;
        var buttonWidth = Math.Max(WimhWidgets.Px(54f), (avail - spacing * 3f) / 4f);

        if (WimhWidgets.PresetButton(Loc.T("preset.full"), currentPreset == RenderPreset.Full, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.Full, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton(Loc.T("preset.eco3d"), currentPreset == RenderPreset.Eco3D, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.Eco3D, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton(Loc.T("preset.uionly"), currentPreset == RenderPreset.UiOnly, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.UiOnly, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton(Loc.T("preset.blackout"), currentPreset == RenderPreset.Blackout, buttonWidth))
        {
            if (effective.Game2DUiEnabled)
                this.applyGame2DOffWithConfirm(() => this.coordinator.SetPreset(RenderPreset.Blackout, "preset bar"));
            else
                this.coordinator.SetPreset(RenderPreset.Blackout, "preset bar");
        }

        if (showSave)
        {
            WimhWidgets.VerticalSpace(2f);
            ImGui.TextColored(ImGuiColors.WarningForeground, Loc.T("preset.differs_saved"));
            ImGui.SameLine();
            var saveLabel = Loc.T("common.save_default");
            var saveWidth = Math.Max(WimhWidgets.Px(90f), ImGui.CalcTextSize(saveLabel).X + WimhWidgets.Px(16f));
            var targetX = ImGui.GetWindowContentRegionMax().X - saveWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton(saveLabel))
                this.coordinator.SaveCurrentAsDefault("preset bar");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("preset.save_tooltip"));
        }
    }

    private void DrawRenderLayers(PolicyDecision decision)
    {
        this.DrawLayerRow(decision.World3D);
        WimhWidgets.VerticalSpace(2f);
        this.DrawLayerRow(decision.WorldSpaceUi);
        WimhWidgets.VerticalSpace(2f);
        this.DrawLayerRow(decision.Game2DUi);
    }

    private void DrawLayerRow(AreaDecision area)
    {
        var label = DiagnosticPresentation.AreaLabel(area.Area);
        var next = WimhWidgets.ToggleSwitch($"##LayerSwitch_{area.Area}", area.Enabled, out var clicked);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);

        var tag = DiagnosticPresentation.SourceTag(area);
        ImGui.SameLine();
        var tagSize = ImGui.CalcTextSize(tag).X + WimhWidgets.Px(14f);
        var targetX = ImGui.GetWindowContentRegionMax().X - tagSize;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(targetX);
        WimhWidgets.StatusBadge(tag, WimhWidgets.PolicySourceColor(area.Source));

        if (!clicked)
            return;

        if (area.Area == RenderArea.Game2DUi && !next)
            this.applyGame2DOffWithConfirm(() => this.coordinator.SetManualArea(RenderArea.Game2DUi, false, "window"));
        else
            this.coordinator.SetManualArea(area.Area, next, "window");
    }

    private void DrawHotkeyConflict()
    {
        if (this.hotkeys.GetConflicts().Count > 0)
            WimhWidgets.DrawWrapped(ImGuiColors.WarningForeground, Loc.T("main.hotkey_conflict_short"));
    }

    private void DrawGame2DUiNotice(PolicyDecision decision)
    {
        if (decision.Game2DUi.Enabled)
            return;

        var restore = this.hotkeys.Get(HotkeyAction.RestoreAll);
        var restoreText = restore.IsSet ? this.hotkeys.Describe(HotkeyAction.RestoreAll) : null;
        WimhWidgets.VerticalSpace(2f);
        WimhWidgets.DrawWrapped(
            ImGuiColors.DalamudOrange,
            RecoveryBarLayout.BuildGame2DUiNotice(
                this.configuration.ShowRecoveryBar,
                this.configuration.RecoveryBarCorner,
                restoreText));
    }

    private void DrawAutomationRow()
    {
        var enabled = this.configuration.Automation?.Enabled ?? false;
        var next = WimhWidgets.ToggleSwitch("##AutoSaveMasterSwitch", enabled, out var clicked);
        if (clicked)
            this.coordinator.SetAutomationEnabled(next, "window");

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Loc.T("main.auto_saving"));

        ImGui.SameLine();
        var configureWidth = WimhWidgets.Px(26f);
        var targetX = ImGui.GetWindowContentRegionMax().X - configureWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(targetX);
        if (WimhWidgets.IconButton("OpenAutomationTab", FontAwesomeIcon.SlidersH, Loc.T("main.auto_configure_tooltip"), new Vector2(configureWidth, 0f)))
            this.openSettings(SettingsTab.Automation);

        ImGui.TextColored(ImGuiColors.DalamudGrey, this.coordinator.GetAutomationStatusLine());
    }

    private void DrawTelemetryStrip()
    {
        var snap = this.telemetryCoordinator.Snapshot;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(snap.PrimaryText);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(snap.GpuAvailable
                ? Loc.Tf("main.gpu_tooltip_detail", $"{snap.GpuStatus} ({snap.GpuEngineInstanceCount})")
                : $"{Loc.T("main.gpu_tooltip")} ({snap.GpuStatus})");
        }

        ImGui.SameLine();
        var trimLabel = Loc.T("common.trim");
        var trimWidth = Math.Max(WimhWidgets.Px(50f), ImGui.CalcTextSize(trimLabel).X + WimhWidgets.Px(14f));
        var targetX = ImGui.GetWindowContentRegionMax().X - trimWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(targetX);
        if (ImGui.SmallButton(trimLabel))
        {
            this.telemetry.RequestTrim(out var message);
            this.logBuffer.Push(message);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("main.trim_tooltip"));

        ImGui.TextColored(ImGuiColors.DalamudGrey2, snap.SecondaryText);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(snap.VramAvailable
                ? UiText.BudgetHelp
                : Loc.Tf("main.vram_tooltip_unavail", snap.VramStatus));
        }

        var hasSystemPower = !string.IsNullOrEmpty(snap.SystemPowerText);
        var hasBoardPower = !string.IsNullOrEmpty(snap.GpuBoardPowerText);
        if (hasSystemPower || hasBoardPower)
        {
            if (hasSystemPower)
            {
                ImGui.TextColored(ImGuiColors.DalamudGrey2, snap.SystemPowerText!);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Loc.T("main.power_system_tooltip"));
            }

            if (hasBoardPower)
            {
                if (hasSystemPower)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(ImGuiColors.DalamudGrey, "·");
                    ImGui.SameLine();
                }

                ImGui.TextColored(ImGuiColors.DalamudGrey2, snap.GpuBoardPowerText!);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Loc.T("main.power_nvml_tooltip"));
            }
        }
    }

    private void DrawActionBar(PolicyDecision decision)
    {
        var manual = this.coordinator.GetManualOverrideSnapshot();
        var isPaused = manual.IsTemporarilyRestored || manual.HasAnyOverride;
        var avail = ImGui.GetContentRegionAvail().X;
        var pauseLabel = $"{Loc.T("common.pause_menu")} ▾";
        var pauseWidth = Math.Max(WimhWidgets.Px(88f), ImGui.CalcTextSize(pauseLabel).X + WimhWidgets.Px(18f));
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var primaryWidth = Math.Max(WimhWidgets.Px(120f), avail - pauseWidth - spacing);

        if (decision.IsAnySuppressed || !isPaused)
        {
            if (ImGui.Button(Loc.T("common.restore_all"), new Vector2(primaryWidth, WimhWidgets.Px(28f))))
                this.coordinator.RestoreAllTemporary(source: "window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.restore_tooltip"));
        }
        else
        {
            if (ImGui.Button(Loc.T("common.resume_saving"), new Vector2(primaryWidth, WimhWidgets.Px(28f))))
                this.coordinator.ResumeSaving("window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.resume_tooltip"));
        }

        ImGui.SameLine();
        if (ImGui.Button(pauseLabel, new Vector2(pauseWidth, WimhWidgets.Px(28f))))
            ImGui.OpenPopup("WimhPausePopup");

        if (ImGui.BeginPopup("WimhPausePopup"))
        {
            if (ImGui.MenuItem(Loc.T("common.pause_15m")))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(15), "window");
            if (ImGui.MenuItem(Loc.T("common.pause_30m")))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(30), "window");
            if (ImGui.MenuItem(Loc.T("common.pause_60m")))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(60), "window");
            ImGui.Separator();
            if (ImGui.MenuItem(Loc.T("common.pause_indefinite")))
                this.coordinator.RestoreAllTemporary(null, "window");
            ImGui.EndPopup();
        }
    }
}
