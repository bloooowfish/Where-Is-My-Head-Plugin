using System;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Ui;

namespace WhereIsMyHead;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/wimh";
    private const string ChatTag = "WIMH";

    [PluginService] private static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IGameInteropProvider Interop { get; set; } = null!;
    [PluginService] private static ISigScanner SigScanner { get; set; } = null!;
    [PluginService] private static IFramework Framework { get; set; } = null!;
    [PluginService] private static IDtrBar DtrBar { get; set; } = null!;
    [PluginService] private static IClientState ClientState { get; set; } = null!;
    [PluginService] private static IKeyState KeyState { get; set; } = null!;
    [PluginService] private static IChatGui Chat { get; set; } = null!;

    private readonly CancellationTokenSource lifetimeCts = new();
    private readonly Configuration configuration;
    private readonly PluginLogBuffer logBuffer;
    private readonly RenderHookController renderHooks;
    private readonly RenderControl renderControl;
    private readonly GpuTelemetryService telemetry;
    private readonly DtrVramEntry dtr;
    private readonly MainWindow mainWindow;
    private readonly RecoveryBar recoveryBar;
    private readonly LoginLifecycleController loginLifecycle;
    private bool disposed;

    public Plugin()
    {
        PluginServices.Initialize(
            PluginInterface,
            Log,
            Commands,
            Interop,
            SigScanner,
            Framework,
            DtrBar,
            ClientState);

        var uiBuilder = PluginInterface.UiBuilder;
        // GPose에서도 렌더링 토글 창을 조작할 수 있도록 자동 숨김을 해제한다.
        uiBuilder.DisableGposeUiHide = true;

        this.configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.logBuffer = new PluginLogBuffer();
        this.renderHooks = new RenderHookController(this.logBuffer);
        this.renderHooks.SetPolicy(LoginLifecycleController.InitialPolicy(this.configuration));
        this.renderControl = new RenderControl(this.configuration, this.renderHooks, this.logBuffer);
        this.telemetry = new GpuTelemetryService(this.lifetimeCts.Token, this.logBuffer);
        this.dtr = new DtrVramEntry(this.telemetry, this.renderHooks.World3D, this.configuration, () => this.mainWindow?.Toggle());
        var hotkeys = new HotkeyController(this.configuration, KeyState, this.renderControl, this.logBuffer);
        this.mainWindow = new MainWindow(
            this.configuration, this.renderHooks, this.renderControl, hotkeys, this.telemetry, this.dtr, this.logBuffer);
        this.recoveryBar = new RecoveryBar(
            this.configuration,
            this.renderControl,
            this.mainWindow.Toggle,
            () => ClientState.IsLoggedIn);
        this.loginLifecycle = new LoginLifecycleController(
            new DalamudLoginLifecycleSource(ClientState),
            this.renderHooks,
            this.configuration,
            this.lifetimeCts.Token,
            this.mainWindow.Open,
            this.logBuffer.Push);

        Commands.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = UiText.CommandHelp,
        });

        uiBuilder.OpenConfigUi += this.mainWindow.Open;
        uiBuilder.OpenMainUi += this.mainWindow.Open;
        uiBuilder.Draw += this.DrawUi;
        uiBuilder.HideUi += this.mainWindow.ResetHotkeyInput;

        this.logBuffer.Push("Plugin loaded.");
        _ = this.InitializeAsync();
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.lifetimeCts.Cancel();

        PluginServices.Commands.RemoveHandler(CommandName);
        PluginServices.UiBuilder.OpenConfigUi -= this.mainWindow.Open;
        PluginServices.UiBuilder.OpenMainUi -= this.mainWindow.Open;
        PluginServices.UiBuilder.Draw -= this.DrawUi;
        PluginServices.UiBuilder.HideUi -= this.mainWindow.ResetHotkeyInput;

        this.loginLifecycle.Dispose();
        this.dtr.Dispose();
        this.telemetry.Dispose();
        this.renderHooks.SetPolicy(RenderPolicy.AllEnabled);
        this.renderHooks.Dispose();
        this.configuration.Save();
        this.lifetimeCts.Dispose();
    }

    private bool IsAlive => !this.disposed && !this.lifetimeCts.IsCancellationRequested;

    private void DrawUi()
    {
        this.mainWindow.Draw();
        this.recoveryBar.Draw();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await this.telemetry.InitializeAsync().ConfigureAwait(false);
            if (!this.IsAlive)
                return;

            // 로그인 이벤트·훅 설치와 같은 스레드에서 시작해 InstallIfNeeded가 동시에 실행되지 않게 한다.
            await Framework.RunOnFrameworkThread(() =>
            {
                if (!this.IsAlive)
                    return;

                this.loginLifecycle.Start();
                this.logBuffer.Push("Runtime lifecycle started.");
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Runtime lifecycle initialization failed.");
            this.logBuffer.Push($"Runtime lifecycle initialization failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnCommand(string command, string arguments)
    {
        _ = command;
        var parsed = PluginCommand.Parse(arguments);
        switch (parsed.Kind)
        {
            case CommandKind.ToggleWindow:
                this.mainWindow.Toggle();
                break;
            case CommandKind.SetArea:
            {
                var enabled = parsed.Mode == SwitchMode.Toggle
                    ? this.renderControl.Toggle(parsed.Area, "command")
                    : this.SetArea(parsed.Area, parsed.Mode == SwitchMode.On);
                Chat.Print($"{RenderPolicy.Label(parsed.Area)} {(enabled ? "ON" : "OFF")}.", ChatTag);
                break;
            }

            case CommandKind.SetAll:
            {
                var enabled = parsed.Mode == SwitchMode.On;
                this.renderControl.SetAll(enabled, "command");
                Chat.Print($"All rendering {(enabled ? "ON" : "OFF")}.", ChatTag);
                break;
            }

            case CommandKind.ApplySaved:
                this.renderControl.ApplySaved("command");
                Chat.Print("Saved rendering settings applied.", ChatTag);
                break;
            case CommandKind.Trim:
            {
                var requested = this.telemetry.RequestTrim(out var message);
                this.logBuffer.Push(message);
                if (requested)
                    Chat.Print(message, ChatTag);
                else
                    Chat.PrintError(message, ChatTag);
                break;
            }

            default:
                if (parsed.Error is not null)
                    Chat.PrintError(parsed.Error, ChatTag);
                Chat.Print(PluginCommand.Usage, ChatTag);
                break;
        }
    }

    private bool SetArea(RenderArea area, bool enabled)
    {
        this.renderControl.Set(area, enabled, "command");
        return enabled;
    }
}
