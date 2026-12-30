using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using WhereIsMyHead.Gpu;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;
using WhereIsMyHead.Ui;

namespace WhereIsMyHead;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/wimh";
    private const string ChatTag = "WIMH";
    private static readonly TimeSpan DrawErrorLogInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ChillFramesRefreshInterval = TimeSpan.FromSeconds(10);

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
    [PluginService] private static IGameGui GameGui { get; set; } = null!;
    [PluginService] private static ICondition Condition { get; set; } = null!;
    [PluginService] private static IPlayerState PlayerState { get; set; } = null!;
    [PluginService] private static IDutyState DutyState { get; set; } = null!;
    [PluginService] private static INotificationManager NotificationManager { get; set; } = null!;
    [PluginService] private static IGameConfig GameConfig { get; set; } = null!;
    [PluginService] private static IPartyList PartyList { get; set; } = null!;

    private readonly CancellationTokenSource lifetimeCts = new();
    private readonly Configuration configuration;
    private readonly PluginLogBuffer logBuffer;
    private readonly RenderHookController renderHooks;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly ContextCollector contextCollector;
    private readonly Game2DConfirmationState confirmationState;
    private readonly GpuTelemetryService telemetry;
    private readonly GpuEngineMonitor gpuEngineMonitor;
    private readonly PowerTelemetryService powerTelemetry;
    private readonly NvmlPowerProvider nvmlPower;
    private readonly TelemetryCoordinator telemetryCoordinator;
    private readonly PluginIpc pluginIpc;
    private readonly EffectMeasurer effectMeasurer;
    private readonly EcoFpsLimiter ecoFpsLimiter;
    private readonly DtrVramEntry dtr;
    private readonly HotkeyController hotkeys;
    private readonly WindowSystem windowSystem;
    private readonly MainWindow mainWindow;
    private readonly ManagementWindow managementWindow;
    private readonly StandbyOverlay standbyOverlay;
    private readonly RecoveryBar recoveryBar;
    private readonly Game2DConfirmationWindow confirmationWindow;
    private readonly LoginLifecycleController loginLifecycle;
    private readonly Stopwatch timerCheckWatch = Stopwatch.StartNew();
    private readonly Action coordinatorStateHandler;

    private AutoTrimState autoTrimState;
    private EffectMeasureTickOutput? lastEffectTick;
    private RenderPolicy? lastEffectRequestedPolicy;
    private ManualOverrideSnapshot? preMeasureManual;
    private DateTime lastChillFramesCheckUtc = DateTime.MinValue;
    private bool chillFramesLoaded;
    private DateTime lastDrawErrorLogUtc = DateTime.MinValue;
    private volatile bool disposed;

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
            ClientState,
            GameGui,
            Condition,
            PlayerState,
            DutyState,
            NotificationManager,
            GameConfig,
            PartyList);

        Loc.Apply(PluginInterface.UiLanguage);

        var uiBuilder = PluginInterface.UiBuilder;
        // GPose에서도 렌더링 토글 창을 조작할 수 있도록 자동 숨김을 해제한다.
        uiBuilder.DisableGposeUiHide = true;

        this.configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (this.configuration.MigrateIfNeeded())
            this.configuration.Save();

        this.logBuffer = new PluginLogBuffer();
        this.renderHooks = new RenderHookController(this.logBuffer);

        this.coordinator = new RenderPolicyCoordinator(this.configuration, this.renderHooks, this.logBuffer);
        this.telemetry = new GpuTelemetryService(this.lifetimeCts.Token, this.logBuffer);
        this.gpuEngineMonitor = new GpuEngineMonitor(this.lifetimeCts.Token, activity: this.logBuffer);
        this.powerTelemetry = new PowerTelemetryService(this.lifetimeCts.Token, activity: this.logBuffer);
        this.nvmlPower = new NvmlPowerProvider(this.lifetimeCts.Token, activity: this.logBuffer);
        this.telemetryCoordinator = new TelemetryCoordinator(
            this.telemetry,
            this.gpuEngineMonitor,
            fpsTracker: null,
            powerService: this.powerTelemetry,
            nvmlProvider: this.nvmlPower);
        this.contextCollector = new ContextCollector(
            ClientState,
            Condition,
            PlayerState,
            DutyState,
            this.coordinator,
            this.configuration,
            () => this.powerTelemetry.Snapshot.OnBattery);
        this.pluginIpc = new PluginIpc(PluginInterface, this.coordinator, this.logBuffer);
        this.effectMeasurer = new EffectMeasurer();
        this.ecoFpsLimiter = new EcoFpsLimiter();

        this.confirmationState = new Game2DConfirmationState();
        this.windowSystem = new WindowSystem("WhereIsMyHead");
        this.managementWindow = null!;
        this.mainWindow = null!;
        this.hotkeys = new HotkeyController(
            this.configuration,
            KeyState,
            this.coordinator,
            this.logBuffer,
            () => this.mainWindow.Toggle(),
            this.ApplyGame2DOffWithConfirm);
        this.mainWindow = new MainWindow(
            this.configuration,
            this.renderHooks,
            this.coordinator,
            this.hotkeys,
            this.telemetry,
            this.telemetryCoordinator,
            this.logBuffer,
            tab => this.managementWindow.OpenSettings(tab),
            tab => this.managementWindow.OpenDiagnostics(tab),
            this.ApplyGame2DOffWithConfirm);
        this.dtr = new DtrVramEntry(
            this.telemetry,
            this.telemetryCoordinator,
            this.coordinator,
            this.configuration,
            this.mainWindow.Toggle,
            () => this.hotkeys.ToggleSaving("dtr"));
        this.managementWindow = new ManagementWindow(
            this.configuration,
            this.renderHooks,
            this.coordinator,
            this.contextCollector,
            this.hotkeys,
            this.telemetry,
            this.telemetryCoordinator,
            this.effectMeasurer,
            this.dtr,
            this.logBuffer,
            this.StartEffectMeasurement,
            this.CancelEffectMeasurement,
            () => this.lastEffectTick,
            () => GameFpsAdvisor.ReadFromGameConfig(GameConfig, PluginInterface.InstalledPlugins),
            enabled => this.nvmlPower.SetEnabled(enabled));

        this.windowSystem.AddWindow(this.mainWindow);
        this.windowSystem.AddWindow(this.managementWindow);

        this.standbyOverlay = new StandbyOverlay(
            this.configuration,
            this.coordinator,
            this.hotkeys,
            () => ClientState.IsLoggedIn);
        this.recoveryBar = new RecoveryBar(
            this.configuration,
            this.coordinator,
            this.hotkeys,
            this.mainWindow.Toggle,
            () => ClientState.IsLoggedIn,
            () => StandbyOverlayLayout.BuildStatusLine(Condition[ConditionFlag.InDutyQueue], PartyList.Length));
        this.confirmationWindow = new Game2DConfirmationWindow(
            this.configuration,
            this.coordinator,
            this.confirmationState,
            this.logBuffer);
        this.loginLifecycle = new LoginLifecycleController(
            new DalamudLoginLifecycleSource(ClientState),
            this.renderHooks,
            this.configuration,
            this.lifetimeCts.Token,
            this.mainWindow.Open,
            this.logBuffer.Push,
            this.coordinator);

        this.coordinatorStateHandler = this.OnCoordinatorStateChanged;
        this.coordinator.StateChanged += this.coordinatorStateHandler;

        Commands.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = UiText.CommandHelp,
        });

        Framework.Update += this.OnFrameworkUpdate;
        ClientState.CfPop += this.OnCfPop;
        PluginInterface.LanguageChanged += this.OnLanguageChanged;
        uiBuilder.OpenConfigUi += this.OpenConfigUi;
        uiBuilder.OpenMainUi += this.mainWindow.Open;
        uiBuilder.Draw += this.DrawUi;
        uiBuilder.HideUi += this.hotkeys.ResetInput;

        this.gpuEngineMonitor.Start();
        this.powerTelemetry.Start();
        this.nvmlPower.SetEnabled(this.configuration.EnableNvmlPower);
        this.logBuffer.Push("Plugin loaded.");
        _ = this.InitializeAsync();
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.lifetimeCts.Cancel();

        Commands.RemoveHandler(CommandName);
        Framework.Update -= this.OnFrameworkUpdate;
        ClientState.CfPop -= this.OnCfPop;
        PluginInterface.LanguageChanged -= this.OnLanguageChanged;
        PluginServices.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        PluginServices.UiBuilder.OpenMainUi -= this.mainWindow.Open;
        PluginServices.UiBuilder.Draw -= this.DrawUi;
        PluginServices.UiBuilder.HideUi -= this.hotkeys.ResetInput;
        this.coordinator.StateChanged -= this.coordinatorStateHandler;

        this.windowSystem.RemoveAllWindows();
        this.pluginIpc.Dispose();
        this.standbyOverlay.Dispose();
        this.contextCollector.Dispose();
        this.loginLifecycle.Dispose();
        this.dtr.Dispose();
        this.coordinator.Dispose();
        this.telemetryCoordinator.Dispose();
        this.nvmlPower.Dispose();
        this.powerTelemetry.Dispose();
        this.gpuEngineMonitor.Dispose();
        this.telemetry.Dispose();
        this.renderHooks.SetPolicy(RenderPolicy.AllEnabled);
        this.renderHooks.Dispose();
        // Multi-client safety: never unconditionally call configuration.Save() in Dispose().
        this.lifetimeCts.Dispose();
    }

    private bool IsAlive => !this.disposed && !this.lifetimeCts.IsCancellationRequested;

    private void OpenConfigUi() => this.managementWindow.OpenSettings(SettingsTab.General);

    private void OnLanguageChanged(string language)
    {
        Loc.Apply(language);
        this.dtr.RefreshLanguage();
    }

    private void OnCoordinatorStateChanged()
    {
        if (this.disposed)
            return;

        this.telemetryCoordinator.SetSavingStartedUtc(this.coordinator.SavingStartedUtc);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!this.IsAlive)
            return;

        var now = DateTime.UtcNow;
        this.telemetryCoordinator.OnFrameworkUpdate(framework.UpdateDelta, now);
        this.contextCollector.SampleIfDue(now);
        this.hotkeys.Update();
        this.confirmationWindow.Tick(now);

        if (this.effectMeasurer.IsRunning)
            this.TickEffectMeasurer(now);

        if (this.timerCheckWatch.Elapsed >= TimeSpan.FromSeconds(1))
        {
            this.timerCheckWatch.Restart();
            this.coordinator.TickExpiries(now);

            var (shouldTrim, nextAutoTrim) = AutoTrimPolicy.Evaluate(
                this.autoTrimState,
                this.configuration.AutoTrimOnMinimize,
                this.contextCollector.LastSnapshot.IsWindowMinimized,
                !this.coordinator.CurrentDecision.World3D.Enabled,
                now);
            this.autoTrimState = nextAutoTrim;
            if (shouldTrim)
            {
                this.telemetry.RequestTrim(out var trimMsg);
                this.logBuffer.Push($"[GPU] Auto-trim: {trimMsg}");
            }
        }

        var decision = this.coordinator.CurrentDecision;
        var disableHide = RecoveryVisibilityPolicy.ShouldDisableCutsceneAndUserUiHide(
            in decision,
            this.confirmationState.IsActive);
        var uiBuilder = PluginServices.UiBuilder;
        uiBuilder.DisableCutsceneUiHide = disableHide;
        uiBuilder.DisableUserUiHide = disableHide;

        if (this.configuration.EcoFpsLimitEnabled)
        {
            if (now - this.lastChillFramesCheckUtc >= ChillFramesRefreshInterval)
            {
                this.lastChillFramesCheckUtc = now;
                this.chillFramesLoaded = GameFpsAdvisor.IsChillFramesLoaded(PluginInterface.InstalledPlugins);
            }

            var ctx = this.contextCollector.LastSnapshot;
            this.ecoFpsLimiter.ApplyIfNeeded(
                limiterEnabled: true,
                isAnySuppressed: decision.IsAnySuppressed,
                inCombat: ctx.IsInCombat,
                inDuty: ctx.IsInDuty,
                isBetweenAreas: ctx.IsBetweenAreas,
                chillFramesLoaded: this.chillFramesLoaded,
                targetFps: this.configuration.EcoFpsLimit,
                allowWithChillFrames: false);
        }
    }

    private void StartEffectMeasurement()
    {
        var now = DateTime.UtcNow;
        var previous = this.coordinator.CurrentDecision.EffectivePolicy;
        this.preMeasureManual = this.coordinator.GetManualOverrideSnapshot();
        var output = this.effectMeasurer.Start(previous, now);
        this.lastEffectTick = output;
        this.lastEffectRequestedPolicy = null;
        if (output.RequestedPolicy is { } requested)
            this.ApplyMeasurementPolicy(requested);
        this.logBuffer.Push("[GPU] Started effect measurement (10s ON / 5s settle / 10s OFF).");
    }

    private void CancelEffectMeasurement()
    {
        var now = DateTime.UtcNow;
        var output = this.effectMeasurer.Cancel("Cancelled by user.", now);
        this.lastEffectTick = output;
        this.RestorePreMeasurementOverrides(now);
        this.lastEffectRequestedPolicy = null;
        this.logBuffer.Push("[GPU] Effect measurement cancelled; previous overrides restored.");
    }

    private void TickEffectMeasurer(DateTime now)
    {
        var snap = this.telemetryCoordinator.Snapshot;
        var ctx = this.coordinator.CurrentContext;
        var dutyPopActive = ctx.DutyPopUtc is { } pop && now - pop < PolicyResolver.DutyPopSafetyWindow;

        var output = this.effectMeasurer.Tick(
            now,
            snap.GpuAvailable ? snap.GpuPercent : null,
            snap.FpsAvailable ? snap.Fps : 0.0,
            snap.VramAvailable ? snap.VramMb : null,
            ClientState.IsLoggedIn,
            Condition[ConditionFlag.InCombat],
            dutyPopActive);

        this.lastEffectTick = output;
        if (output.Phase is EffectMeasurePhase.Completed or EffectMeasurePhase.Cancelled)
        {
            this.RestorePreMeasurementOverrides(now);
            this.lastEffectRequestedPolicy = null;
            this.logBuffer.Push(output.Phase == EffectMeasurePhase.Completed
                ? "[GPU] Effect measurement completed; previous overrides restored."
                : $"[GPU] {output.StatusText}");
            return;
        }

        if (output.RequestedPolicy is { } requested)
            this.ApplyMeasurementPolicy(requested);
    }

    private void RestorePreMeasurementOverrides(DateTime now)
    {
        var captured = this.preMeasureManual;
        this.preMeasureManual = null;
        if (captured is not { } saved || !ClientState.IsLoggedIn)
            return;

        foreach (var area in new[] { RenderArea.Game2DUi, RenderArea.WorldSpaceUi, RenderArea.World3D })
        {
            if (saved.Get(area) is { } value)
                this.coordinator.SetManualArea(area, value, "measure");
            else
                this.coordinator.ClearManualOverride(area, "measure");
        }

        if (saved.IsTemporarilyRestored)
        {
            if (saved.RestoreExpiresUtc is { } expires)
            {
                if (expires > now)
                    this.coordinator.RestoreAllTemporary(expires - now, "measure");
            }
            else
            {
                this.coordinator.RestoreAllTemporary(null, "measure");
            }
        }
    }

    private void ApplyMeasurementPolicy(RenderPolicy policy)
    {
        if (this.lastEffectRequestedPolicy == policy)
            return;

        this.lastEffectRequestedPolicy = policy;
        var current = this.coordinator.CurrentDecision.EffectivePolicy;
        if (current.Game2DUiEnabled != policy.Game2DUiEnabled)
            this.coordinator.SetManualArea(RenderArea.Game2DUi, policy.Game2DUiEnabled, "measure");
        if (current.WorldSpaceUiEnabled != policy.WorldSpaceUiEnabled)
            this.coordinator.SetManualArea(RenderArea.WorldSpaceUi, policy.WorldSpaceUiEnabled, "measure");
        if (current.World3DEnabled != policy.World3DEnabled)
            this.coordinator.SetManualArea(RenderArea.World3D, policy.World3DEnabled, "measure");
    }

    private void OnCfPop(Lumina.Excel.Sheets.ContentFinderCondition duty)
    {
        _ = duty;
        if (!this.IsAlive)
            return;

        var alertText = Loc.T("recovery.duty_pop_alert");
        this.coordinator.NotifyDutyPop(DateTime.UtcNow);
        this.recoveryBar.ShowAlert(alertText, PolicyResolver.DutyPopSafetyWindow);

        try
        {
            NotificationManager.AddNotification(new Notification
            {
                Title = "Where Is My Head",
                Content = alertText,
                Type = NotificationType.Warning,
                InitialDuration = TimeSpan.FromSeconds(10),
                RespectUiHidden = false,
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to post DutyPop notification.");
        }
    }

    private void DrawUi()
    {
        if (this.disposed)
            return;

        try
        {
            this.standbyOverlay.Draw();
        }
        catch (Exception ex)
        {
            this.LogDrawError("StandbyOverlay", ex);
        }

        try
        {
            this.recoveryBar.Draw();
        }
        catch (Exception ex)
        {
            this.LogDrawError("RecoveryBar", ex);
        }

        try
        {
            this.confirmationWindow.Draw();
        }
        catch (Exception ex)
        {
            this.LogDrawError("Game2DConfirmationWindow", ex);
        }

        try
        {
            this.windowSystem.Draw();
        }
        catch (Exception ex)
        {
            this.LogDrawError("WindowSystem", ex);
        }
    }

    private void LogDrawError(string surface, Exception ex)
    {
        var now = DateTime.UtcNow;
        if (now - this.lastDrawErrorLogUtc < DrawErrorLogInterval)
            return;

        this.lastDrawErrorLogUtc = now;
        Log.Error(ex, "Unhandled exception while drawing {Surface}.", surface);
        this.logBuffer.Push($"[UI] Draw error in {surface}: {ex.GetType().Name}: {ex.Message}");
    }

    private void ApplyGame2DOffWithConfirm(Action applyAction)
    {
        applyAction();

        var shouldConfirm = !this.configuration.HasConfirmedGame2DOffOnce && this.configuration.ConfirmGame2DOff;
        if (shouldConfirm && !this.coordinator.CurrentDecision.Game2DUi.Enabled)
        {
            this.confirmationState.Start(DateTime.UtcNow);
            this.logBuffer.Push("[Policy] Started 15s confirmation countdown for Game 2D UI OFF.");
        }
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
                this.contextCollector.Start();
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

            case CommandKind.Config:
                this.managementWindow.OpenSettings(SettingsTab.General);
                break;

            case CommandKind.Diagnostics:
                this.managementWindow.OpenDiagnostics(DiagnosticsTab.Hooks);
                break;

            case CommandKind.Status:
            {
                var d = this.coordinator.CurrentDecision;
                var preset = RenderPolicy.PresetLabel(d.EffectivePolicy.MatchPreset());
                Chat.Print(
                    $"Status: {DiagnosticPresentation.OverallStatusLabel(d.Status)} ({preset}) | " +
                    $"3D {DiagnosticPresentation.OnOff(d.World3D.Enabled)}, " +
                    $"WorldUI {DiagnosticPresentation.OnOff(d.WorldSpaceUi.Enabled)}, " +
                    $"2D {DiagnosticPresentation.OnOff(d.Game2DUi.Enabled)} | " +
                    $"Auto: {(this.configuration.Automation?.Enabled == true ? "ON" : "OFF")}.",
                    ChatTag);
                break;
            }

            case CommandKind.SetPreset:
            {
                if (parsed.Preset == RenderPreset.Blackout && this.coordinator.CurrentDecision.Game2DUi.Enabled)
                    this.ApplyGame2DOffWithConfirm(() => this.coordinator.SetPreset(parsed.Preset, "command"));
                else
                    this.coordinator.SetPreset(parsed.Preset, "command");
                Chat.Print($"Preset set to {RenderPolicy.PresetLabel(parsed.Preset)}.", ChatTag);
                break;
            }

            case CommandKind.SetArea:
            {
                bool enabled;
                if (parsed.Mode == SwitchMode.Toggle)
                {
                    var current = this.coordinator.CurrentDecision.For(parsed.Area).Enabled;
                    enabled = !current;
                }
                else
                {
                    enabled = parsed.Mode == SwitchMode.On;
                }

                if (parsed.Area == RenderArea.Game2DUi && !enabled)
                    this.ApplyGame2DOffWithConfirm(() => this.coordinator.SetManualArea(RenderArea.Game2DUi, false, "command"));
                else
                    this.coordinator.SetManualArea(parsed.Area, enabled, "command");

                Chat.Print($"{RenderPolicy.Label(parsed.Area)} {(enabled ? "ON" : "OFF")}.", ChatTag);
                break;
            }

            case CommandKind.SetAll:
            {
                if (parsed.Mode == SwitchMode.On)
                {
                    this.coordinator.RestoreAllTemporary(source: "command");
                    Chat.Print("All rendering temporarily ON (saved defaults preserved).", ChatTag);
                }
                else
                {
                    if (this.coordinator.CurrentDecision.Game2DUi.Enabled)
                        this.ApplyGame2DOffWithConfirm(() => this.coordinator.SetPreset(RenderPreset.Blackout, "command"));
                    else
                        this.coordinator.SetPreset(RenderPreset.Blackout, "command");
                    Chat.Print("All rendering OFF (Blackout).", ChatTag);
                }

                break;
            }

            case CommandKind.Restore:
                this.coordinator.RestoreAllTemporary(source: "command");
                Chat.Print("Temporary restore ON (saved defaults preserved).", ChatTag);
                break;

            case CommandKind.Resume:
                this.coordinator.ResumeSaving("command");
                Chat.Print("Resumed saving policy.", ChatTag);
                break;

            case CommandKind.Pause:
            {
                TimeSpan? duration = parsed.PauseMinutes is { } m ? TimeSpan.FromMinutes(m) : null;
                this.coordinator.RestoreAllTemporary(duration, "command");
                Chat.Print(
                    duration is { } d
                        ? $"Saving paused for {d.TotalMinutes:0}m."
                        : "Saving paused until resumed.",
                    ChatTag);
                break;
            }

            case CommandKind.SetAutomation:
            {
                var current = this.configuration.Automation?.Enabled ?? false;
                var next = parsed.Mode switch
                {
                    SwitchMode.On => true,
                    SwitchMode.Off => false,
                    _ => !current,
                };
                this.coordinator.SetAutomationEnabled(next, "command");
                Chat.Print($"Auto-saving {(next ? "ON" : "OFF")}.", ChatTag);
                break;
            }

            case CommandKind.ApplySaved:
                this.coordinator.ApplySaved("command");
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
}
