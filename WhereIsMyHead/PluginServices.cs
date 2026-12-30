using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace WhereIsMyHead;

internal static class PluginServices
{
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    internal static IPluginLog Log { get; private set; } = null!;
    internal static IUiBuilder UiBuilder => PluginInterface.UiBuilder;
    internal static IGameInteropProvider Interop { get; private set; } = null!;
    internal static ISigScanner SigScanner { get; private set; } = null!;
    internal static IFramework Framework { get; private set; } = null!;
    internal static IDtrBar DtrBar { get; private set; } = null!;
    internal static IClientState ClientState { get; private set; } = null!;
    internal static IGameGui GameGui { get; private set; } = null!;
    internal static ICondition Condition { get; private set; } = null!;
    internal static IPartyList PartyList { get; private set; } = null!;

    internal static void Initialize(
        IDalamudPluginInterface pluginInterface,
        IPluginLog log,
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        IFramework framework,
        IDtrBar dtrBar,
        IClientState clientState,
        IGameGui gameGui,
        ICondition condition,
        IPartyList partyList)
    {
        PluginInterface = pluginInterface;
        Log = log;
        Interop = interop;
        SigScanner = sigScanner;
        Framework = framework;
        DtrBar = dtrBar;
        ClientState = clientState;
        GameGui = gameGui;
        Condition = condition;
        PartyList = partyList;
    }
}
