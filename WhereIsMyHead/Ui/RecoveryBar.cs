using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

// Standalone high-contrast recovery overlay drawn FIRST in Plugin.DrawUi() inside an isolated try/catch.
// Never click-through, never Esc-closable, independent of Dalamud theme colors.
internal sealed class RecoveryBar
{
    private const string WindowTitle = "Where Is My Head Recovery Bar###WhereIsMyHeadRecoveryBar";
    private const ImGuiWindowFlags WindowFlags =
        ImGuiWindowFlags.NoDecoration |
        ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing |
        ImGuiWindowFlags.NoNav |
        ImGuiWindowFlags.NoMove;

    private static readonly Vector4 WindowBgColor = new(0.10f, 0.12f, 0.16f, 0.96f);
    private static readonly Vector4 AlertBgColor = new(0.24f, 0.15f, 0.06f, 0.98f);
    private static readonly Vector4 BorderColor = new(0.60f, 0.72f, 0.88f, 0.80f);
    private static readonly Vector4 AlertBorderColor = new(0.95f, 0.70f, 0.25f, 0.95f);
    private static readonly Vector4 ButtonColor = new(0.20f, 0.25f, 0.33f, 0.96f);
    private static readonly Vector4 ButtonHoveredColor = new(0.30f, 0.42f, 0.58f, 1.00f);
    private static readonly Vector4 ButtonActiveColor = new(0.20f, 0.34f, 0.52f, 1.00f);
    private static readonly Vector4 TextColor = new(0.96f, 0.97f, 1.00f, 1.00f);
    private static readonly Vector4 MutedTextColor = new(0.75f, 0.80f, 0.88f, 1.00f);

    private readonly object alertGate = new();
    private readonly Configuration configuration;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly HotkeyController hotkeys;
    private readonly Action toggleMainWindow;
    private readonly Func<bool> isLoggedIn;
    private readonly Func<string?>? statusSuffixProvider;
    private string? alertText;
    private DateTime? alertExpiresUtc;
    private bool hoveredLastFrame;
    private float currentAlpha = RecoveryBarLayout.IdleAlpha;

    public RecoveryBar(
        Configuration configuration,
        RenderPolicyCoordinator coordinator,
        HotkeyController hotkeys,
        Action toggleMainWindow,
        Func<bool> isLoggedIn,
        Func<string?>? statusSuffixProvider = null)
    {
        this.configuration = configuration;
        this.coordinator = coordinator;
        this.hotkeys = hotkeys;
        this.toggleMainWindow = toggleMainWindow;
        this.isLoggedIn = isLoggedIn;
        this.statusSuffixProvider = statusSuffixProvider;
    }

    public void ShowAlert(string text, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(text) || duration <= TimeSpan.Zero)
            return;

