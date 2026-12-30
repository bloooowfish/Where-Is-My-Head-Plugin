using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal sealed class MainWindow : Window
{
    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly HotkeyController hotkeys;
    private readonly GpuTelemetryService telemetry;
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
        this.logBuffer = logBuffer;
        this.openSettings = openSettings;
        this.openDiagnostics = openDiagnostics;
        this.applyGame2DOffWithConfirm = applyGame2DOffWithConfirm;

        this.AllowBackgroundBlur = false;
        this.AllowClickthrough = false;
        this.Size = new Vector2(375f, 430f);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340f, 260f),
            MaximumSize = new Vector2(580f, 820f),
        };

        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            ShowTooltip = () => ImGui.SetTooltip("Open Settings"),
            Click = _ => this.openSettings(SettingsTab.General),
        });
        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Stethoscope,
            ShowTooltip = () => ImGui.SetTooltip("Open Diagnostics"),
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
        this.DrawActionBar(decision, now);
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
            suffix = $" · {DiagnosticPresentation.FormatDuration(now - started)}";
        else
        {
            var manual = this.coordinator.GetManualOverrideSnapshot();
            if (manual.IsTemporarilyRestored &&
                manual.RestoreExpiresUtc is { } expires &&
                expires > now)
                suffix = $" · {DiagnosticPresentation.FormatDuration(expires - now)} left";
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
            ImGui.ProgressBar(0f, new Vector2(-1f, WimhWidgets.Px(16f)), "Waiting for the game to render");
            ImGui.PopStyleColor();
        }
        else
        {
            var target = Math.Max(1u, world3D.ObservationTarget == 0 ? 120u : world3D.ObservationTarget);
            var count = Math.Min(world3D.ObservationCount, target);
            var fraction = count / (float)target;
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, ImGuiColors.InfoForeground);
            ImGui.ProgressBar(fraction, new Vector2(-1f, WimhWidgets.Px(16f)), $"3D warmup {count}/{target}");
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
            ImGui.TextUnformatted("Hook issue detected.");
            ImGui.SameLine();
            var diagWidth = WimhWidgets.Px(84f);
            var targetX = ImGui.GetWindowContentRegionMax().X - diagWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton("Diagnostics"))
                this.openDiagnostics(DiagnosticsTab.Hooks);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor();
    }

    private void DrawOnboardingCard()
    {
        var pad = WimhWidgets.Px(10f, 8f);
        var wrapWidth = Math.Max(WimhWidgets.Px(120f), ImGui.GetContentRegionAvail().X - pad.X * 2f);
        var bodyHeight = ImGui.CalcTextSize(UiText.OnboardingBody, false, wrapWidth).Y;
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
            ImGui.TextColored(ImGuiColors.InfoForeground, "First-time setup");
            ImGui.TextWrapped(UiText.OnboardingBody);
            WimhWidgets.VerticalSpace(3f);

            if (ImGui.SmallButton("Auto-save 3D only"))
            {
                this.configuration.Automation ??= new AutomationSettings();
                this.configuration.Automation.SuppressWorldSpaceUi = false;
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(true, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: Auto-save 3D only.");
            }

            ImGui.SameLine();
            if (ImGui.SmallButton("Stay manual"))
            {
                this.configuration.OnboardingCompleted = true;
                this.coordinator.SetAutomationEnabled(false, "onboarding");
                this.logBuffer.Push("[Policy] Onboarding completed: stay manual.");
            }

            WimhWidgets.VerticalSpace(2f);
            if (ImGui.SmallButton("Configure automation rules..."))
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
            ImGui.TextColored(ImGuiColors.WarningForeground, "Saved defaults not applied yet.");
            ImGui.SameLine();
            var applyWidth = WimhWidgets.Px(86f);
            var targetX = ImGui.GetWindowContentRegionMax().X - applyWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton("Apply saved"))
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

        if (WimhWidgets.PresetButton("Full", currentPreset == RenderPreset.Full, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.Full, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton("3D off", currentPreset == RenderPreset.Eco3D, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.Eco3D, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton("UI only", currentPreset == RenderPreset.UiOnly, buttonWidth))
            this.coordinator.SetPreset(RenderPreset.UiOnly, "preset bar");
        ImGui.SameLine();
        if (WimhWidgets.PresetButton("Blackout", currentPreset == RenderPreset.Blackout, buttonWidth))
        {
            if (effective.Game2DUiEnabled)
                this.applyGame2DOffWithConfirm(() => this.coordinator.SetPreset(RenderPreset.Blackout, "preset bar"));
            else
                this.coordinator.SetPreset(RenderPreset.Blackout, "preset bar");
        }

        if (showSave)
        {
            WimhWidgets.VerticalSpace(2f);
            ImGui.TextColored(ImGuiColors.WarningForeground, "Session differs from saved default.");
            ImGui.SameLine();
            var saveWidth = Math.Max(WimhWidgets.Px(96f), ImGui.CalcTextSize("Save default").X + WimhWidgets.Px(16f));
            var targetX = ImGui.GetWindowContentRegionMax().X - saveWidth;
            if (targetX > ImGui.GetCursorPosX())
                ImGui.SetCursorPosX(targetX);
            if (ImGui.SmallButton("Save default"))
                this.coordinator.SaveCurrentAsDefault("preset bar");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Save the current session layers as your login default.");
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
        var label = RenderPolicy.Label(area.Area);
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
        var world3DHotkey = this.hotkeys.Get(HotkeyAction.ToggleWorld3D);
        if (world3DHotkey.IsSet && world3DHotkey == this.hotkeys.Get(HotkeyAction.RestoreAll))
            WimhWidgets.DrawWrapped(ImGuiColors.WarningForeground, "3D world and Restore All share the same hotkey.");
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
        ImGui.TextUnformatted("Auto-saving");

        ImGui.SameLine();
        var configureWidth = WimhWidgets.Px(26f);
        var targetX = ImGui.GetWindowContentRegionMax().X - configureWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(targetX);
        if (WimhWidgets.IconButton("OpenAutomationTab", FontAwesomeIcon.SlidersH, "Configure automation rules", new Vector2(configureWidth, 0f)))
            this.openSettings(SettingsTab.Automation);

        ImGui.TextColored(ImGuiColors.DalamudGrey, this.coordinator.AutomationSummary);
    }

    private void DrawTelemetryStrip()
    {
        var gpu = this.telemetry.Snapshot;
        var vramText = gpu.Available
            ? $"VRAM {gpu.VramMb:N0} / {gpu.BudgetMb:N0} MB"
            : "VRAM --";

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(ImGuiColors.DalamudGrey2, "GPU --");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("GPU utilization / power telemetry is not yet enabled (Phase 2).");

        ImGui.SameLine();
        ImGui.TextColored(ImGuiColors.DalamudGrey, "|");
        ImGui.SameLine();
        ImGui.TextUnformatted(vramText);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(gpu.Available ? $"{UiText.BudgetHelp}" : $"VRAM unavailable: {gpu.Status}");

        ImGui.SameLine();
        var trimWidth = WimhWidgets.Px(54f);
        var targetX = ImGui.GetWindowContentRegionMax().X - trimWidth;
        if (targetX > ImGui.GetCursorPosX())
            ImGui.SetCursorPosX(targetX);
        if (ImGui.SmallButton("Trim"))
        {
            this.telemetry.RequestTrim(out var message);
            this.logBuffer.Push(message);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Request DXGI Trim. {UiText.TrimHelp}");
    }

    private void DrawActionBar(PolicyDecision decision, DateTime now)
    {
        var manual = this.coordinator.GetManualOverrideSnapshot();
        var isPaused = manual.IsTemporarilyRestored || manual.HasAnyOverride;
        var avail = ImGui.GetContentRegionAvail().X;
        var pauseWidth = WimhWidgets.Px(84f);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var primaryWidth = Math.Max(WimhWidgets.Px(120f), avail - pauseWidth - spacing);

        if (decision.IsAnySuppressed || !isPaused)
        {
            if (ImGui.Button("Restore all", new Vector2(primaryWidth, WimhWidgets.Px(28f))))
                this.coordinator.RestoreAllTemporary(source: "window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Temporarily pause saving and turn all rendering ON without changing saved defaults.");
        }
        else
        {
            if (ImGui.Button("Resume saving", new Vector2(primaryWidth, WimhWidgets.Px(28f))))
                this.coordinator.ResumeSaving("window");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Clear temporary pause / manual overrides and return to Automation or Saved defaults.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Pause ▾", new Vector2(pauseWidth, WimhWidgets.Px(28f))))
            ImGui.OpenPopup("WimhPausePopup");

        if (ImGui.BeginPopup("WimhPausePopup"))
        {
            if (ImGui.MenuItem("Pause 15m"))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(15), "window");
            if (ImGui.MenuItem("Pause 30m"))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(30), "window");
            if (ImGui.MenuItem("Pause 60m"))
                this.coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(60), "window");
            ImGui.Separator();
            if (ImGui.MenuItem("Pause until resumed"))
                this.coordinator.RestoreAllTemporary(null, "window");
            ImGui.EndPopup();
        }

        _ = now;
    }
}
