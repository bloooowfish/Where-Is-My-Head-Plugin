using System;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PolicyResolverTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Safety_LoggedOut_ForcesAllOn_OverManualOff()
    {
        var manual = new ManualOverride { Game2DUiOverride = false, WorldSpaceUiOverride = false, World3DOverride = false };
        var ctx = new ContextSnapshot(IsLoggedIn: false);

        var (decision, _, _) = PolicyResolver.Resolve(new(false, false, false), manual, new(), in ctx, AutomationState.Empty, T0);

        Assert.Equal(RenderPolicy.AllEnabled, decision.EffectivePolicy);
        Assert.All(new[] { decision.Game2DUi, decision.WorldSpaceUi, decision.World3D }, d =>
        {
            Assert.True(d.Enabled);
            Assert.Equal(PolicySource.Safety, d.Source);
            Assert.Equal(PolicyReason.LoggedOut, d.Reason);
        });
        Assert.Equal(OverallStatus.Full, decision.Status);
    }

    [Fact]
    public void Safety_HookQuarantined_ForcesOnlyThatAreaOn_AndSetsAttention()
    {
        var manual = new ManualOverride { World3DOverride = false, WorldSpaceUiOverride = false };
        var ctx = new ContextSnapshot(IsLoggedIn: true, World3DHookQuarantined: true);

        var (decision, _, _) = PolicyResolver.Resolve(new(true, false, false), manual, new(), in ctx, AutomationState.Empty, T0);

        Assert.True(decision.World3D.Enabled);
        Assert.Equal(PolicySource.Safety, decision.World3D.Source);
        Assert.Equal(PolicyReason.HookQuarantined, decision.World3D.Reason);
        Assert.False(decision.WorldSpaceUi.Enabled);
        Assert.Equal(PolicySource.Manual, decision.WorldSpaceUi.Source);
        Assert.Equal(OverallStatus.Attention, decision.Status);
    }

    [Fact]
    public void Safety_DutyPopWithin60Seconds_OverridesManualOff_ThenExpires()
    {
        var manual = new ManualOverride { World3DOverride = false };
        var ctx = new ContextSnapshot(IsLoggedIn: true, DutyPopUtc: T0);

        var (active, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, manual, new(), in ctx, AutomationState.Empty, T0.AddSeconds(59));
        var (expired, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, manual, new(), in ctx, AutomationState.Empty, T0.AddSeconds(60));

        Assert.True(active.World3D.Enabled);
        Assert.Equal(PolicySource.Safety, active.World3D.Source);
        Assert.Equal(PolicyReason.DutyPop, active.World3D.Reason);
        Assert.False(expired.World3D.Enabled);
        Assert.Equal(PolicySource.Manual, expired.World3D.Source);
    }

    [Fact]
    public void Safety_ExternalRestoreLease_OverridesManualOff()
    {
        var manual = new ManualOverride { Game2DUiOverride = false, WorldSpaceUiOverride = false, World3DOverride = false };
        var ctx = new ContextSnapshot(IsLoggedIn: true, HasExternalRestoreLease: true);

        var (decision, _, _) = PolicyResolver.Resolve(new(false, false, false), manual, new(), in ctx, AutomationState.Empty, T0);

        Assert.Equal(RenderPolicy.AllEnabled, decision.EffectivePolicy);
        Assert.Equal(PolicySource.Safety, decision.World3D.Source);
        Assert.Equal(PolicyReason.ExternalRestoreLease, decision.World3D.Reason);
    }

    [Fact]
    public void Manual_TemporaryRestore_OverridesSavedAndAutoSave_AndSetsPaused()
    {
        var manual = new ManualOverride();
        manual.StartTemporaryRestore(T0, TimeSpan.FromMinutes(5));
        var rules = new AutomationSettings { Enabled = true, AfkEnabled = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsAfk: true);

        var (active, _, _) = PolicyResolver.Resolve(new(false, false, false), manual, rules, in ctx, AutomationState.Empty, T0.AddMinutes(4));
        var (afterExpiry, _, _) = PolicyResolver.Resolve(new(false, false, false), manual, rules, in ctx, AutomationState.Empty, T0.AddMinutes(5));

        Assert.Equal(RenderPolicy.AllEnabled, active.EffectivePolicy);
        Assert.Equal(PolicySource.Manual, active.World3D.Source);
        Assert.Equal(PolicyReason.TemporaryRestore, active.World3D.Reason);
        Assert.Equal(OverallStatus.Paused, active.Status);

        Assert.False(afterExpiry.World3D.Enabled);
        Assert.Equal(PolicySource.AutoSave, afterExpiry.World3D.Source);
        Assert.Equal(OverallStatus.Saving, afterExpiry.Status);
    }

    [Fact]
    public void Manual_Off_BeatsAutoRestore()
    {
        var manual = new ManualOverride { World3DOverride = false };
        var rules = new AutomationSettings { Enabled = true, RestoreOnCombat = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsInCombat: true);

        var (decision, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, manual, rules, in ctx, AutomationState.Empty, T0);

        Assert.False(decision.World3D.Enabled);
        Assert.Equal(PolicySource.Manual, decision.World3D.Source);
        Assert.True(decision.WorldSpaceUi.Enabled);
        Assert.Equal(PolicySource.AutoRestore, decision.WorldSpaceUi.Source);
        Assert.Equal(PolicyReason.Combat, decision.WorldSpaceUi.Reason);
    }

    [Theory]
    [InlineData("combat", "Combat")]
    [InlineData("duty", "Duty")]
    [InlineData("cutscene", "Cutscene")]
    [InlineData("gpose", "Gpose")]
    [InlineData("portrait", "Portrait")]
    public void AutoRestore_RestoresSavedOff_WhenAutomationEnabled(string trigger, string expected)
    {
        var rules = new AutomationSettings { Enabled = true };
        var ctx = trigger switch
        {
            "combat" => new ContextSnapshot(IsLoggedIn: true, IsInCombat: true),
            "duty" => new ContextSnapshot(IsLoggedIn: true, IsInDuty: true),
            "cutscene" => new ContextSnapshot(IsLoggedIn: true, IsInCutscene: true),
            "gpose" => new ContextSnapshot(IsLoggedIn: true, IsInGpose: true),
            _ => new ContextSnapshot(IsLoggedIn: true, IsInPortrait: true),
        };

        var (decision, _, _) = PolicyResolver.Resolve(new(true, false, false), new(), rules, in ctx, AutomationState.Empty, T0);

        Assert.True(decision.World3D.Enabled);
        Assert.Equal(PolicySource.AutoRestore, decision.World3D.Source);
        Assert.Equal(expected, decision.World3D.Reason.ToString());
    }

    [Fact]
    public void AutoRestore_DisabledWhenAutomationOff()
    {
        var rules = new AutomationSettings { Enabled = false, RestoreOnCombat = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsInCombat: true);

        var (decision, _, _) = PolicyResolver.Resolve(new(true, true, false), new(), rules, in ctx, AutomationState.Empty, T0);

        Assert.False(decision.World3D.Enabled);
        Assert.Equal(PolicySource.Saved, decision.World3D.Source);
    }

    [Fact]
    public void AutoSave_BackgroundDebounce_AndNeverSuppressesGame2D()
    {
        var rules = new AutomationSettings
        {
            Enabled = true,
            BackgroundEnabled = true,
            BackgroundDelaySeconds = 10,
            SuppressWorldSpaceUi = true,
        };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsWindowActive: false);

        var (waiting, state1, summary1) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, AutomationState.Empty, T0);
        var (stillWaiting, state2, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, in state1, T0.AddSeconds(9));
        var (saving, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, in state2, T0.AddSeconds(10));

        Assert.True(waiting.World3D.Enabled);
        Assert.Contains("Waiting", summary1);
        Assert.True(stillWaiting.World3D.Enabled);

        Assert.False(saving.World3D.Enabled);
        Assert.Equal(PolicySource.AutoSave, saving.World3D.Source);
        Assert.Equal(PolicyReason.Background, saving.World3D.Reason);
        Assert.False(saving.WorldSpaceUi.Enabled);
        Assert.Equal(PolicySource.AutoSave, saving.WorldSpaceUi.Source);
        // Hard invariant: AutoSave NEVER suppresses Game 2D UI.
        Assert.True(saving.Game2DUi.Enabled);
        Assert.Equal(PolicySource.Saved, saving.Game2DUi.Source);
        Assert.Equal(OverallStatus.Saving, saving.Status);
    }

    [Fact]
    public void AutoSave_DefaultTargets3DOnly_NotWorldSpaceUi()
    {
        var rules = new AutomationSettings { Enabled = true, AfkEnabled = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsAfk: true);

        var (decision, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, AutomationState.Empty, T0);

        Assert.False(decision.World3D.Enabled);
        Assert.True(decision.WorldSpaceUi.Enabled);
        Assert.True(decision.Game2DUi.Enabled);
    }

    [Fact]
    public void AutoSave_MinimizedOnly_IgnoresUnfocusedWindow()
    {
        var rules = new AutomationSettings { Enabled = true, BackgroundEnabled = true, MinimizedOnly = true, BackgroundDelaySeconds = 0, AfkEnabled = false };
        var unfocused = new ContextSnapshot(IsLoggedIn: true, IsWindowActive: false, IsWindowMinimized: false);
        var minimized = new ContextSnapshot(IsLoggedIn: true, IsWindowActive: false, IsWindowMinimized: true);

        var (d1, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in unfocused, AutomationState.Empty, T0);
        var (d2, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in minimized, AutomationState.Empty, T0);

        Assert.True(d1.World3D.Enabled);
        Assert.False(d2.World3D.Enabled);
        Assert.Equal(PolicyReason.Minimized, d2.World3D.Reason);
    }

    [Fact]
    public void AutoSave_CraftingDebounce_AndIdle_AndBatteryOnly()
    {
        var craftRules = new AutomationSettings { Enabled = true, CraftingEnabled = true, CraftingDelaySeconds = 5, AfkEnabled = false, BackgroundEnabled = false };
        var craftCtx = new ContextSnapshot(IsLoggedIn: true, IsCrafting: true);
        var (w, s1, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), craftRules, in craftCtx, AutomationState.Empty, T0);
        var (c, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), craftRules, in craftCtx, in s1, T0.AddSeconds(5));
        Assert.True(w.World3D.Enabled);
        Assert.False(c.World3D.Enabled);
        Assert.Equal(PolicyReason.Crafting, c.World3D.Reason);

        var idleRules = new AutomationSettings { Enabled = true, IdleEnabled = true, IdleDelaySeconds = 120, AfkEnabled = false, BackgroundEnabled = false };
        var idleCtx = new ContextSnapshot(IsLoggedIn: true, IdleSeconds: 120);
        var (idle, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), idleRules, in idleCtx, AutomationState.Empty, T0);
        Assert.False(idle.World3D.Enabled);
        Assert.Equal(PolicyReason.Idle, idle.World3D.Reason);

        var batRules = new AutomationSettings { Enabled = true, BatteryOnlyAuto = true, BatteryDelaySeconds = 3, BackgroundEnabled = true, AfkEnabled = true };
        var acCtx = new ContextSnapshot(IsLoggedIn: true, IsOnBattery: false, IsAfk: true, IsWindowActive: false);
        var batCtx = new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false);
        var (ac, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), batRules, in acCtx, AutomationState.Empty, T0);
        var (bw, bs, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), batRules, in batCtx, AutomationState.Empty, T0);
        var (ba, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), batRules, in batCtx, in bs, T0.AddSeconds(3));
        Assert.True(ac.World3D.Enabled);
        Assert.True(bw.World3D.Enabled);
        Assert.False(ba.World3D.Enabled);
    }

    [Fact]
    public void AutoSave_BetweenAreas_DefersNewOff_ButKeepsAlreadyActiveOff()
    {
        var rules = new AutomationSettings { Enabled = true, AfkEnabled = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsAfk: true, IsBetweenAreas: true);

        var (deferred, deferredState, summary) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, AutomationState.Empty, T0);
        Assert.True(deferred.World3D.Enabled);
        Assert.False(deferredState.LastAutoSaveActive);
        Assert.Contains("Deferred", summary);

        var alreadyActive = new AutomationState(LastAutoSaveActive: true);
        var (kept, keptState, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in ctx, in alreadyActive, T0);
        Assert.False(kept.World3D.Enabled);
        Assert.True(keptState.LastAutoSaveActive);
    }

    [Fact]
    public void AutoSave_BetweenAreas_DefersWhenBlockerEndsDuringTransition()
    {
        var rules = new AutomationSettings { Enabled = true, AfkEnabled = true, RestoreOnCombat = true };
        var inCombat = new ContextSnapshot(IsLoggedIn: true, IsAfk: true, IsInCombat: true, IsBetweenAreas: false);

        var (combatDecision, combatState, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in inCombat, AutomationState.Empty, T0);
        Assert.True(combatDecision.World3D.Enabled);
        Assert.Equal(PolicySource.AutoRestore, combatDecision.World3D.Source);
        Assert.False(combatState.LastAutoSaveActive);

        // Combat ends while transitioning zones: AutoSave must still defer new OFF until BetweenAreas clears.
        var afterCombatInTransition = new ContextSnapshot(IsLoggedIn: true, IsAfk: true, IsInCombat: false, IsBetweenAreas: true);
        var (deferred, deferredState, summary) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in afterCombatInTransition, in combatState, T0.AddSeconds(1));
        Assert.True(deferred.World3D.Enabled);
        Assert.False(deferredState.LastAutoSaveActive);
        Assert.Contains("Deferred", summary);

        // Same for temporary manual restore ending during BetweenAreas.
        var manual = new ManualOverride();
        manual.StartTemporaryRestore(T0, TimeSpan.FromSeconds(5));
        var (pausedDecision, pausedState, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, manual, rules, in afterCombatInTransition, AutomationState.Empty, T0.AddSeconds(1));
        Assert.True(pausedDecision.World3D.Enabled);
        Assert.False(pausedState.LastAutoSaveActive);

        var (afterPauseInTransition, _, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, manual, rules, in afterCombatInTransition, in pausedState, T0.AddSeconds(5));
        Assert.True(afterPauseInTransition.World3D.Enabled);

        // Once BetweenAreas clears, AutoSave engages cleanly.
        var transitioned = afterCombatInTransition with { IsBetweenAreas = false };
        var (saved, savedState, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in transitioned, in deferredState, T0.AddSeconds(6));
        Assert.False(saved.World3D.Enabled);
        Assert.True(savedState.LastAutoSaveActive);
    }

    [Fact]
    public void Saved_RespectsAutoApplyAfterLoginDisabled()
    {
        var ctx = new ContextSnapshot(IsLoggedIn: true, AutoApplyAfterLogin: false, SavedAppliedThisLogin: false);

        var (decision, _, _) = PolicyResolver.Resolve(new(false, false, false), new(), new(), in ctx, AutomationState.Empty, T0);

        Assert.Equal(RenderPolicy.AllEnabled, decision.EffectivePolicy);
        Assert.Equal(PolicySource.Saved, decision.World3D.Source);
        Assert.Equal(PolicyReason.AutoApplyDisabled, decision.World3D.Reason);
    }

    [Fact]
    public void OverallStatus_ReportsStarting_WhenHooksNotYetArmed()
    {
        var ctx = new ContextSnapshot(IsLoggedIn: true, AnyHookStarting: true);

        var (decision, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), new(), in ctx, AutomationState.Empty, T0);

        Assert.Equal(OverallStatus.Starting, decision.Status);
    }

    [Fact]
    public void AutoSave_RapidAltTabFlapping20Times_NeverTurnsOffBefore10Seconds()
    {
        var rules = new AutomationSettings { Enabled = true, BackgroundEnabled = true, BackgroundDelaySeconds = 10, AfkEnabled = false };
        var state = AutomationState.Empty;
        var now = T0;

        for (var i = 0; i < 20; i++)
        {
            var inactive = new ContextSnapshot(IsLoggedIn: true, IsWindowActive: false);
            var (dInactive, nextState, summary) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in inactive, in state, now);
            Assert.True(dInactive.World3D.Enabled);
            Assert.Contains("background", summary);
            state = nextState;

            now = now.AddSeconds(1);
            var active = new ContextSnapshot(IsLoggedIn: true, IsWindowActive: true);
            var (dActive, resetState, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), rules, in active, in state, now);
            Assert.True(dActive.World3D.Enabled);
            Assert.Null(resetState.BackgroundSinceUtc);
            state = resetState;
            now = now.AddSeconds(1);
        }
    }

    [Fact]
    public void AutoSave_AfkTargets3DOnlyByDefault_AndWorldSpaceWhenEnabled_NeverGame2D()
    {
        var defaultRules = new AutomationSettings { Enabled = true, AfkEnabled = true, SuppressWorldSpaceUi = false };
        var wsRules = new AutomationSettings { Enabled = true, AfkEnabled = true, SuppressWorldSpaceUi = true };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsAfk: true);

        var (d1, _, s1) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), defaultRules, in ctx, AutomationState.Empty, T0);
        Assert.False(d1.World3D.Enabled);
        Assert.True(d1.WorldSpaceUi.Enabled);
        Assert.True(d1.Game2DUi.Enabled);
        Assert.Equal("AFK active", s1);

        var (d2, _, _) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), wsRules, in ctx, AutomationState.Empty, T0);
        Assert.False(d2.World3D.Enabled);
        Assert.False(d2.WorldSpaceUi.Enabled);
        Assert.True(d2.Game2DUi.Enabled);
    }

    [Fact]
    public void AutoSave_CraftingAndIdleDisabledByDefault_AndSummaryStrings()
    {
        var defaultRules = new AutomationSettings { Enabled = true, BackgroundEnabled = false, AfkEnabled = false };
        var ctx = new ContextSnapshot(IsLoggedIn: true, IsCrafting: true, IsIdle: true, IdleSeconds: 600);

        var (d, _, summary) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), defaultRules, in ctx, AutomationState.Empty, T0);
        Assert.Equal(RenderPolicy.AllEnabled, d.EffectivePolicy);
        Assert.Contains("watching", summary);

        var offRules = new AutomationSettings { Enabled = false };
        var (_, _, offSummary) = PolicyResolver.Resolve(RenderPolicy.AllEnabled, new(), offRules, in ctx, AutomationState.Empty, T0);
        Assert.Equal("automation off", offSummary);
    }

    [Fact]
    public void AutoRestore_SummaryMatchesActiveTrigger_AndDutyPopOverridesAllManualOff()
    {
        var rules = new AutomationSettings { Enabled = true, RestoreOnCombat = true };
        var combatCtx = new ContextSnapshot(IsLoggedIn: true, IsInCombat: true);
        var (_, _, combatSummary) = PolicyResolver.Resolve(new(true, true, false), new(), rules, in combatCtx, AutomationState.Empty, T0);
        Assert.Equal("combat restore active", combatSummary);

        var allManualOff = new ManualOverride { Game2DUiOverride = false, WorldSpaceUiOverride = false, World3DOverride = false };
        var dutyPopCtx = new ContextSnapshot(IsLoggedIn: true, DutyPopUtc: T0);
        var (safetyDecision, _, _) = PolicyResolver.Resolve(new(false, false, false), allManualOff, rules, in dutyPopCtx, AutomationState.Empty, T0.AddSeconds(10));
        Assert.Equal(RenderPolicy.AllEnabled, safetyDecision.EffectivePolicy);
        Assert.All(new[] { safetyDecision.Game2DUi, safetyDecision.WorldSpaceUi, safetyDecision.World3D }, a =>
        {
            Assert.Equal(PolicySource.Safety, a.Source);
            Assert.Equal(PolicyReason.DutyPop, a.Reason);
        });
    }

    [Fact]
    public void AutoSave_BatteryOnlyMode_AcVsBatteryTransitionsAndShorterDelay()
    {
        var rules = new AutomationSettings
        {
            Enabled = true,
            BatteryOnlyAuto = true,
            BatteryDelaySeconds = 3,
            BackgroundEnabled = true,
            BackgroundDelaySeconds = 10,
            AfkEnabled = true,
        };

        // AC power: blocked even if inactive + AFK.
        var acCtx = new ContextSnapshot(IsLoggedIn: true, IsOnBattery: false, IsWindowActive: false, IsAfk: true);
        var (acDecision, acState, acSummary) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in acCtx, AutomationState.Empty, T0);
        Assert.Equal(RenderPolicy.AllEnabled, acDecision.EffectivePolicy);
        Assert.Null(acState.BackgroundSinceUtc);
        Assert.Contains("AC power", acSummary);

        // Switch to battery while inactive: uses BatteryDelaySeconds (3s), not BackgroundDelaySeconds (10s).
        var batCtx = new ContextSnapshot(IsLoggedIn: true, IsOnBattery: true, IsWindowActive: false);
        var (waitDecision, waitState, waitSummary) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in batCtx, in acState, T0.AddSeconds(1));
        Assert.True(waitDecision.World3D.Enabled);
        Assert.Contains("battery background", waitSummary);
        Assert.Contains("3s", waitSummary);

        var (stillWait, waitState2, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in batCtx, in waitState, T0.AddSeconds(3));
        Assert.True(stillWait.World3D.Enabled);

        var (savingDecision, savingState, _) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in batCtx, in waitState2, T0.AddSeconds(4));
        Assert.False(savingDecision.World3D.Enabled);
        Assert.Equal(PolicySource.AutoSave, savingDecision.World3D.Source);
        Assert.Equal(PolicyReason.Background, savingDecision.World3D.Reason);

        // Unplug -> plug back into AC: restores immediately and resets debounce state.
        var (backOnAc, backOnAcState, backOnAcSummary) = PolicyResolver.Resolve(
            RenderPolicy.AllEnabled, new(), rules, in acCtx, in savingState, T0.AddSeconds(5));
        Assert.True(backOnAc.World3D.Enabled);
        Assert.Null(backOnAcState.BackgroundSinceUtc);
        Assert.Contains("AC power", backOnAcSummary);
    }
}