        lock (this.alertGate)
        {
            this.alertText = text;
            this.alertExpiresUtc = DateTime.UtcNow + duration;
        }
    }

    public void ClearAlert()
    {
        lock (this.alertGate)
        {
            this.alertText = null;
            this.alertExpiresUtc = null;
        }
    }

    public void Draw()
    {
        var now = DateTime.UtcNow;
        var activeAlert = this.GetActiveAlert(now);
        var hasAlert = activeAlert is not null;
        var game2DEnabled = this.coordinator.CurrentDecision.Game2DUi.Enabled;
        var restoreHotkey = this.hotkeys.Get(HotkeyAction.RestoreAll);

        if (!RecoveryVisibilityPolicy.ShouldShowRecoveryBar(
                this.configuration.ShowRecoveryBar,
                restoreHotkey.IsSet,
                this.isLoggedIn(),
                game2DEnabled,
                hasAlert))
        {
            this.hoveredLastFrame = false;
            this.currentAlpha = RecoveryBarLayout.IdleAlpha;
            return;
        }

        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X <= 0f || viewport.Size.Y <= 0f)
        {
            this.hoveredLastFrame = false;
            return;
        }

        var targetAlpha = RecoveryBarLayout.ResolveTargetAlpha(this.hoveredLastFrame, hasAlert);
        this.currentAlpha = RecoveryBarLayout.StepAlpha(
            this.currentAlpha,
            targetAlpha,
            ImGui.GetIO().DeltaTime,
            PluginServices.UiBuilder.ShouldUseReducedMotion);

        var placement = RecoveryBarLayout.ComputePlacement(
            this.configuration.RecoveryBarCorner,
            viewport.Pos,
            viewport.Size,
            WimhWidgets.Px(RecoveryBarLayout.DefaultMargin));
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(placement.Position, ImGuiCond.Always, placement.Pivot);

        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, this.currentAlpha);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, WimhWidgets.Px(6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, WimhWidgets.Px(1f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(9f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, WimhWidgets.Px(6f, 0f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, WimhWidgets.Px(8f, 3f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, WimhWidgets.Px(4f));

        ImGui.PushStyleColor(ImGuiCol.WindowBg, hasAlert ? AlertBgColor : WindowBgColor);
        ImGui.PushStyleColor(ImGuiCol.Border, hasAlert ? AlertBorderColor : BorderColor);
        ImGui.PushStyleColor(ImGuiCol.Button, ButtonColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ButtonHoveredColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ButtonActiveColor);
        ImGui.PushStyleColor(ImGuiCol.Text, TextColor);

        try
        {
            if (ImGui.Begin(WindowTitle, WindowFlags))
            {
                this.hoveredLastFrame = ImGui.IsWindowHovered(
                    ImGuiHoveredFlags.AllowWhenBlockedByActiveItem | ImGuiHoveredFlags.ChildWindows);

                if (hasAlert)
                {
                    this.DrawAlertContent(activeAlert!);
                }
                else if (this.hoveredLastFrame)
                {
                    this.DrawHoverContent(restoreHotkey);
                }
                else
                {
                    var elapsed = this.coordinator.SavingStartedUtc is { } started
                        ? now - started
                        : (TimeSpan?)null;
                    var idleLabel = RecoveryBarLayout.BuildIdleLabel(elapsed);
                    var suffix = this.statusSuffixProvider?.Invoke();
                    ImGui.TextUnformatted(string.IsNullOrEmpty(suffix) ? idleLabel : $"{idleLabel} · {suffix}");
                }
            }
            else
            {
                this.hoveredLastFrame = false;
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleColor(6);
            ImGui.PopStyleVar(7);
        }
    }

    private void DrawAlertContent(string text)
    {
        WimhWidgets.DrawIcon(FontAwesomeIcon.ExclamationTriangle, ImGuiColors.WarningForeground);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("common.open")))
            this.toggleMainWindow();

        ImGui.SameLine();
        if (WimhWidgets.IconButton("DismissRecoveryAlert", FontAwesomeIcon.Times, Loc.T("recovery.dismiss_tooltip")))
            this.ClearAlert();
    }

    private void DrawHoverContent(HotkeyBinding restoreHotkey)
    {
        if (ImGui.Button(Loc.T("common.show_ui")))
        {
            this.hoveredLastFrame = false;
            this.coordinator.SetManualArea(RenderArea.Game2DUi, true, "recovery bar");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("recovery.show_ui_tooltip"));

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("common.restore_all")))
        {
            this.hoveredLastFrame = false;
            this.coordinator.RestoreAllTemporary(source: "recovery bar");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("recovery.restore_all_tooltip"));

        ImGui.SameLine();
        if (ImGui.Button(Loc.T("common.open")))
        {
            this.hoveredLastFrame = false;
            this.toggleMainWindow();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("recovery.open_tooltip"));

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var hint = restoreHotkey.IsSet
            ? $"[{this.hotkeys.Describe(HotkeyAction.RestoreAll)}]"
            : $"[{Loc.T("recovery.no_hotkey")}]";
        ImGui.TextColored(MutedTextColor, hint);
    }

    private string? GetActiveAlert(DateTime nowUtc)
    {
        lock (this.alertGate)
        {
            if (this.alertText is null)
                return null;
            if (this.alertExpiresUtc is { } expires && nowUtc >= expires)
            {
                this.alertText = null;
                this.alertExpiresUtc = null;
                return null;
            }

            return this.alertText;
        }
    }
}
