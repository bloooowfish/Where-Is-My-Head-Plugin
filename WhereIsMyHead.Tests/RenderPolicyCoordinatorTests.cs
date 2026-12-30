using System;
using System.Threading;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class RenderPolicyCoordinatorTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FreshCoordinator_StartsLoggedOutFailSafe()
    {
        var config = new Configuration { World3DEnabled = false, AutoApplyAfterLogin = true };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { });

        Assert.False(coordinator.CurrentContext.IsLoggedIn);
        Assert.Equal(RenderPolicy.AllEnabled, coordinator.EffectivePolicy);
        Assert.Equal(PolicySource.Safety, coordinator.CurrentDecision.World3D.Source);
        Assert.Equal(PolicyReason.LoggedOut, coordinator.CurrentDecision.World3D.Reason);
    }

    [Fact]
    public void SetManualArea_AndSetPreset_AreSessionOnly_DoNotSave()
    {
        var now = T0;
        var saveCount = 0;
        var config = new Configuration();
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => saveCount++, () => now);
        coordinator.MarkLoggedIn(true, now);

        coordinator.SetManualArea(RenderArea.World3D, false, "test");
        Assert.False(coordinator.CurrentDecision.World3D.Enabled);
        Assert.True(config.World3DEnabled);
        Assert.Equal(0, saveCount);
        Assert.Equal(now, coordinator.SavingStartedUtc);

        coordinator.SetPreset(RenderPreset.UiOnly, "test");
        Assert.Equal(new RenderPolicy(true, false, false), coordinator.EffectivePolicy);
        Assert.Equal(RenderPolicy.AllEnabled, coordinator.SavedPolicy);
        Assert.Equal(0, saveCount);

        coordinator.SaveCurrentAsDefault("test");
        Assert.Equal(new RenderPolicy(true, false, false), coordinator.SavedPolicy);
        Assert.Equal(1, saveCount);
        Assert.False(coordinator.GetManualOverrideSnapshot().HasAnyOverride);
    }

    [Fact]
    public void RestoreAllTemporary_PreservesSaved_AndResumeSavingRestores()
    {
        var now = T0;
        var config = new Configuration { World3DEnabled = false };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        coordinator.ApplySaved("init");
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(2), "hotkey");
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.False(config.World3DEnabled);
        Assert.Equal(OverallStatus.Paused, coordinator.CurrentDecision.Status);
        Assert.Null(coordinator.SavingStartedUtc);

        coordinator.ResumeSaving("ui");
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);
        Assert.Equal(OverallStatus.Saving, coordinator.CurrentDecision.Status);
    }

    [Fact]
    public void NotifyDutyPop_AndExternalLease_ForceSafetyOn()
    {
        var now = T0;
        var config = new Configuration { World3DEnabled = false };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        coordinator.SetManualArea(RenderArea.World3D, false, "manual");
        coordinator.NotifyDutyPop(now);
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.Equal(PolicySource.Safety, coordinator.CurrentDecision.World3D.Source);

        now = now.AddSeconds(61);
        Assert.True(coordinator.TickExpiries(now));
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        coordinator.GrantExternalRestoreLease("companion", TimeSpan.FromSeconds(10), "ipc");
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.Equal(PolicySource.Safety, coordinator.CurrentDecision.World3D.Source);

        now = now.AddSeconds(10);
        Assert.True(coordinator.TickExpiries(now));
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        coordinator.GrantExternalRestoreLease("companion", TimeSpan.FromSeconds(10), "ipc");
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        coordinator.RevokeExternalRestoreLease("companion", "ipc");
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);
    }

    [Fact]
    public void TickExpiries_ExpiresTemporaryRestore_AndSnapshotReflectsState()
    {
        var now = T0;
        var config = new Configuration { World3DEnabled = false };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        Assert.False(coordinator.TickExpiries(now));
        coordinator.RestoreAllTemporary(TimeSpan.FromSeconds(30), "hotkey");
        var snap = coordinator.GetManualOverrideSnapshot();
        Assert.True(snap.IsTemporarilyRestored);
        Assert.Equal(now.AddSeconds(30), snap.RestoreExpiresUtc);
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);

        Assert.False(coordinator.TickExpiries(now.AddSeconds(29)));
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);

        Assert.True(coordinator.TickExpiries(now.AddSeconds(30)));
        Assert.False(coordinator.GetManualOverrideSnapshot().IsTemporarilyRestored);
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);
    }

    [Fact]
    public void LoginLifecycleController_StartWhileLoggedOut_MarksCoordinatorLoggedOut()
    {
        var source = new FakeLoginSource { IsLoggedIn = false };
        var lifecycleHooks = new NoOpRenderHookController();
        var config = new Configuration { World3DEnabled = false, AutoApplyAfterLogin = true };
        using var coordinatorHooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, coordinatorHooks, log, () => { });
        coordinator.MarkLoggedIn(true);
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        using var lifecycle = new LoginLifecycleController(source, lifecycleHooks, config, CancellationToken.None, coordinator: coordinator);
        lifecycle.Start();

        Assert.False(coordinator.CurrentContext.IsLoggedIn);
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.Equal(PolicyReason.LoggedOut, coordinator.CurrentDecision.World3D.Reason);
    }

    [Fact]
    public void MarkLoggedIn_False_ClearsManualOverrides_AndRecordsTrace()
    {
        var now = T0;
        var config = new Configuration { AutoApplyAfterLogin = false, World3DEnabled = false };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);

        coordinator.MarkLoggedIn(true, now);
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.Equal(PolicyReason.AutoApplyDisabled, coordinator.CurrentDecision.World3D.Reason);

        coordinator.SetManualArea(RenderArea.World3D, false, "manual");
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        coordinator.MarkLoggedIn(false, now.AddSeconds(5));
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
        Assert.False(coordinator.ManualOverride.HasAnyOverride);
        Assert.True(coordinator.Trace.Count > 0);
    }

    [Fact]
    public void SetAutomationEnabled_PersistsSetting()
    {
        var saveCount = 0;
        var config = new Configuration();
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => saveCount++);

        coordinator.SetAutomationEnabled(true, "ui");
        Assert.True(config.Automation.Enabled);
        Assert.Equal(1, saveCount);

        coordinator.MarkLoggedIn(true);
        var updated = new AutomationSettings { Enabled = true, AfkEnabled = true, SuppressWorldSpaceUi = true };
        coordinator.SetAutomationSettings(updated, "settings");
        Assert.True(config.Automation.SuppressWorldSpaceUi);
        Assert.Equal(2, saveCount);
        Assert.Contains("watching", coordinator.GetAutomationStatusLine());
    }

    [Fact]
    public void RestoreAllTemporary_AndSetPresetFull_InManualOnlyMode_ReturnToFullWithoutPause()
    {
        var now = T0;
        var config = new Configuration(); // Automation.Enabled=false, SavedPolicy=AllEnabled
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        coordinator.SetManualArea(RenderArea.World3D, false, "test");
        Assert.Equal(OverallStatus.Saving, coordinator.CurrentDecision.Status);

        coordinator.RestoreAllTemporary(null, "test");
        Assert.NotEqual(OverallStatus.Paused, coordinator.CurrentDecision.Status);
        Assert.Equal(OverallStatus.Starting, coordinator.CurrentDecision.Status); // headless hooks are NotScanned
        Assert.False(coordinator.GetManualOverrideSnapshot().HasAnyOverride);
        Assert.Equal(RenderPolicy.AllEnabled, coordinator.EffectivePolicy);

        var (armedDecision, _, _) = PolicyResolver.Resolve(
            config.ToRenderPolicy(),
            new ManualOverride(),
            config.Automation,
            new ContextSnapshot(IsLoggedIn: true, AnyHookStarting: false),
            AutomationState.Empty,
            now);
        Assert.Equal(OverallStatus.Full, armedDecision.Status);

        // Timed restore still enters Paused even in manual-only mode.
        coordinator.RestoreAllTemporary(TimeSpan.FromMinutes(15), "test");
        Assert.Equal(OverallStatus.Paused, coordinator.CurrentDecision.Status);
        Assert.True(coordinator.GetManualOverrideSnapshot().IsTemporarilyRestored);

        // SetPreset(Full) when NOT paused clears overrides instead of storing Manual(true,true,true).
        coordinator.ResumeSaving("test");
        coordinator.SetManualArea(RenderArea.World3D, false, "test");
        coordinator.SetPreset(RenderPreset.Full, "test");
        Assert.NotEqual(OverallStatus.Paused, coordinator.CurrentDecision.Status);
        Assert.Equal(OverallStatus.Starting, coordinator.CurrentDecision.Status);
        Assert.False(coordinator.GetManualOverrideSnapshot().HasAnyOverride);
    }

    [Fact]
    public void RestoreAllTemporary_NullDuration_EntersPausedWhenAutomationOrSavedOff()
    {
        var now = T0;
        var config = new Configuration { Automation = new AutomationSettings { Enabled = true, AfkEnabled = true } };
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        coordinator.RestoreAllTemporary(null, "test");
        Assert.Equal(OverallStatus.Paused, coordinator.CurrentDecision.Status);
        Assert.True(coordinator.GetManualOverrideSnapshot().IsTemporarilyRestored);
    }

    [Fact]
    public void GetAutomationUiState_ReflectsDisabledAcPausedWaitingActiveAndDeferred()
    {
        var now = T0;
        var config = new Configuration();
        using var hooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, hooks, log, () => { }, () => now);
        coordinator.MarkLoggedIn(true, now);

        var disabled = coordinator.GetAutomationUiState(now);
        Assert.False(disabled.Enabled);
        Assert.False(disabled.BatteryOnlyAcPaused);

        // Battery-only on AC.
        coordinator.SetAutomationSettings(new AutomationSettings
        {
            Enabled = true,
            BatteryOnlyAuto = true,
            BatteryDelaySeconds = 3,
            BackgroundEnabled = true,
            AfkEnabled = true,
            RestoreOnCombat = true,
        });
        coordinator.UpdateContext(new ContextSnapshot(IsLoggedIn: true, IsOnBattery: false, IsWindowActive: false, IsAfk: true), now);
        var acPaused = coordinator.GetAutomationUiState(now);
        Assert.True(acPaused.Enabled);
        Assert.True(acPaused.BatteryOnlyAcPaused);
        Assert.Equal(3, acPaused.BackgroundDelaySeconds);

        // Waiting on battery background debounce.
        coordinator.UpdateContext(new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false), now);
        var waiting = coordinator.GetAutomationUiState(now.AddSeconds(2));
        Assert.Equal(PolicyReason.Background, waiting.WaitingTrigger);
        Assert.Equal(2, waiting.WaitElapsedSeconds);
        Assert.Equal(3, waiting.WaitTargetSeconds);

        // Deferred by zone change when trigger latches during BetweenAreas.
        coordinator.UpdateContext(new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false, IsBetweenAreas: true), now.AddSeconds(4));
        var deferred = coordinator.GetAutomationUiState(now.AddSeconds(4));
        Assert.True(deferred.DeferredByZoneChange);
        Assert.Null(deferred.ActiveSaveReason);

        // Active AutoSave after zone transition ends.
        coordinator.UpdateContext(new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false, IsBetweenAreas: false), now.AddSeconds(5));
        var saving = coordinator.GetAutomationUiState(now.AddSeconds(5));
        Assert.Equal(PolicyReason.Background, saving.ActiveSaveReason);
        Assert.False(saving.DeferredByZoneChange);

        // Active AutoRestore on combat.
        coordinator.UpdateContext(new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false, IsInCombat: true), now.AddSeconds(6));
        var restoring = coordinator.GetAutomationUiState(now.AddSeconds(6));
        Assert.Equal(PolicyReason.Combat, restoring.ActiveRestoreReason);
        Assert.Null(restoring.ActiveSaveReason);
    }

    [Fact]
    public void Configuration_UseCustomDarkTheme_DefaultsTrue()
    {
        var config = new Configuration();
        Assert.True(config.UseCustomDarkTheme);
    }

    [Fact]
    public void LoginLifecycleController_WithCoordinator_FeedsLoginAndLogout()
    {
        var source = new FakeLoginSource { IsLoggedIn = true };
        var lifecycleHooks = new NoOpRenderHookController();
        var config = new Configuration { World3DEnabled = false, AutoApplyAfterLogin = true };
        using var coordinatorHooks = new RenderHookController();
        var log = new PluginLogBuffer();
        using var coordinator = new RenderPolicyCoordinator(config, coordinatorHooks, log, () => { });
        using var lifecycle = new LoginLifecycleController(source, lifecycleHooks, config, CancellationToken.None, coordinator: coordinator);

        lifecycle.Start();
        Assert.Equal(1, lifecycleHooks.InstallCalls);
        Assert.False(coordinator.EffectivePolicy.World3DEnabled);

        source.RaiseLogout();
        Assert.Equal(1, lifecycleHooks.ResetCalls);
        Assert.True(coordinator.EffectivePolicy.World3DEnabled);
    }

    private sealed class NoOpRenderHookController : IRenderHookController
    {
        public int InstallCalls { get; private set; }
        public int ResetCalls { get; private set; }
        public void InstallIfNeeded() => this.InstallCalls++;
        public void SetPolicy(RenderPolicy policy) { }
        public void ResetObservation() => this.ResetCalls++;
        public bool RecoverQuarantined() => false;
    }

    private sealed class FakeLoginSource : ILoginLifecycleSource
    {
        public event Action? Login;
        public event Action<int, int>? Logout;
        public event Action<uint>? TerritoryChanged;
        public bool IsLoggedIn { get; set; }
        public void RaiseLogout() => this.Logout?.Invoke(0, 0);
        public void RaiseLogin() => this.Login?.Invoke();
        public void RaiseTerritory(uint id) => this.TerritoryChanged?.Invoke(id);
    }
}
