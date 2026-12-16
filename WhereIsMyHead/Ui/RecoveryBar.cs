using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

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

    private static readonly Vector4 WindowBgColor = new(0.14f, 0.16f, 0.20f, 0.92f);
    private static readonly Vector4 BorderColor = new(0.55f, 0.65f, 0.80f, 0.70f);
    private static readonly Vector4 ButtonColor = new(0.24f, 0.28f, 0.35f, 0.95f);
    private static readonly Vector4 ButtonHoveredColor = new(0.32f, 0.42f, 0.56f, 1.00f);
    private static readonly Vector4 ButtonActiveColor = new(0.22f, 0.34f, 0.50f, 1.00f);
    private static readonly Vector4 TextColor = new(0.95f, 0.97f, 1.00f, 1.00f);

    private readonly Configuration configuration;
    private readonly RenderControl renderControl;
    private readonly Action toggleMainWindow;
    private readonly Func<bool> isLoggedIn;
    private bool hoveredLastFrame;

    public RecoveryBar(
        Configuration configuration,
        RenderControl renderControl,
        Action toggleMainWindow,
        Func<bool> isLoggedIn)
    {
        this.configuration = configuration;
        this.renderControl = renderControl;
        this.toggleMainWindow = toggleMainWindow;
        this.isLoggedIn = isLoggedIn;
    }

    public void Draw()
    {
        if (!RecoveryBarLayout.ShouldShow(
                this.configuration.ShowRecoveryBar,
                this.isLoggedIn(),
                this.renderControl.RuntimePolicy.Game2DUiEnabled))
        {
            this.hoveredLastFrame = false;
            return;
        }

        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X <= 0f || viewport.Size.Y <= 0f)
        {
            this.hoveredLastFrame = false;
            return;
        }

        var placement = RecoveryBarLayout.ComputePlacement(
            this.configuration.RecoveryBarCorner,
            viewport.Pos,
            viewport.Size);
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(placement.Position, ImGuiCond.Always, placement.Pivot);

        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, RecoveryBarLayout.ResolveAlpha(this.hoveredLastFrame));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f, 6f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 0f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 3f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, WindowBgColor);
        ImGui.PushStyleColor(ImGuiCol.Border, BorderColor);
        ImGui.PushStyleColor(ImGuiCol.Button, ButtonColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ButtonHoveredColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ButtonActiveColor);
        ImGui.PushStyleColor(ImGuiCol.Text, TextColor);

        try
        {
            if (ImGui.Begin(WindowTitle, WindowFlags))
            {
                this.hoveredLastFrame = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);

                if (ImGui.Button("WIMH"))
                {
                    this.hoveredLastFrame = false;
                    this.toggleMainWindow();
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Toggle the Where Is My Head window.");

                ImGui.SameLine();

                if (ImGui.Button("Restore all"))
                {
                    this.hoveredLastFrame = false;
                    this.renderControl.SetAll(true, "recovery bar");
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Turn Game 2D UI, World-space UI and 3D world back ON.");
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
}
