using System;

namespace WhereIsMyHead.Runtime;

// Pure 4-layer policy resolver. Precedence per area:
// Safety > Manual > AutoRestore > AutoSave > Saved.
internal static class PolicyResolver
{
    public static readonly TimeSpan DutyPopSafetyWindow = TimeSpan.FromSeconds(60);

    public static (PolicyDecision Decision, AutomationState NextState, string AutomationSummary) Resolve(
        RenderPolicy saved,
        ManualOverride manual,
        AutomationSettings rules,
        in ContextSnapshot context,
        in AutomationState previous,
        DateTime utcNow)
    {
        var (autoRestoreReason, autoRestoreDetail) = EvaluateAutoRestore(rules, in context);
        var (autoSaveReason, autoSaveDetail, nextState, summaryHint) =
            EvaluateAutoSave(rules, in context, in previous, utcNow);

        var game2D = ResolveArea(
            RenderArea.Game2DUi,
            saved,
            manual,
            in context,
            utcNow,
            autoRestoreReason,
            autoRestoreDetail,
            autoSaveReason: null,
            autoSaveDetail: string.Empty);

        var worldSpace = ResolveArea(
            RenderArea.WorldSpaceUi,
            saved,
            manual,
            in context,
            utcNow,
            autoRestoreReason,
            autoRestoreDetail,
            rules.SuppressWorldSpaceUi ? autoSaveReason : null,
            rules.SuppressWorldSpaceUi ? autoSaveDetail : string.Empty);

        var world3D = ResolveArea(
            RenderArea.World3D,
            saved,
            manual,
            in context,
            utcNow,
            autoRestoreReason,
            autoRestoreDetail,
            autoSaveReason,
            autoSaveDetail);

        // Only treat AutoSave as already active when it actually suppressed at least one area in the final decision.
        // If AutoRestore, Manual, or Safety blocked it, ending that blocker during BetweenAreas must still defer OFF.
        var autoSaveActuallyApplied =
            (worldSpace.Source == PolicySource.AutoSave && !worldSpace.Enabled) ||
            (world3D.Source == PolicySource.AutoSave && !world3D.Enabled);
        nextState = nextState with { LastAutoSaveActive = autoSaveActuallyApplied };

        var isPaused = manual.IsRestoreActive(utcNow);
        var isAnySuppressed = !game2D.Enabled || !worldSpace.Enabled || !world3D.Enabled;
        var overall = ComputeOverallStatus(in context, isPaused, isAnySuppressed);
        var summary = BuildSummary(rules, manual, in context, utcNow, autoRestoreReason, autoSaveReason, summaryHint);

        var decision = new PolicyDecision(game2D, worldSpace, world3D, overall, summary);
        return (decision, nextState, summary);
    }

    private static AreaDecision ResolveArea(
        RenderArea area,
        RenderPolicy saved,
        ManualOverride manual,
        in ContextSnapshot context,
        DateTime utcNow,
        PolicyReason? autoRestoreReason,
        string autoRestoreDetail,
        PolicyReason? autoSaveReason,
        string autoSaveDetail)
    {
        // Layer 1: Safety (always forces ON, overrides manual OFF).
        if (!context.IsLoggedIn)
            return new(area, true, PolicySource.Safety, PolicyReason.LoggedOut, "Logged out");
        if (context.IsHookQuarantined(area))
            return new(area, true, PolicySource.Safety, PolicyReason.HookQuarantined, "Hook quarantined");
        if (IsDutyPopActive(context.DutyPopUtc, utcNow))
            return new(area, true, PolicySource.Safety, PolicyReason.DutyPop, "Duty pop");
        if (context.HasExternalRestoreLease)
            return new(area, true, PolicySource.Safety, PolicyReason.ExternalRestoreLease, "External lease");

        // Layer 2: Manual (temporary session restore/pause, or session per-area override).
        if (manual.IsRestoreActive(utcNow))
            return new(area, true, PolicySource.Manual, PolicyReason.TemporaryRestore, FormatRestoreDetail(manual.RestoreExpiresUtc, utcNow));
        if (manual.Get(area) is { } manualEnabled)
            return new(area, manualEnabled, PolicySource.Manual, PolicyReason.ManualOverride, "Session override");

        // Layer 3: AutoRestore (respects manual OFF because Layer 2 ran first).
        if (autoRestoreReason is { } restoreReason)
            return new(area, true, PolicySource.AutoRestore, restoreReason, autoRestoreDetail);

        // Layer 4: AutoSave (caller NEVER supplies autoSaveReason for Game2DUi).
        if (area != RenderArea.Game2DUi && autoSaveReason is { } saveReason)
            return new(area, false, PolicySource.AutoSave, saveReason, autoSaveDetail);

        // Layer 5: Saved (or AllEnabled when AutoApplyAfterLogin is disabled and not yet applied).
        if (!context.AutoApplyAfterLogin && !context.SavedAppliedThisLogin)
            return new(area, true, PolicySource.Saved, PolicyReason.AutoApplyDisabled, "Auto-apply disabled");

        return new(area, saved.IsEnabled(area), PolicySource.Saved, PolicyReason.SavedSetting, "Saved");
    }

