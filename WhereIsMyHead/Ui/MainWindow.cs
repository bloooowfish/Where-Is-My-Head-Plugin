using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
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
    private bool savedBannerDismissed;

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
        this.Size = new Vector2(396f, 475f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360f, 320f),
            MaximumSize = new Vector2(540f, 820f),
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

    public override void PreDraw() =>
        WimhTheme.PushForWindow(this.configuration.UseCustomDarkTheme);

    public override void PostDraw() =>
        WimhTheme.PopForWindow();

    public override void Draw()
    {
        WimhTheme.TitleBarAccent();
        using var content = WimhTheme.WindowContent();

        var now = DateTime.UtcNow;
        var decision = this.coordinator.CurrentDecision;
        var autoState = this.coordinator.GetAutomationUiState(now);
        var saved = this.coordinator.SavedPolicy;
        var effective = decision.EffectivePolicy;
        var world3D = this.renderHooks.World3D.Diagnostics;
        var game2D = this.renderHooks.Game2DUi.Diagnostics;
        var worldSpace = this.renderHooks.WorldSpaceUi.Diagnostics;

        this.DrawAttentionCardIfNeeded(game2D, worldSpace, world3D);

        if (!this.configuration.OnboardingCompleted)
            this.DrawOnboardingCard();

        if (!this.savedBannerDismissed &&
            !this.coordinator.SavedAppliedThisLogin &&
            saved != RenderPolicy.AllEnabled &&
            saved != effective &&
            !this.coordinator.GetManualOverrideSnapshot().HasAnyOverride)
            this.DrawSavedNotAppliedCard(saved);

        this.DrawStatusAndModeCard(decision, autoState, saved, effective, world3D, now);
        this.DrawRenderLayersCard(decision);
        this.DrawAutomationAndResourcesCard(autoState);
        this.DrawHotkeyConflict();
        this.DrawActionFooter(decision);
    }

    internal static bool IsCutsceneActive() =>
        PluginServices.Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
        PluginServices.Condition[ConditionFlag.WatchingCutscene78];

    private void DrawAttentionCardIfNeeded(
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

        using (WimhTheme.Card("main_attention", 10f, WimhTheme.Danger with { W = 0.14f }, WimhTheme.Danger with { W = 0.50f }))
        {
            ImGui.AlignTextToFramePadding();
            WimhWidgets.DrawIcon(FontAwesomeIcon.ExclamationTriangle, WimhTheme.Danger);
            ImGui.SameLine(0f, WimhWidgets.Px(7f));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("main.hook_issue"));
            var textEndX = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X;

            var label = Loc.T("main.open_diagnostics");
            var btnW = MathF.Max(WimhWidgets.Px(76f), ImGui.CalcTextSize(label).X + WimhWidgets.Px(16f));
            var rightX = ImGui.GetWindowContentRegionMax().X;
            var targetX = rightX - btnW;
            if (targetX > textEndX + WimhWidgets.Px(8f))
            {
                ImGui.SameLine();
                ImGui.SetCursorPosX(targetX);
            }

            if (WimhWidgets.SecondaryButton(label, new Vector2(btnW, 0f)))
                this.openDiagnostics(DiagnosticsTab.Hooks);
        }
    }

    private void DrawOnboardingCard()
    {
        using (WimhTheme.Card("main_onboarding", 12f, WimhTheme.AccentSoft, WimhTheme.Accent with { W = 0.48f }))
        {
            WimhWidgets.DrawIcon(FontAwesomeIcon.InfoCircle, WimhTheme.AccentHover);
            ImGui.SameLine(0f, WimhWidgets.Px(7f));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("main.onboarding_title"));
            WimhWidgets.DrawWrapped(WimhTheme.ActiveTextMuted, UiText.OnboardingBody);
            WimhWidgets.VerticalSpace(2f);

            var avail = ImGui.GetContentRegionAvail().X;
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var primaryW = MathF.Max(WimhWidgets.Px(120f), (avail - gap) * 0.56f);
            var secondaryW = MathF.Max(WimhWidgets.Px(90f), avail - gap - primaryW);

            if (WimhWidgets.PrimaryButton(Loc.T("main.onboarding_auto_3d"), new Vector2(primaryW, 0f)))
            {
                this.configuration.Automation ??= new AutomationSettings();
                this.configuration.Automation.SuppressWorldSpaceUi = false;
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(true, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: Auto-save 3D only.");
            }

            ImGui.SameLine();
            if (WimhWidgets.SecondaryButton(Loc.T("main.onboarding_stay_manual"), new Vector2(secondaryW, 0f)))
            {
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(false, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: stay manual.");
            }

            if (ImGui.SmallButton($"{Loc.T("main.onboarding_configure")}###OnboardingConfig"))
            {
                this.configuration.OnboardingCompleted = true;
                this.configuration.Save();
                this.openSettings(SettingsTab.Automation);
                this.logBuffer.Push("[Policy] Onboarding completed: opened automation settings.");
            }
        }
    }

    private void DrawSavedNotAppliedCard(RenderPolicy saved)
    {
        var savedPresetLabel = DiagnosticPresentation.PresetLabel(saved.MatchPreset());
        using (WimhTheme.Card("main_saved_banner", 10f, 6f, WimhTheme.Warning with { W = 0.12f }, WimhTheme.Warning with { W = 0.45f }))
        {
            var message = Loc.Tf("main.saved_not_applied_fmt", savedPresetLabel);
            var applyLabel = Loc.T("common.apply_saved");
            var rowH = ImGui.GetFrameHeight();
            var lineH = ImGui.GetTextLineHeight();
            var applyW = MathF.Max(WimhWidgets.Px(50f), ImGui.CalcTextSize(applyLabel).X + WimhWidgets.Px(14f));
            var closeW = WimhWidgets.Px(22f);
            var gap = WimhWidgets.Px(4f);
            var rightGroupW = applyW + gap + closeW;
            var msgW = ImGui.CalcTextSize(message).X;
            var availW = ImGui.GetContentRegionAvail().X;
            var rowStart = ImGui.GetCursorScreenPos();

            if (msgW + WimhWidgets.Px(10f) + rightGroupW <= availW)
            {
                ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + ((rowH - lineH) * 0.5f)));
                ImGui.TextColored(WimhTheme.Warning, message);

                var btnStartX = rowStart.X + availW - rightGroupW;
                ImGui.SetCursorScreenPos(new Vector2(btnStartX, rowStart.Y));
                if (WimhWidgets.SecondaryButton(applyLabel, new Vector2(applyW, rowH)))
                    this.coordinator.ApplySaved("window");

                ImGui.SetCursorScreenPos(new Vector2(btnStartX + applyW + gap, rowStart.Y));
                if (WimhWidgets.IconButton("DismissSavedBanner", FontAwesomeIcon.Times, Loc.T("common.dismiss"), new Vector2(closeW, rowH), subtle: true))
                    this.savedBannerDismissed = true;

                ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + rowH));
                ImGui.Dummy(new Vector2(availW, 0f));
            }
            else
            {
                WimhWidgets.DrawWrapped(WimhTheme.Warning, message);
                var rightX = ImGui.GetWindowContentRegionMax().X;
                ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), rightX - rightGroupW));
                if (WimhWidgets.SecondaryButton(applyLabel, new Vector2(applyW, rowH)))
                    this.coordinator.ApplySaved("window");
                ImGui.SameLine(0f, gap);
                if (WimhWidgets.IconButton("DismissSavedBanner", FontAwesomeIcon.Times, Loc.T("common.dismiss"), new Vector2(closeW, rowH), subtle: true))
                    this.savedBannerDismissed = true;
            }
        }
    }

    private void DrawStatusAndModeCard(
        PolicyDecision decision,
        AutomationUiState autoState,
        RenderPolicy saved,
        RenderPolicy effective,
        HookDiagnosticsSnapshot world3D,
        DateTime now)
    {
        using (WimhTheme.Card("main_status_mode", 12f))
        {
            var statusColor = WimhWidgets.OverallStatusColor(decision.Status);
            var headline = DiagnosticPresentation.LocalizedStatusHeadline(in decision, in autoState);
            var textH = ImGui.GetTextLineHeight();
            var saveBtnSize = WimhWidgets.Px(24f, 24f);
            var rowH = MathF.Max(textH, saveBtnSize.Y);
            var rowStart = ImGui.GetCursorScreenPos();
            var rowWidth = ImGui.GetContentRegionAvail().X;

            var dotY = rowStart.Y + ((rowH - textH) * 0.5f);
            ImGui.SetCursorScreenPos(new Vector2(rowStart.X, dotY));
            WimhWidgets.StatusDot(statusColor, 4.5f);
            var headlineX = ImGui.GetItemRectMax().X + WimhWidgets.Px(6f);

            ImGui.SetCursorScreenPos(new Vector2(headlineX, rowStart.Y + ((rowH - textH) * 0.5f)));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, headline);
            var headlineEndX = ImGui.GetItemRectMax().X;

            var timerText = this.BuildHeaderTimer(decision, now);
            var showSave = effective != saved;
            var timerW = string.IsNullOrEmpty(timerText) ? 0f : ImGui.CalcTextSize(timerText).X;
            var gap = (showSave && timerW > 0f) ? WimhWidgets.Px(6f) : 0f;
            var rightReserve = timerW + gap + (showSave ? saveBtnSize.X : 0f);

            if (rightReserve > 0f)
            {
                var rightEdge = rowStart.X + rowWidth;
                var startX = rightEdge - rightReserve;
                if (startX > headlineEndX + WimhWidgets.Px(8f))
                {
                    var curX = startX;
                    if (!string.IsNullOrEmpty(timerText))
                    {
                        ImGui.SetCursorScreenPos(new Vector2(curX, rowStart.Y + ((rowH - textH) * 0.5f)));
                        ImGui.TextColored(WimhTheme.ActiveTextMuted, timerText);
                        curX += timerW + gap;
                    }

                    if (showSave)
                    {
                        ImGui.SetCursorScreenPos(new Vector2(curX, rowStart.Y + ((rowH - saveBtnSize.Y) * 0.5f)));
                        if (WimhWidgets.IconButton(
                                "SaveDefaultPresetBtn",
                                FontAwesomeIcon.Save,
                                Loc.T("preset.save_tooltip"),
                                saveBtnSize,
                                subtle: true))
                        {
                            this.coordinator.SaveCurrentAsDefault("preset bar");
                        }
                    }
                }
            }

            ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + rowH));
            ImGui.Dummy(new Vector2(rowWidth, 0f));

            this.DrawWarmupIfNeeded(decision, world3D, now);

            WimhWidgets.VerticalSpace(4f);
            var currentPreset = effective.MatchPreset();
            var selectedIdx = currentPreset switch
            {
                RenderPreset.Full => 0,
                RenderPreset.Eco3D => 1,
                RenderPreset.UiOnly => 2,
                RenderPreset.Blackout => 3,
                _ => -1,
            };

            ReadOnlySpan<string> presetLabels =
            [
                Loc.T("preset.full"),
                Loc.T("preset.eco3d"),
                Loc.T("preset.uionly"),
                Loc.T("preset.blackout"),
            ];

            if (WimhWidgets.SegmentedControl("MainPresetSeg", presetLabels, selectedIdx, out var clickedIdx))
            {
                var target = clickedIdx switch
                {
                    0 => RenderPreset.Full,
                    1 => RenderPreset.Eco3D,
                    2 => RenderPreset.UiOnly,
                    3 => RenderPreset.Blackout,
                    _ => RenderPreset.Full,
                };

                if (target == RenderPreset.Blackout && effective.Game2DUiEnabled)
                    this.applyGame2DOffWithConfirm(() => this.coordinator.SetPreset(RenderPreset.Blackout, "preset bar"));
                else
                    this.coordinator.SetPreset(target, "preset bar");
            }

            if (currentPreset == RenderPreset.Custom)
            {
                ImGui.TextColored(WimhTheme.ActiveTextFaint, Loc.T("preset.custom"));
            }
        }
    }

    private string BuildHeaderTimer(PolicyDecision decision, DateTime now)
    {
        if (decision.Status == OverallStatus.Saving && this.coordinator.SavingStartedUtc is { } started)
            return DiagnosticPresentation.FormatDuration(now - started);

        var manual = this.coordinator.GetManualOverrideSnapshot();
        if (manual.IsTemporarilyRestored &&
            manual.RestoreExpiresUtc is { } expires &&
            expires > now)
            return DiagnosticPresentation.FormatDuration(expires - now);

        return string.Empty;
    }

    private void DrawWarmupIfNeeded(PolicyDecision decision, HookDiagnosticsSnapshot world3D, DateTime now)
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
            ImGui.TextColored(WimhTheme.Warning, Loc.T("main.warmup_waiting"));
            WimhWidgets.ThinProgressBar(0f, 5f, WimhTheme.Warning);
        }
        else
        {
            var target = Math.Max(1u, world3D.ObservationTarget == 0 ? 120u : world3D.ObservationTarget);
            var count = Math.Min(world3D.ObservationCount, target);
            ImGui.TextColored(WimhTheme.ActiveTextMuted, Loc.Tf("main.warmup_progress", count, target));
            WimhWidgets.ThinProgressBar(count / (float)target, 5f, WimhTheme.Info);
        }
    }

    private void DrawRenderLayersCard(PolicyDecision decision)
    {
        using (WimhTheme.Card("main_layers", 12f))
        {
            this.DrawLayerRow(decision.World3D, FontAwesomeIcon.Cube);
            WimhTheme.SubtleDivider();
            this.DrawLayerRow(decision.WorldSpaceUi, FontAwesomeIcon.Tags);
            WimhTheme.SubtleDivider();
            this.DrawLayerRow(decision.Game2DUi, FontAwesomeIcon.Desktop);

            if (!decision.Game2DUi.Enabled)
            {
                WimhWidgets.VerticalSpace(3f);
                var restore = this.hotkeys.Get(HotkeyAction.RestoreAll);
                var restoreText = restore.IsSet ? this.hotkeys.Describe(HotkeyAction.RestoreAll) : null;
                WimhWidgets.DrawWrapped(
                    WimhTheme.Warning,
                    RecoveryBarLayout.BuildGame2DUiNotice(
                        this.configuration.ShowRecoveryBar,
                        this.configuration.RecoveryBarCorner,
                        restoreText));
            }
        }
    }

    private void DrawLayerRow(AreaDecision area, FontAwesomeIcon icon)
    {
        var rowStart = ImGui.GetCursorScreenPos();
        var rowWidth = ImGui.GetContentRegionAvail().X;
        var textLineH = ImGui.GetTextLineHeight();
        var rowHeight = (textLineH * 2f) + WimhWidgets.Px(1f);

        // Vertically centered icon on the left
        var iconY = rowStart.Y + ((rowHeight - textLineH) * 0.5f);
        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, iconY));
        WimhWidgets.DrawIcon(icon, area.Enabled ? WimhTheme.AccentHover : WimhTheme.ActiveTextFaint);

        // Right-aligned pure-pill ToggleSwitch + optional active Auto/Safety/Hook-fault pill ONLY
        var gap = WimhWidgets.Px(8f);
        var switchW = WimhWidgets.Px(38f);
        var switchH = WimhWidgets.Px(20f);
        var switchX = rowStart.X + rowWidth - switchW;
        var switchY = rowStart.Y + ((rowHeight - switchH) * 0.5f);

        var pill = DiagnosticPresentation.LocalizedSourcePill(area);
        var pillW = !string.IsNullOrEmpty(pill) ? ImGui.CalcTextSize(pill).X + WimhWidgets.Px(14f) : 0f;
        var rightReserved = switchW + (pillW > 0f ? pillW + gap : 0f) + gap;

        // Title + concise subtitle clipped strictly before the pill/switch area
        var textX = rowStart.X + WimhWidgets.Px(26f);
        var maxTextRight = MathF.Max(textX + WimhWidgets.Px(40f), rowStart.X + rowWidth - rightReserved);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(new Vector2(textX, rowStart.Y), new Vector2(maxTextRight, rowStart.Y + rowHeight), true);

        ImGui.SetCursorScreenPos(new Vector2(textX, rowStart.Y));
        ImGui.TextColored(area.Enabled ? WimhTheme.ActiveTextStrong : WimhTheme.ActiveTextMuted, DiagnosticPresentation.AreaLabel(area.Area));

        ImGui.SetCursorScreenPos(new Vector2(textX, rowStart.Y + textLineH + WimhWidgets.Px(1f)));
        ImGui.TextColored(WimhTheme.ActiveTextFaint, DiagnosticPresentation.AreaSubtitle(area.Area));

        draw.PopClipRect();

        if (!string.IsNullOrEmpty(pill))
        {
            var pillH = textLineH + WimhWidgets.Px(4f);
            ImGui.SetCursorScreenPos(new Vector2(switchX - gap - pillW, rowStart.Y + ((rowHeight - pillH) * 0.5f)));
            WimhWidgets.PillBadge(pill, WimhWidgets.PolicySourceColor(area.Source));
        }

        ImGui.SetCursorScreenPos(new Vector2(switchX, switchY));
        var next = WimhWidgets.ToggleSwitch($"##LayerSwitch_{area.Area}", area.Enabled, out var clicked);

        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + rowHeight));
        ImGui.Dummy(new Vector2(rowWidth, 0f));

        if (!clicked)
            return;

        if (area.Area == RenderArea.Game2DUi && !next)
            this.applyGame2DOffWithConfirm(() => this.coordinator.SetManualArea(RenderArea.Game2DUi, false, "window"));
        else
            this.coordinator.SetManualArea(area.Area, next, "window");
    }

    private void DrawAutomationAndResourcesCard(AutomationUiState autoState)
    {
        using (WimhTheme.Card("main_auto_resources", 12f))
        {
            // Automation row
            var enabled = this.configuration.Automation?.Enabled ?? false;
            WimhWidgets.DrawIcon(FontAwesomeIcon.Bolt, enabled ? WimhTheme.Success : WimhTheme.ActiveTextFaint);
            ImGui.SameLine(0f, WimhWidgets.Px(7f));
            ImGui.TextColored(WimhTheme.ActiveTextStrong, Loc.T("main.auto_saving"));

            var switchW = WimhWidgets.Px(38f);
            var cfgBtnW = WimhWidgets.Px(24f);
            var rightX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX();
            ImGui.SameLine();
            ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), rightX - switchW - WimhWidgets.Px(6f) - cfgBtnW));

            if (WimhWidgets.IconButton(
                    "OpenAutomationTab",
                    FontAwesomeIcon.SlidersH,
                    Loc.T("main.auto_configure_tooltip"),
                    new Vector2(cfgBtnW, ImGui.GetTextLineHeight() + WimhWidgets.Px(4f)),
                    subtle: true))
            {
                this.openSettings(SettingsTab.Automation);
            }

            ImGui.SameLine(0f, WimhWidgets.Px(6f));
            var next = WimhWidgets.ToggleSwitch("##AutoSaveMasterSwitch", enabled, out var clicked);
            if (clicked)
                this.coordinator.SetAutomationEnabled(next, "window");

            WimhWidgets.DrawWrapped(WimhTheme.ActiveTextMuted, DiagnosticPresentation.FormatAutomationStatus(in autoState));

            WimhTheme.SubtleDivider();

            // Telemetry row
            var snap = this.telemetryCoordinator.Snapshot;
            var gpuText = snap.GpuAvailable ? GpuMetricsMath.FormatGpuPercent(snap.GpuPercent) : "GPU --";
            var fpsText = snap.FpsAvailable ? GpuMetricsMath.FormatFps(snap.Fps) : "-- FPS";
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(WimhTheme.ActiveTextStrong, gpuText);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(snap.GpuAvailable
                    ? Loc.Tf("main.gpu_tooltip_detail", $"{snap.GpuStatus} ({snap.GpuEngineInstanceCount})")
                    : $"{Loc.T("main.gpu_tooltip")} ({snap.GpuStatus})");
            }

            ImGui.SameLine(0f, WimhWidgets.Px(6f));
            ImGui.TextColored(WimhTheme.ActiveTextFaint, "·");
            ImGui.SameLine(0f, WimhWidgets.Px(6f));
            ImGui.TextColored(WimhTheme.ActiveText, fpsText);

            ImGui.SameLine();
            var trimLabel = Loc.T("common.trim");
            var trimW = MathF.Max(WimhWidgets.Px(46f), ImGui.CalcTextSize(trimLabel).X + WimhWidgets.Px(14f));
            var trimTargetX = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - trimW;
            if (trimTargetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(trimTargetX);
            if (WimhWidgets.SecondaryButton(trimLabel, new Vector2(trimW, 0f)))
            {
                this.telemetry.RequestTrim(out var message);
                this.logBuffer.Push(message);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.trim_tooltip"));

            // Sleek 6px VRAM progress bar
            var vramFraction = (snap.VramAvailable && snap.VramBudgetMb > 0)
                ? Math.Clamp(snap.VramMb / (float)snap.VramBudgetMb, 0f, 1f)
                : 0f;
            var vramColor = vramFraction >= 0.90f
                ? WimhTheme.Danger
                : (vramFraction >= 0.75f ? WimhTheme.Warning : WimhTheme.Accent);
            WimhWidgets.ThinProgressBar(vramFraction, 6f, vramColor);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(snap.VramAvailable
                    ? UiText.BudgetHelp
                    : Loc.Tf("main.vram_tooltip_unavail", snap.VramStatus));
            }

            ImGui.TextColored(WimhTheme.ActiveTextMuted, snap.SecondaryText);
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
                    ImGui.TextColored(WimhTheme.ActiveTextMuted, DiagnosticPresentation.LocalizePowerText(snap.SystemPowerText!));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Loc.T("main.power_system_tooltip"));
                }

                if (hasBoardPower)
                {
                    if (hasSystemPower)
                    {
                        ImGui.SameLine(0f, WimhWidgets.Px(6f));
                        ImGui.TextColored(WimhTheme.ActiveTextFaint, "·");
                        ImGui.SameLine(0f, WimhWidgets.Px(6f));
                    }

                    ImGui.TextColored(WimhTheme.ActiveTextMuted, DiagnosticPresentation.LocalizePowerText(snap.GpuBoardPowerText!));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Loc.T("main.power_nvml_tooltip"));
                }
            }
        }
    }

    private void DrawHotkeyConflict()
    {
        if (this.hotkeys.GetConflicts().Count > 0)
            WimhWidgets.DrawWrapped(WimhTheme.Warning, Loc.T("main.hotkey_conflict_short"));
    }

    private void DrawActionFooter(PolicyDecision decision)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var btnH = WimhWidgets.Px(32f);
        var autoEnabled = this.configuration.Automation?.Enabled ?? false;
        var savedDiffersFull = this.coordinator.SavedPolicy != RenderPolicy.AllEnabled;

        if (decision.IsAnySuppressed)
        {
            var pauseW = autoEnabled ? WimhWidgets.Px(46f) : 0f;
            var mainW = autoEnabled ? MathF.Max(WimhWidgets.Px(120f), avail - pauseW - gap) : avail;

            if (WimhWidgets.PrimaryButton(Loc.T("common.restore_all"), new Vector2(mainW, btnH)))
                this.coordinator.RestoreAllTemporary(null, "window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.restore_tooltip"));

            if (autoEnabled)
            {
                ImGui.SameLine();
                if (WimhWidgets.IconCaretButton("WimhPauseCaretBtn", FontAwesomeIcon.Clock, new Vector2(pauseW, btnH), Loc.T("main.tooltip_pause_menu")))
                    ImGui.OpenPopup("WimhPausePopup");
            }
        }
        else if (decision.Status == OverallStatus.Paused)
        {
            var pauseW = autoEnabled ? WimhWidgets.Px(46f) : 0f;
            var mainW = autoEnabled ? MathF.Max(WimhWidgets.Px(120f), avail - pauseW - gap) : avail;
            var resumeLabel = autoEnabled
                ? Loc.T("common.resume_saving")
                : (savedDiffersFull ? Loc.T("common.resume_saved_preset") : Loc.T("common.end_pause"));

            if (WimhWidgets.PrimaryButton(resumeLabel, new Vector2(mainW, btnH)))
                this.coordinator.ResumeSaving("window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.resume_tooltip"));

            if (autoEnabled)
            {
                ImGui.SameLine();
                if (WimhWidgets.IconCaretButton("WimhPauseCaretBtn", FontAwesomeIcon.Clock, new Vector2(pauseW, btnH), Loc.T("main.tooltip_pause_menu")))
                    ImGui.OpenPopup("WimhPausePopup");
            }
        }
        else if (autoEnabled)
        {
            var halfW = MathF.Max(WimhWidgets.Px(100f), (avail - gap) * 0.5f);
            if (WimhWidgets.SecondaryButton(Loc.T("common.turn_3d_off"), new Vector2(halfW, btnH)))
                this.coordinator.SetPreset(RenderPreset.Eco3D, "window");
            ImGui.SameLine();
            if (WimhWidgets.SecondaryButton(Loc.T("common.pause_auto"), new Vector2(avail - gap - halfW, btnH)))
                ImGui.OpenPopup("WimhPausePopup");
        }
        else
        {
            if (WimhWidgets.SecondaryButton(Loc.T("common.turn_3d_off"), new Vector2(avail, btnH)))
                this.coordinator.SetPreset(RenderPreset.Eco3D, "window");
        }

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
