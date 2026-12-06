namespace WhereIsMyHead.Runtime;

internal enum RenderArea
{
    Game2DUi,
    WorldSpaceUi,
    World3D,
}

internal readonly record struct RenderPolicy(
    bool Game2DUiEnabled,
    bool WorldSpaceUiEnabled,
    bool World3DEnabled)
{
    public static RenderPolicy Default => new(
        Game2DUiEnabled: true,
        WorldSpaceUiEnabled: false,
        World3DEnabled: false);

    public static RenderPolicy AllEnabled => new(
        Game2DUiEnabled: true,
        WorldSpaceUiEnabled: true,
        World3DEnabled: true);

    public static RenderPolicy FromConfiguration(IRuntimeConfiguration configuration) => new(
        configuration.Game2DUiEnabled,
        configuration.WorldSpaceUiEnabled,
        configuration.World3DEnabled);

    public bool IsEnabled(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => this.Game2DUiEnabled,
        RenderArea.WorldSpaceUi => this.WorldSpaceUiEnabled,
        RenderArea.World3D => this.World3DEnabled,
        _ => true,
    };

    public RenderPolicy With(RenderArea area, bool enabled) => area switch
    {
        RenderArea.Game2DUi => this with { Game2DUiEnabled = enabled },
        RenderArea.WorldSpaceUi => this with { WorldSpaceUiEnabled = enabled },
        RenderArea.World3D => this with { World3DEnabled = enabled },
        _ => this,
    };

    public static string Label(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => "Game 2D UI",
        RenderArea.WorldSpaceUi => "World-space UI",
        RenderArea.World3D => "3D world",
        _ => area.ToString(),
    };
}
