using System;
using System.Collections.Generic;
using Dalamud.Game.Config;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace WhereIsMyHead.Telemetry;

internal enum GameFpsAdviceSeverity
{
    Info,
    Good,
    Hint,
}

internal readonly record struct GameFpsAdvice(
    uint? FpsRaw,
    uint? FpsInActiveRaw,
    uint? FpsDownAfkRaw,
    bool ChillFramesLoaded,
    GameFpsAdviceSeverity Severity,
    string Summary,
    string[] Recommendations,
    bool SettingsUnreadable = false,
    bool FpsUncapped = false,
    bool InactiveCapOff = false,
    bool AfkCapOff = false);

/// <summary>
/// Read-only advisor inspecting FFXIV's native frame-rate settings and ChillFrames presence.
/// NEVER writes to <see cref="IGameConfig"/>.
/// </summary>
internal static class GameFpsAdvisor
{
    public const string ChillFramesInternalName = "ChillFrames";

    public static bool IsChillFramesPlugin(string? internalName, bool isLoaded) =>
        isLoaded && string.Equals(internalName, ChillFramesInternalName, StringComparison.OrdinalIgnoreCase);

    public static bool IsChillFramesLoaded(IEnumerable<IExposedPlugin>? plugins)
    {
        if (plugins is null)
            return false;

        foreach (var plugin in plugins)
        {
            if (IsChillFramesPlugin(plugin.InternalName, plugin.IsLoaded))
                return true;
        }

        return false;
    }

    public static GameFpsAdvice ReadFromGameConfig(IGameConfig? gameConfig, IEnumerable<IExposedPlugin>? plugins) =>
        ReadFromGameConfig(gameConfig, IsChillFramesLoaded(plugins));

    public static GameFpsAdvice ReadFromGameConfig(IGameConfig? gameConfig, bool chillFramesLoaded)
    {
        if (gameConfig is null)
            return Evaluate(null, null, null, chillFramesLoaded);

        uint? fps = TryReadUInt(gameConfig, SystemConfigOption.Fps);
        uint? fpsInActive = TryReadUInt(gameConfig, SystemConfigOption.FPSInActive);
        uint? fpsDownAfk = TryReadUInt(gameConfig, SystemConfigOption.FPSDownAFK);
        return Evaluate(fps, fpsInActive, fpsDownAfk, chillFramesLoaded);
    }

    public static GameFpsAdvice Evaluate(
        uint? fps,
        uint? fpsInActive,
        uint? fpsDownAfk,
        bool chillFramesLoaded)
    {
        var recommendations = new List<string>(4);

        if (chillFramesLoaded)
        {
            recommendations.Add("ChillFrames is loaded. Prefer ChillFrames for FPS limiting to avoid competing limiters.");
        }

        var settingsUnreadable = fps is null && fpsInActive is null && fpsDownAfk is null;
        var fpsUncapped = fps is 0;
        var inactiveCapOff = fpsInActive is 0;
        var afkCapOff = fpsDownAfk is 0;

        if (settingsUnreadable)
        {
            return new GameFpsAdvice(
                FpsRaw: null,
                FpsInActiveRaw: null,
                FpsDownAfkRaw: null,
                ChillFramesLoaded: chillFramesLoaded,
                Severity: GameFpsAdviceSeverity.Info,
                Summary: "Unable to read in-game FPS settings.",
                Recommendations: [.. recommendations],
                SettingsUnreadable: true);
        }

        if (fpsUncapped && !chillFramesLoaded)
            recommendations.Add("In-game frame rate limit is set to None. Capping FPS in System Configuration reduces peak GPU load.");

        if (inactiveCapOff && !chillFramesLoaded)
            recommendations.Add("Enable \"Limit frame rate when client is inactive\" in System Configuration to lower background GPU usage.");

        if (afkCapOff && !chillFramesLoaded)
            recommendations.Add("Enable \"Limit frame rate when away from keyboard\" in System Configuration to lower AFK GPU usage.");

        if (chillFramesLoaded)
        {
            return new GameFpsAdvice(
                FpsRaw: fps,
                FpsInActiveRaw: fpsInActive,
                FpsDownAfkRaw: fpsDownAfk,
                ChillFramesLoaded: true,
                Severity: GameFpsAdviceSeverity.Info,
                Summary: "ChillFrames detected — using its FPS limits is recommended.",
                Recommendations: [.. recommendations],
                SettingsUnreadable: false,
                FpsUncapped: fpsUncapped,
                InactiveCapOff: inactiveCapOff,
                AfkCapOff: afkCapOff);
        }

        if (recommendations.Count == 0)
        {
            return new GameFpsAdvice(
                FpsRaw: fps,
                FpsInActiveRaw: fpsInActive,
                FpsDownAfkRaw: fpsDownAfk,
                ChillFramesLoaded: false,
                Severity: GameFpsAdviceSeverity.Good,
                Summary: "In-game FPS limits are configured for background and AFK savings.",
                Recommendations: [],
                SettingsUnreadable: false,
                FpsUncapped: fpsUncapped,
                InactiveCapOff: inactiveCapOff,
                AfkCapOff: afkCapOff);
        }

        return new GameFpsAdvice(
            FpsRaw: fps,
            FpsInActiveRaw: fpsInActive,
            FpsDownAfkRaw: fpsDownAfk,
            ChillFramesLoaded: false,
            Severity: GameFpsAdviceSeverity.Hint,
            Summary: recommendations.Count == 1
                ? "1 in-game FPS setting can reduce idle GPU usage."
                : $"{recommendations.Count} in-game FPS settings can reduce idle GPU usage.",
            Recommendations: [.. recommendations],
            SettingsUnreadable: false,
            FpsUncapped: fpsUncapped,
            InactiveCapOff: inactiveCapOff,
            AfkCapOff: afkCapOff);
    }

    private static uint? TryReadUInt(IGameConfig gameConfig, SystemConfigOption option)
    {
        try
        {
            return gameConfig.TryGet(option, out uint value) ? value : null;
        }
        catch
        {
            return null;
        }
    }
}
