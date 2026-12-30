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
    SetPreset,
    Restore,
    Resume,
    Pause,
    SetAutomation,
    Status,
    Config,
    Diagnostics,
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
    string? Error = null,
    RenderPreset Preset = RenderPreset.Full,
    int? PauseMinutes = null)
{
    public const string Usage =
        "/wimh: toggle the window. " +
        "/wimh 3d|2d|worldui [on|off|toggle] | mode full|3doff|eco|ui|blackout | " +
        "all [on|off] | restore | resume | pause [minutes] | auto [on|off|toggle] | " +
        "apply | status | config | diag | trim | help.";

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
            case "restore":
                return NoArguments(parts, CommandKind.Restore);
            case "resume":
                return NoArguments(parts, CommandKind.Resume);
            case "status":
                return NoArguments(parts, CommandKind.Status);
            case "config":
                return NoArguments(parts, CommandKind.Config);
            case "diag":
                return NoArguments(parts, CommandKind.Diagnostics);
            case "pause":
            {
                if (parts.Length == 1)
                    return new(CommandKind.Pause);
                if (parts.Length > 2)
                    return Invalid($"Too many arguments: {string.Join(' ', parts)}");
                if (!int.TryParse(parts[1], out var minutes) || minutes < 1 || minutes > 1440)
                    return Invalid($"'pause' accepts whole minutes from 1 to 1440, not '{parts[1]}'.");
                return new(CommandKind.Pause, PauseMinutes: minutes);
            }

            case "auto":
            {
                if (parts.Length > 2)
                    return Invalid($"Too many arguments: {string.Join(' ', parts)}");
                var autoMode = parts.Length == 2 ? ParseMode(parts[1]) : SwitchMode.Toggle;
                if (autoMode is null)
                    return Invalid($"'auto' accepts on, off or toggle, not '{parts[1]}'.");
                return new(CommandKind.SetAutomation, Mode: autoMode.Value);
            }

            case "mode":
            {
                if (parts.Length != 2)
                    return Invalid("'mode' requires one preset: full, 3doff, eco, ui, or blackout.");
                RenderPreset? preset = parts[1].ToLowerInvariant() switch
                {
                    "full" => RenderPreset.Full,
                    "3doff" or "eco" => RenderPreset.Eco3D,
                    "ui" => RenderPreset.UiOnly,
                    "blackout" => RenderPreset.Blackout,
                    _ => null,
                };
                return preset is null
                    ? Invalid($"Unknown mode '{parts[1]}'. Expected full, 3doff, eco, ui, or blackout.")
                    : new(CommandKind.SetPreset, Preset: preset.Value);
            }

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
