using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace WhereIsMyHead.Runtime;

// Pure, Dalamud-free mapping from raw game flags into a ContextSnapshot.
internal static class ContextSnapshotBuilder
{
    public static ContextSnapshot Build(
        bool isLoggedIn,
        bool windowInactive,
        bool windowMinimized,
        bool isAfk,
        float inputTimerSeconds,
        bool inCombat,
        bool boundByDuty,
        bool boundByDuty56,
        bool boundByDuty95,
        bool occupiedInCutSceneEvent,
        bool watchingCutscene,
        bool watchingCutscene78,
        bool betweenAreas,
        bool betweenAreas51,
        bool crafting,
        bool editingPortrait,
        bool isGPosing,
        int idleDelaySeconds,
        bool isOnBattery = false)
    {
        if (!isLoggedIn)
            return ContextSnapshot.LoggedOut;

        var safeIdleSeconds = float.IsFinite(inputTimerSeconds) && inputTimerSeconds > 0f
            ? (double)inputTimerSeconds
            : 0d;
        var threshold = Math.Max(0, idleDelaySeconds);

        return new ContextSnapshot(
            IsLoggedIn: true,
            IsWindowActive: !windowInactive && !windowMinimized,
            IsWindowMinimized: windowMinimized,
            IsAfk: isAfk,
            IsIdle: safeIdleSeconds >= threshold,
            IdleSeconds: safeIdleSeconds,
            IsCrafting: crafting,
            IsInCombat: inCombat,
            IsInDuty: boundByDuty || boundByDuty56 || boundByDuty95,
            IsInCutscene: occupiedInCutSceneEvent || watchingCutscene || watchingCutscene78,
            IsInGpose: isGPosing,
            IsInPortrait: editingPortrait,
            IsBetweenAreas: betweenAreas || betweenAreas51,
            IsOnBattery: isOnBattery);
    }

    // Compares everything relevant to policy decisions without thrashing on sub-second idle timer drift.
    public static bool HasMaterialChange(in ContextSnapshot previous, in ContextSnapshot next) =>
        previous.IsLoggedIn != next.IsLoggedIn ||
        previous.IsWindowActive != next.IsWindowActive ||
        previous.IsWindowMinimized != next.IsWindowMinimized ||
        previous.IsAfk != next.IsAfk ||
        previous.IsIdle != next.IsIdle ||
        previous.IsCrafting != next.IsCrafting ||
        previous.IsInCombat != next.IsInCombat ||
        previous.IsInDuty != next.IsInDuty ||
        previous.IsInCutscene != next.IsInCutscene ||
        previous.IsInGpose != next.IsInGpose ||
        previous.IsInPortrait != next.IsInPortrait ||
        previous.IsBetweenAreas != next.IsBetweenAreas ||
        previous.IsOnBattery != next.IsOnBattery;
}

// Thin read-only Dalamud sensor feeding ContextSnapshot into RenderPolicyCoordinator.
// InputTimerModule is strictly read-only here: no timer or game state is ever written.
internal sealed unsafe class ContextCollector : IDisposable
{
    public static readonly TimeSpan DefaultSampleInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ActiveTimerPushInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WindowHandleRefreshInterval = TimeSpan.FromSeconds(5);

    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IPlayerState playerState;
    private readonly IDutyState dutyState;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly Configuration configuration;
    private readonly Func<bool>? isOnBattery;

    private readonly object snapshotGate = new();
    private DateTime lastSampleUtc = DateTime.MinValue;
    private DateTime lastPushUtc = DateTime.MinValue;
    private DateTime lastWindowHandleCheckUtc = DateTime.MinValue;
    private nint cachedMainWindowHandle;
    private ContextSnapshot lastSnapshot = ContextSnapshot.LoggedOut;
    private bool hasSampled;
    private bool started;
    private bool disposed;

    public ContextCollector(
        IClientState clientState,
        ICondition condition,
        IPlayerState playerState,
        IDutyState dutyState,
        RenderPolicyCoordinator coordinator,
        Configuration configuration,
        Func<bool>? isOnBattery = null)
    {
        this.clientState = clientState;
        this.condition = condition;
        this.playerState = playerState;
        this.dutyState = dutyState;
        this.coordinator = coordinator;
        this.configuration = configuration;
        this.isOnBattery = isOnBattery;
    }

    public ContextSnapshot LastSnapshot
    {
        get { lock (this.snapshotGate) return this.lastSnapshot; }
    }

    public void Start()
    {
        if (this.disposed || this.started)
            return;

        this.started = true;
        this.condition.ConditionChange += this.OnConditionChange;
        this.dutyState.DutyStarted += this.OnDutyStarted;
        this.SampleNow(DateTime.UtcNow, forcePush: true);
    }

    public void SampleIfDue(DateTime utcNow)
    {
        if (this.disposed || !this.started)
            return;

        if (utcNow - this.lastSampleUtc < DefaultSampleInterval)
            return;

        this.SampleNow(utcNow, forcePush: false);
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        if (!this.started)
            return;

        this.condition.ConditionChange -= this.OnConditionChange;
        this.dutyState.DutyStarted -= this.OnDutyStarted;
    }

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        _ = value;
        if (this.disposed || !IsRelevantConditionFlag(flag))
            return;