    private static (PolicyReason? Reason, string Detail) EvaluateAutoRestore(
        AutomationSettings rules,
        in ContextSnapshot context)
    {
        if (!rules.Enabled || !context.IsLoggedIn)
            return (null, string.Empty);

        if (rules.RestoreOnCombat && context.IsInCombat)
            return (PolicyReason.Combat, "Combat");
        if (rules.RestoreOnDuty && context.IsInDuty)
            return (PolicyReason.Duty, "Duty");
        if (rules.RestoreOnCutscene && context.IsInCutscene)
            return (PolicyReason.Cutscene, "Cutscene");
        if (rules.RestoreOnGpose && context.IsInGpose)
            return (PolicyReason.Gpose, "GPose");
        if (rules.RestoreOnPortrait && context.IsInPortrait)
            return (PolicyReason.Portrait, "Portrait");

        return (null, string.Empty);
    }

    private static (PolicyReason? Reason, string Detail, AutomationState NextState, string Hint) EvaluateAutoSave(
        AutomationSettings rules,
        in ContextSnapshot context,
        in AutomationState previous,
        DateTime utcNow)
    {
        if (!rules.Enabled || !context.IsLoggedIn)
            return (null, string.Empty, AutomationState.Empty, rules.Enabled ? "logged out" : "automation off");

        if (rules.BatteryOnlyAuto && !context.IsOnBattery)
            return (null, string.Empty, AutomationState.Empty, "on AC power (battery-only mode)");

        // Update background debounce timer.
        DateTime? bgSince = null;
        var bgLatched = false;
        var bgCondition = rules.BackgroundEnabled &&
            (rules.MinimizedOnly ? context.IsWindowMinimized : (!context.IsWindowActive || context.IsWindowMinimized));
        var bgDelay = Math.Max(0, rules.BatteryOnlyAuto ? rules.BatteryDelaySeconds : rules.BackgroundDelaySeconds);
        var bgWaitingHint = string.Empty;
        if (bgCondition)
        {
            bgSince = previous.BackgroundSinceUtc ?? utcNow;
            var elapsed = utcNow - bgSince.Value;
            if (elapsed >= TimeSpan.FromSeconds(bgDelay))
                bgLatched = true;
            else
            {
                var modeLabel = context.IsWindowMinimized ? "minimized" : "background";
                var prefix = rules.BatteryOnlyAuto ? $"battery {modeLabel}" : modeLabel;
                bgWaitingHint = $"Waiting: {prefix} {(int)Math.Max(0, elapsed.TotalSeconds)}s / {bgDelay}s, no restore trigger active";
            }
        }

        // Update crafting debounce timer.
        DateTime? craftSince = null;
        var craftLatched = false;
        var craftDelay = Math.Max(0, rules.CraftingDelaySeconds);
        var craftWaitingHint = string.Empty;
        if (rules.CraftingEnabled && context.IsCrafting)
        {
            craftSince = previous.CraftingSinceUtc ?? utcNow;
            var elapsed = utcNow - craftSince.Value;
            if (elapsed >= TimeSpan.FromSeconds(craftDelay))
                craftLatched = true;
            else
                craftWaitingHint = $"Waiting: crafting {(int)Math.Max(0, elapsed.TotalSeconds)}s / {craftDelay}s, no restore trigger active";
        }

        PolicyReason? rawReason = null;
        var rawDetail = string.Empty;
        if (bgLatched)
        {
            rawReason = context.IsWindowMinimized ? PolicyReason.Minimized : PolicyReason.Background;
            rawDetail = rules.BatteryOnlyAuto
                ? $"Battery {(context.IsWindowMinimized ? "minimized" : "background")} ({bgDelay}s)"
                : $"{(context.IsWindowMinimized ? "Minimized" : "Background")} ({bgDelay}s)";
        }
        else if (rules.AfkEnabled && context.IsAfk)
        {
            rawReason = PolicyReason.Afk;
            rawDetail = "AFK";
        }
        else if (rules.IdleEnabled && (context.IsIdle || context.IdleSeconds >= Math.Max(0, rules.IdleDelaySeconds)))
        {
            rawReason = PolicyReason.Idle;
            rawDetail = $"Idle ({Math.Max(0, rules.IdleDelaySeconds)}s)";
        }
        else if (craftLatched)
        {
            rawReason = PolicyReason.Crafting;
            rawDetail = $"Crafting ({craftDelay}s)";
        }

        // Never start a NEW AutoSave OFF during BetweenAreas.
        if (rawReason is not null && context.IsBetweenAreas && !previous.LastAutoSaveActive)
        {
            var deferredState = new AutomationState(bgSince, craftSince, bgLatched, craftLatched, LastAutoSaveActive: false);
            return (null, string.Empty, deferredState, "Deferred during zone transition");
        }

        var nextState = new AutomationState(
            bgSince,
            craftSince,
            bgLatched,
            craftLatched,
            LastAutoSaveActive: rawReason is not null);
        var hint = !string.IsNullOrEmpty(bgWaitingHint)
            ? bgWaitingHint
            : !string.IsNullOrEmpty(craftWaitingHint)
                ? craftWaitingHint
                : "watching, no restore trigger active";
        return (rawReason, rawDetail, nextState, hint);
    }

