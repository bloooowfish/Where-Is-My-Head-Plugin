using System;

namespace WhereIsMyHead.Runtime;

internal enum CommandKind
{
    ToggleWindow,
    SetArea,
    SetAll,
    ApplySaved,
    Trim,
    Help,
}

internal enum SwitchMode
{
    Toggle,
    On,
    Off,
}

// `/wimh` 인자를 해석만 하고 실행은 Plugin이 맡는다. 매크로에서 쓰므로 대소문자를 구분하지 않는다.
internal readonly record struct PluginCommand(
    CommandKind Kind,
    RenderArea Area = RenderArea.World3D,
    SwitchMode Mode = SwitchMode.Toggle,
    string? Error = null)
{
    public const string Usage =
        "/wimh: toggle the window. " +
        "/wimh 3d|2d|worldui [on|off|toggle]: switch one area. " +
        "/wimh all [on|off]: switch every area (default on). " +
        "/wimh apply: apply saved settings. /wimh trim: request DXGI Trim.";

    public static PluginCommand Parse(string? arguments)
    {
        var parts = (arguments ?? string.Empty).Split(' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return new(CommandKind.ToggleWindow);

        var head = parts[0].ToLowerInvariant();
        switch (head)
        {
            case "help" or "?":
                return NoArguments(parts, CommandKind.Help);
            case "apply":
                return NoArguments(parts, CommandKind.ApplySaved);
            case "trim":
                return NoArguments(parts, CommandKind.Trim);
            case "all":
            {
                if (parts.Length > 2)
                    return Invalid($"Too many arguments: {string.Join(' ', parts)}");
                var mode = parts.Length == 2 ? ParseMode(parts[1]) : SwitchMode.On;
                if (mode is null or SwitchMode.Toggle)
                    return Invalid($"'all' accepts on or off, not '{parts[1]}'.");
                return new(CommandKind.SetAll, Mode: mode.Value);
            }
        }

        RenderArea? area = head switch
        {
            "3d" or "world" => RenderArea.World3D,
            "2d" or "ui" => RenderArea.Game2DUi,
            "worldui" or "ws" => RenderArea.WorldSpaceUi,
            _ => null,
        };
        if (area is null)
            return Invalid($"Unknown command: {parts[0]}");
        if (parts.Length > 2)
            return Invalid($"Too many arguments: {string.Join(' ', parts)}");

        var areaMode = parts.Length == 2 ? ParseMode(parts[1]) : SwitchMode.Toggle;
        return areaMode is null
            ? Invalid($"'{parts[0]}' accepts on, off or toggle, not '{parts[1]}'.")
            : new(CommandKind.SetArea, area.Value, areaMode.Value);
    }

    private static PluginCommand NoArguments(string[] parts, CommandKind kind) =>
        parts.Length == 1 ? new(kind) : Invalid($"'{parts[0]}' takes no arguments.");

    private static PluginCommand Invalid(string error) => new(CommandKind.Help, Error: error);

    private static SwitchMode? ParseMode(string value) => value.ToLowerInvariant() switch
    {
        "on" => SwitchMode.On,
        "off" => SwitchMode.Off,
        "toggle" => SwitchMode.Toggle,
        _ => null,
    };
}