        this.SampleNow(DateTime.UtcNow, forcePush: true);
    }

    private void OnDutyStarted(IDutyStateEventArgs args)
    {
        _ = args;
        if (this.disposed)
            return;

        this.SampleNow(DateTime.UtcNow, forcePush: true);
    }

    private void SampleNow(DateTime utcNow, bool forcePush)
    {
        this.lastSampleUtc = utcNow;
        var snapshot = this.ReadSnapshot(utcNow);
        ContextSnapshot prev;
        bool prevHasSampled;
        lock (this.snapshotGate)
        {
            prev = this.lastSnapshot;
            prevHasSampled = this.hasSampled;
            this.lastSnapshot = snapshot;
            this.hasSampled = true;
        }

        var materialChange = !prevHasSampled || ContextSnapshotBuilder.HasMaterialChange(in prev, in snapshot);
        var rules = this.configuration.Automation ?? new AutomationSettings();
        var needsTimerTick = rules.Enabled && snapshot.IsLoggedIn &&
            ((rules.BackgroundEnabled && !snapshot.IsWindowActive) ||
             (rules.CraftingEnabled && snapshot.IsCrafting)) &&
            utcNow - this.lastPushUtc >= ActiveTimerPushInterval;

        if (forcePush || materialChange || needsTimerTick)
        {
            this.lastPushUtc = utcNow;
            this.coordinator.UpdateContext(in snapshot, utcNow);
        }
    }

    private ContextSnapshot ReadSnapshot(DateTime utcNow)
    {
        var isLoggedIn = this.clientState.IsLoggedIn;
        if (!isLoggedIn)
            return ContextSnapshot.LoggedOut;

        var framework = Framework.Instance();
        var windowInactive = framework != null && framework->WindowInactive;
        var windowMinimized = this.IsGameWindowMinimized(utcNow);
        var isAfk = this.playerState.IsAwayFromKeyboard;
        var inputTimerSeconds = ReadInputTimerSeconds();
        var idleDelaySeconds = (this.configuration.Automation ?? new AutomationSettings()).IdleDelaySeconds;
        var battery = false;
        try
        {
            battery = this.isOnBattery?.Invoke() ?? false;
        }
        catch
        {
            battery = false;
        }

        return ContextSnapshotBuilder.Build(
            isLoggedIn: true,
            windowInactive: windowInactive,
            windowMinimized: windowMinimized,
            isAfk: isAfk,
            inputTimerSeconds: inputTimerSeconds,
            inCombat: this.condition[ConditionFlag.InCombat],
            boundByDuty: this.condition[ConditionFlag.BoundByDuty],
            boundByDuty56: this.condition[ConditionFlag.BoundByDuty56],
            boundByDuty95: this.condition[ConditionFlag.BoundByDuty95],
            occupiedInCutSceneEvent: this.condition[ConditionFlag.OccupiedInCutSceneEvent],
            watchingCutscene: this.condition[ConditionFlag.WatchingCutscene],
            watchingCutscene78: this.condition[ConditionFlag.WatchingCutscene78],
            betweenAreas: this.condition[ConditionFlag.BetweenAreas],
            betweenAreas51: this.condition[ConditionFlag.BetweenAreas51],
            crafting: this.condition[ConditionFlag.Crafting],
            editingPortrait: this.condition[ConditionFlag.EditingPortrait],
            isGPosing: this.clientState.IsGPosing,
            idleDelaySeconds: idleDelaySeconds,
            isOnBattery: battery);
    }

    private bool IsGameWindowMinimized(DateTime utcNow)
    {
        if (this.cachedMainWindowHandle == 0 || utcNow - this.lastWindowHandleCheckUtc >= WindowHandleRefreshInterval)
        {
            this.lastWindowHandleCheckUtc = utcNow;
            try
            {
                using var current = Process.GetCurrentProcess();
                this.cachedMainWindowHandle = current.MainWindowHandle;
            }
            catch
            {
                this.cachedMainWindowHandle = 0;
            }
        }

        if (this.cachedMainWindowHandle == 0)
            return false;

        try
        {
            return IsIconic(this.cachedMainWindowHandle);
        }
        catch
        {
            return false;
        }
    }

    private static float ReadInputTimerSeconds()
    {
        // Strictly read-only access to InputTimerModule.
        var module = InputTimerModule.Instance();
        return module != null ? module->InputTimer : 0f;
    }

    private static bool IsRelevantConditionFlag(ConditionFlag flag) => flag is
        ConditionFlag.InCombat or
        ConditionFlag.BoundByDuty or
        ConditionFlag.BoundByDuty56 or
        ConditionFlag.BoundByDuty95 or
        ConditionFlag.OccupiedInCutSceneEvent or
        ConditionFlag.WatchingCutscene or
        ConditionFlag.WatchingCutscene78 or
        ConditionFlag.BetweenAreas or
        ConditionFlag.BetweenAreas51 or
        ConditionFlag.Crafting or
        ConditionFlag.EditingPortrait;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);
}