    private static OverallStatus ComputeOverallStatus(
        in ContextSnapshot context,
        bool isPaused,
        bool isAnySuppressed)
    {
        if (context.AnyHookQuarantined)
            return OverallStatus.Attention;
        if (!context.IsLoggedIn)
            return OverallStatus.Full;
        if (isPaused)
            return OverallStatus.Paused;
        if (isAnySuppressed)
            return OverallStatus.Saving;
        if (context.AnyHookStarting)
            return OverallStatus.Starting;
        return OverallStatus.Full;
    }

    private static string BuildSummary(
        AutomationSettings rules,
        ManualOverride manual,
        in ContextSnapshot context,
        DateTime utcNow,
        PolicyReason? autoRestoreReason,
        PolicyReason? autoSaveReason,
        string hint)
    {
        if (!context.IsLoggedIn)
            return "Logged out (all ON)";
        if (context.AnyHookQuarantined)
            return "Attention: hook quarantined";
        if (IsDutyPopActive(context.DutyPopUtc, utcNow))
            return "Safety restore: Duty pop";
        if (context.HasExternalRestoreLease)
            return "Safety restore: External lease";
        if (manual.IsRestoreActive(utcNow))
            return FormatRestoreDetail(manual.RestoreExpiresUtc, utcNow);
        if (autoRestoreReason is { } restore)
            return $"{FormatRestoreLabel(restore)} restore active";
        if (autoSaveReason is { } save)
            return $"{FormatSaveLabel(save)} active";
        return rules.Enabled ? hint : "automation off";
    }

    private static string FormatRestoreLabel(PolicyReason reason) => reason switch
    {
        PolicyReason.Combat => "combat",
        PolicyReason.Duty => "duty",
        PolicyReason.Cutscene => "cutscene",
        PolicyReason.Gpose => "GPose",
        PolicyReason.Portrait => "portrait",
        _ => reason.ToString().ToLowerInvariant(),
    };

    private static string FormatSaveLabel(PolicyReason reason) => reason switch
    {
        PolicyReason.Background => "background",
        PolicyReason.Minimized => "minimized",
        PolicyReason.Afk => "AFK",
        PolicyReason.Idle => "idle",
        PolicyReason.Crafting => "crafting",
        _ => reason.ToString().ToLowerInvariant(),
    };

