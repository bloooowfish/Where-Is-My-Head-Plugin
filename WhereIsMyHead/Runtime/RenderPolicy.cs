namespace WhereIsMyHead.Runtime;

internal enum RenderArea
{
    Game2DUi,
    WorldSpaceUi,
    World3D,
}

internal enum RenderPreset
{
    Full,
    Eco3D,
    UiOnly,
    Blackout,
    Custom,
}

internal readonly record struct RenderPolicy(
    bool Game2DUiEnabled,
    bool WorldSpaceUiEnabled,
    bool World3DEnabled)
{
    public static RenderPolicy Default => AllEnabled;

    public static RenderPolicy AllEnabled => new(
        Game2DUiEnabled: true,
        WorldSpaceUiEnabled: true,
        World3DEnabled: true);

    public static RenderPolicy FromConfiguration(IRuntimeConfiguration configuration) => new(
        configuration.Game2DUiEnabled,
        configuration.WorldSpaceUiEnabled,
        configuration.World3DEnabled);

    public static RenderPolicy FromPreset(RenderPreset preset) => preset switch
    {
        RenderPreset.Full => new(true, true, true),
        RenderPreset.Eco3D => new(true, true, false),
        RenderPreset.UiOnly => new(true, false, false),
        RenderPreset.Blackout => new(false, false, false),
        _ => AllEnabled,
    };

    public RenderPreset MatchPreset() => (this.Game2DUiEnabled, this.WorldSpaceUiEnabled, this.World3DEnabled) switch
    {
        (true, true, true) => RenderPreset.Full,
        (true, true, false) => RenderPreset.Eco3D,
        (true, false, false) => RenderPreset.UiOnly,
        (false, false, false) => RenderPreset.Blackout,
        _ => RenderPreset.Custom,
    };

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

    public static string PresetLabel(RenderPreset preset) => preset switch
    {
        RenderPreset.Full => "Full",
        RenderPreset.Eco3D => "Eco (3D OFF)",
        RenderPreset.UiOnly => "UI Only",
        RenderPreset.Blackout => "Blackout",
        RenderPreset.Custom => "Custom",
        _ => preset.ToString(),
    };
}
