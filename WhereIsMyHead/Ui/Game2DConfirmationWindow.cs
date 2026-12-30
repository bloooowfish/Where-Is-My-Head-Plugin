using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

// Centered always-on-top 15-second confirmation modal when turning Game 2D UI OFF.
// Drawn inside an isolated try/catch in Plugin.DrawUi() right after RecoveryBar.
internal sealed class Game2DConfirmationWindow
{
    private const string WindowTitle = "Confirm Game 2D UI OFF###WhereIsMyHeadGame2DConfirm";
    private const ImGuiWindowFlags WindowFlags =
        ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoResize |
        ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoNav;

    private static readonly Vector4 BgColor = new(0.11f, 0.12f, 0.16f, 0.97f);
    private static readonly Vector4 BorderColor = new(0.95f, 0.72f, 0.25f, 0.90f);

    private readonly Configuration configuration;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly Game2DConfirmationState state;
    private readonly PluginLogBuffer log;

    public Game2DConfirmationWindow(
        Configuration configuration,
        RenderPolicyCoordinator coordinator,
        Game2DConfirmationState state,
        PluginLogBuffer log)
    {
        this.configuration = configuration;
        this.coordinator = coordinator;
        this.state = state;
        this.log = log;
    }

    public bool IsActive => this.state.IsActive;

    public void Tick(DateTime utcNow)
    {
        if (this.state.IsActive && this.coordinator.CurrentDecision.Game2DUi.Enabled)
        {
            this.state.Reset();
            return;
        }

        if (this.state.Tick(utcNow))
        {
            this.coordinator.SetManualArea(RenderArea.Game2DUi, true, "confirmation timeout");
            this.log.Push("[Policy] Game 2D UI confirmation timed out; automatically turned back ON.");
        }
    }

    public void Draw()
    {
        this.Tick(DateTime.UtcNow);
        if (!this.state.IsActive)
            return;

        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X <= 0f || viewport.Size.Y <= 0f)
            return;

        var center = new Vector2(
            viewport.Pos.X + viewport.Size.X * 0.5f,
            viewport.Pos.Y + viewport.Size.Y * 0.5f);

        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(center, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(WimhWidgets.Px(360f, 150f), WimhWidgets.Px(460f, 320f));
        ImGui.SetNextWindowFocus();

        ImGui.PushStyleColor(ImGuiCol.WindowBg, BgColor);
        ImGui.PushStyleColor(ImGuiCol.Border, BorderColor);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, WimhWidgets.Px(1.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, WimhWidgets.Px(6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, WimhWidgets.Px(14f, 12f));

        try
        {
            if (ImGui.Begin(WindowTitle, WindowFlags))
            {
                WimhWidgets.DrawIcon(FontAwesomeIcon.ExclamationTriangle, ImGuiColors.WarningForeground);
                ImGui.SameLine();
                ImGui.TextColored(ImGuiColors.WarningForeground, "Game 2D UI is now OFF");

                WimhWidgets.VerticalSpace(4f);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + WimhWidgets.Px(390f));
                ImGui.TextUnformatted(
                    "Chat, hotbars, and the server info bar are hidden. " +
                    "Use the corner recovery bar or your Restore All hotkey to bring them back anytime.");
                ImGui.PopTextWrapPos();

                WimhWidgets.VerticalSpace(8f);
                var remaining = Math.Max(0.0, this.state.RemainingSeconds);
                var fraction = (float)Math.Clamp(remaining / Game2DConfirmationState.DefaultTimeoutSeconds, 0.0, 1.0);
                ImGui.PushStyleColor(ImGuiCol.PlotHistogram, ImGuiColors.WarningForeground);
                ImGui.ProgressBar(fraction, new Vector2(-1f, WimhWidgets.Px(8f)), string.Empty);
                ImGui.PopStyleColor();

                ImGui.TextColored(
                    ImGuiColors.DalamudGrey2,
                    $"Automatically turning Game 2D UI back ON in {Math.Ceiling(remaining):0}s.");

                WimhWidgets.VerticalSpace(8f);
                if (ImGui.Button("Keep OFF", WimhWidgets.Px(110f, 0f)))
                {
                    this.state.Confirm();
                    this.configuration.HasConfirmedGame2DOffOnce = true;
                    this.configuration.Save();
                    this.log.Push("[Policy] Game 2D UI OFF confirmed; future toggles will skip this prompt.");
                }

                ImGui.SameLine();
                if (ImGui.Button("Turn ON now", WimhWidgets.Px(120f, 0f)))
                {
                    this.state.Revert();
                    this.coordinator.SetManualArea(RenderArea.Game2DUi, true, "confirmation revert");
                    this.log.Push("[Policy] Game 2D UI turned back ON from confirmation modal.");
                }
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor(2);
        }
    }
}