    private static string FormatRestoreDetail(DateTime? expiresUtc, DateTime utcNow)
    {
        if (expiresUtc is null)
            return "Paused (manual restore)";

        var remaining = expiresUtc.Value - utcNow;
        if (remaining <= TimeSpan.Zero)
            return "Paused (manual restore)";
        if (remaining >= TimeSpan.FromMinutes(1))
            return $"Paused ({Math.Ceiling(remaining.TotalMinutes):0}m left)";
        return $"Paused ({Math.Ceiling(remaining.TotalSeconds):0}s left)";
    }

    private static bool IsDutyPopActive(DateTime? dutyPopUtc, DateTime utcNow) =>
        dutyPopUtc is { } pop && utcNow >= pop && utcNow - pop < DutyPopSafetyWindow;

    public static AutomationUiState BuildAutomationUiState(
        AutomationSettings rules,
        in ContextSnapshot context,
        in AutomationState state,
        in PolicyDecision decision,
        DateTime utcNow)
    {
        var enabled = rules.Enabled;
        var batteryOnlyAcPaused = enabled && context.IsLoggedIn && rules.BatteryOnlyAuto && !context.IsOnBattery;
        var bgDelay = Math.Max(0, rules.BatteryOnlyAuto ? rules.BatteryDelaySeconds : rules.BackgroundDelaySeconds);

        PolicyReason? activeRestore =
            decision.World3D.Source == PolicySource.AutoRestore ? decision.World3D.Reason :
            decision.WorldSpaceUi.Source == PolicySource.AutoRestore ? decision.WorldSpaceUi.Reason :
            decision.Game2DUi.Source == PolicySource.AutoRestore ? decision.Game2DUi.Reason :
            null;

        PolicyReason? activeSave =
            decision.World3D.Source == PolicySource.AutoSave && !decision.World3D.Enabled ? decision.World3D.Reason :
            decision.WorldSpaceUi.Source == PolicySource.AutoSave && !decision.WorldSpaceUi.Enabled ? decision.WorldSpaceUi.Reason :
            null;

        var rawTriggerActive =
            state.BackgroundLatched ||
            (rules.AfkEnabled && context.IsAfk) ||
            (rules.IdleEnabled && (context.IsIdle || context.IdleSeconds >= Math.Max(0, rules.IdleDelaySeconds))) ||
            state.CraftingLatched;
        var deferredByZoneChange =
            enabled &&
            context.IsLoggedIn &&
            !batteryOnlyAcPaused &&
            activeRestore is null &&
            activeSave is null &&
            context.IsBetweenAreas &&
            !state.LastAutoSaveActive &&
            rawTriggerActive;

        PolicyReason? waitingTrigger = null;
        var waitElapsed = 0;
        var waitTarget = 0;
        if (enabled && context.IsLoggedIn && !batteryOnlyAcPaused && activeRestore is null && activeSave is null && !deferredByZoneChange)
        {
            if (rules.BackgroundEnabled && state.BackgroundSinceUtc is { } bgSince && !state.BackgroundLatched)
            {
                waitingTrigger = context.IsWindowMinimized ? PolicyReason.Minimized : PolicyReason.Background;
                waitTarget = bgDelay;
                waitElapsed = (int)Math.Clamp((utcNow - bgSince).TotalSeconds, 0, waitTarget);
            }
            else if (rules.CraftingEnabled && state.CraftingSinceUtc is { } craftSince && !state.CraftingLatched)
            {
                waitingTrigger = PolicyReason.Crafting;
                waitTarget = Math.Max(0, rules.CraftingDelaySeconds);
                waitElapsed = (int)Math.Clamp((utcNow - craftSince).TotalSeconds, 0, waitTarget);
            }
        }

        return new AutomationUiState(
            Enabled: enabled,
            BatteryOnlyAcPaused: batteryOnlyAcPaused,
            DeferredByZoneChange: deferredByZoneChange,
            ActiveRestoreReason: activeRestore,
            ActiveSaveReason: activeSave,
            WaitingTrigger: waitingTrigger,
            WaitElapsedSeconds: waitElapsed,
            WaitTargetSeconds: waitTarget,
            BackgroundEnabled: rules.BackgroundEnabled,
            BackgroundDelaySeconds: bgDelay,
            MinimizedOnly: rules.MinimizedOnly,
            AfkEnabled: rules.AfkEnabled,
            IdleEnabled: rules.IdleEnabled,
            CraftingEnabled: rules.CraftingEnabled,
            SuppressWorldSpaceUi: rules.SuppressWorldSpaceUi);
    }
}
