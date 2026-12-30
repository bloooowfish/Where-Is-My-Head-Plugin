using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;

namespace WhereIsMyHead.Ui;

internal enum ActivityLogCategory
{
    All = 0,
    Policy = 1,
    Auto = 2,
    Hook = 3,
    Lifecycle = 4,
    Gpu = 5,
}

internal static partial class DiagnosticPresentation
{
    [GeneratedRegex(@"^System\s+([0-9]+(?:\.[0-9]+)?)\s+W$", RegexOptions.CultureInvariant)]
    private static partial Regex SystemPowerRegex();

    [GeneratedRegex(@"^GPU board\s+([0-9]+(?:\.[0-9]+)?)\s+W\s*·\s*([0-9]+)\s*°C$", RegexOptions.CultureInvariant)]
    private static partial Regex GpuBoardTempRegex();

    [GeneratedRegex(@"^GPU board\s+([0-9]+(?:\.[0-9]+)?)\s+W$", RegexOptions.CultureInvariant)]
    private static partial Regex GpuBoardRegex();

    [GeneratedRegex(@"^GPU\s+([0-9]+)\s*°C$", RegexOptions.CultureInvariant)]
    private static partial Regex GpuTempRegex();
    public static string[] GetActivityCategoryLabels() =>
    [
        Loc.T("diag.cat_all"),
        Loc.T("diag.cat_policy"),
        Loc.T("diag.cat_auto"),
        Loc.T("diag.cat_hook"),
        Loc.T("diag.cat_lifecycle"),
        Loc.T("diag.cat_gpu"),
    ];

    public static string OnOff(bool enabled) => enabled ? "ON" : "OFF";

    public static string OnOffLocalized(bool enabled) => enabled ? Loc.T("common.on") : Loc.T("common.off");

    public static string AreaLabel(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => Loc.T("layer.game2d"),
        RenderArea.WorldSpaceUi => Loc.T("layer.worldspace"),
        RenderArea.World3D => Loc.T("layer.world3d"),
        _ => area.ToString(),
    };

    public static string AreaSubtitle(RenderArea area) => area switch
    {
        RenderArea.World3D => Loc.T("layer.world3d_sub"),
        RenderArea.WorldSpaceUi => Loc.T("layer.worldspace_sub"),
        RenderArea.Game2DUi => Loc.T("layer.game2d_sub"),
        _ => string.Empty,
    };

    public static string PresetLabel(RenderPreset preset) => preset switch
    {
        RenderPreset.Full => Loc.T("preset.full"),
        RenderPreset.Eco3D => Loc.T("preset.eco3d"),
        RenderPreset.UiOnly => Loc.T("preset.uionly"),
        RenderPreset.Blackout => Loc.T("preset.blackout"),
        RenderPreset.Custom => Loc.T("preset.custom"),
        _ => RenderPolicy.PresetLabel(preset),
    };

    public static bool RuntimeEnabled(HookDiagnosticsSnapshot diagnostics) =>
        diagnostics.Status.PolicyState == PolicyState.Enabled;

    public static bool PolicyMismatch(bool requested, HookDiagnosticsSnapshot diagnostics) =>
        requested != RuntimeEnabled(diagnostics);

    public static bool HasCurrentFailure(HookDiagnosticsSnapshot diagnostics) =>
        diagnostics.Status.InstallState is InstallState.Ambiguous or InstallState.ValidationFailed or
            InstallState.Quarantined or InstallState.HookFailed ||
        diagnostics.Status.DiagnosticCode != DiagnosticCode.None;

    public static string? Warning(bool requested, HookDiagnosticsSnapshot diagnostics)
    {
        var mismatch = PolicyMismatch(requested, diagnostics)
            ? $"Requested {OnOff(requested)}, runtime {OnOff(RuntimeEnabled(diagnostics))}."
            : null;
        if (!HasCurrentFailure(diagnostics))
            return mismatch;

        const string failure = "Hook unavailable; rendering control is not active. Open Diagnostics for details.";
        return mismatch is null ? failure : $"{mismatch} {failure}";
    }

    public static string Stage(HookDiagnosticsSnapshot diagnostics)
    {
        if (HasCurrentFailure(diagnostics))
            return "Unavailable; see error details";
        if (diagnostics.Status.InstallState == InstallState.NotScanned)
            return "Not installed";
        // 설치 상태만으로 실제 게임 함수가 호출되었다고 표시하지 않는다.
        if (diagnostics.CallCount == 0)
            return "Installed; no calls yet";
        if (diagnostics.Status.InstallState == InstallState.Resolved && diagnostics.ObservationTarget > 0)
            return $"Observing {diagnostics.ObservationCount:N0}/{diagnostics.ObservationTarget:N0} calls";
        return "Installed; calls observed";
    }

    public static string StageBadge(HookDiagnosticsSnapshot diagnostics)
    {
        if (HasCurrentFailure(diagnostics))
            return diagnostics.Status.InstallState.ToString();
        if (diagnostics.Status.InstallState == InstallState.NotScanned)
            return "Not installed";
        if (diagnostics.CallCount == 0)
            return "Waiting";
        if (diagnostics.Status.InstallState == InstallState.Resolved && diagnostics.ObservationTarget > 0)
            return $"{diagnostics.ObservationCount:N0}/{diagnostics.ObservationTarget:N0}";
        return "Active";
    }

    public static string OverallStatusLabel(OverallStatus status) => status switch
    {
        OverallStatus.Full => Loc.T("status.full"),
        OverallStatus.Starting => Loc.T("status.starting"),
        OverallStatus.Saving => Loc.T("status.saving"),
        OverallStatus.Paused => Loc.T("status.paused"),
        OverallStatus.Attention => Loc.T("status.attention"),
        _ => status.ToString(),
    };

    public static string ReasonShort(PolicyReason reason) => reason switch
    {
        PolicyReason.SavedSetting => "saved",
        PolicyReason.AutoApplyDisabled => "not applied",
        PolicyReason.LoggedOut => "logged out",
        PolicyReason.HookQuarantined => "hook issue",
        PolicyReason.DutyPop => "duty ready",
        PolicyReason.ExternalRestoreLease => "external",
        PolicyReason.TemporaryRestore => "paused",
        PolicyReason.ManualOverride => "manual",
        PolicyReason.Combat => "combat",
        PolicyReason.Duty => "duty",
        PolicyReason.Cutscene => "cutscene",
        PolicyReason.Gpose => "GPose",
        PolicyReason.Portrait => "portrait",
        PolicyReason.Background => "background",
        PolicyReason.Minimized => "minimized",
        PolicyReason.Afk => "AFK",
        PolicyReason.Idle => "idle",
        PolicyReason.Crafting => "crafting",
        PolicyReason.Battery => "battery",
        PolicyReason.BetweenAreasDeferred => "zone change",
        _ => reason.ToString(),
    };

    public static string LocalizedReasonShort(PolicyReason reason) => reason switch
    {
        PolicyReason.SavedSetting => Loc.T("reason.saved"),
        PolicyReason.AutoApplyDisabled => Loc.T("reason.not_applied"),
        PolicyReason.LoggedOut => Loc.T("reason.logged_out"),
        PolicyReason.HookQuarantined => Loc.T("reason.hook_issue"),
        PolicyReason.DutyPop => Loc.T("reason.duty_ready"),
        PolicyReason.ExternalRestoreLease => Loc.T("reason.external"),
        PolicyReason.TemporaryRestore => Loc.T("reason.paused"),
        PolicyReason.ManualOverride => Loc.T("reason.manual"),
        PolicyReason.Combat => Loc.T("reason.combat"),
        PolicyReason.Duty => Loc.T("reason.duty"),
        PolicyReason.Cutscene => Loc.T("reason.cutscene"),
        PolicyReason.Gpose => Loc.T("reason.gpose"),
        PolicyReason.Portrait => Loc.T("reason.portrait"),
        PolicyReason.Background => Loc.T("reason.background"),
        PolicyReason.Minimized => Loc.T("reason.minimized"),
        PolicyReason.Afk => Loc.T("reason.afk"),
        PolicyReason.Idle => Loc.T("reason.idle"),
        PolicyReason.Crafting => Loc.T("reason.crafting"),
        PolicyReason.Battery => Loc.T("reason.battery"),
        PolicyReason.BetweenAreasDeferred => Loc.T("reason.zone_change"),
        _ => reason.ToString(),
    };

    public static string SourceTag(AreaDecision decision) => decision.Source switch
    {
        PolicySource.Saved => decision.Reason == PolicyReason.AutoApplyDisabled ? "not applied" : "preset",
        PolicySource.Manual => decision.Reason == PolicyReason.TemporaryRestore ? "manual: pause" : "manual",
        PolicySource.AutoSave => $"auto: {ReasonShort(decision.Reason)}",
        PolicySource.AutoRestore => $"auto: {ReasonShort(decision.Reason)}",
        PolicySource.Safety => $"safety: {ReasonShort(decision.Reason)}",
        _ => decision.Source.ToString(),
    };

    // MainWindow layer row pill: shown ONLY for active Automatic / Safety / Hook-fault overrides.
    // Returns null for normal Saved / Manual states to keep the main panel calm and uncluttered.
    public static string? LocalizedSourcePill(AreaDecision decision) => decision.Source switch
    {
        PolicySource.AutoSave => Loc.T("pill.auto"),
        PolicySource.AutoRestore => Loc.Tf("pill.auto_restore", LocalizedReasonShort(decision.Reason)),
        PolicySource.Safety when decision.Reason == PolicyReason.HookQuarantined => Loc.T("pill.hook_fault"),
        PolicySource.Safety when decision.Reason == PolicyReason.DutyPop => Loc.T("pill.duty_ready"),
        PolicySource.Safety when decision.Reason == PolicyReason.ExternalRestoreLease => Loc.T("pill.external"),
        _ => null,
    };

    public static string LocalizedStatusHeadline(in PolicyDecision decision, in AutomationUiState autoState)
    {
        if (decision.Status == OverallStatus.Attention)
            return Loc.T("headline.attention");

        if (decision.Status == OverallStatus.Starting)
            return Loc.T("headline.starting");

        if (decision.Status == OverallStatus.Paused)
            return Loc.T("headline.paused");

        if (decision.Game2DUi.Source == PolicySource.Safety && decision.Game2DUi.Reason == PolicyReason.DutyPop)
            return Loc.T("headline.duty_ready");

        if (autoState.ActiveRestoreReason is { } restoreReason)
            return Loc.Tf("headline.auto_restore", LocalizedReasonShort(restoreReason));

        if (!decision.IsAnySuppressed)
            return Loc.T("headline.all_on");

        var preset = decision.EffectivePolicy.MatchPreset();
        return preset switch
        {
            RenderPreset.Eco3D => Loc.T("headline.saving_3doff"),
            RenderPreset.UiOnly => Loc.T("headline.saving_uionly"),
            RenderPreset.Blackout => Loc.T("headline.saving_blackout"),
            _ => Loc.T("headline.saving_custom"),
        };
    }

    public static string FormatAutomationStatus(in AutomationUiState state)
    {
        if (!state.Enabled)
            return Loc.T("auto_status.off");

        if (state.ActiveRestoreReason is { } restoreReason)
            return Loc.Tf("auto_status.restore_active", LocalizedReasonShort(restoreReason));

        if (state.DeferredByZoneChange)
            return Loc.T("auto_status.deferred_zone");

        if (state.ActiveSaveReason is { } saveReason)
            return Loc.Tf("auto_status.save_active", LocalizedReasonShort(saveReason));

        if (state.BatteryOnlyAcPaused)
            return Loc.T("auto_status.ac_paused");

        if (state.WaitingTrigger is { } waiting && state.WaitTargetSeconds > 0)
            return Loc.Tf("auto_status.waiting", LocalizedReasonShort(waiting), state.WaitElapsedSeconds, state.WaitTargetSeconds);

        var watchers = new List<string>(4);
        if (state.BackgroundEnabled)
        {
            watchers.Add(state.MinimizedOnly
                ? Loc.Tf("auto_status.watch_min", state.BackgroundDelaySeconds)
                : Loc.Tf("auto_status.watch_bg", state.BackgroundDelaySeconds));
        }

        if (state.AfkEnabled)
            watchers.Add(Loc.T("reason.afk"));
        if (state.IdleEnabled)
            watchers.Add(Loc.T("reason.idle"));
        if (state.CraftingEnabled)
            watchers.Add(Loc.T("reason.crafting"));

        if (watchers.Count == 0)
            return Loc.T("auto_status.watching_generic");

        return Loc.Tf("auto_status.watching", string.Join(" · ", watchers));
    }

    public static string FormatFpsAdviceSummary(in GameFpsAdvice advice)
    {
        if (advice.ChillFramesLoaded)
            return Loc.T("fps_advice.chillframes_summary");

        if (advice.SettingsUnreadable)
            return Loc.T("fps_advice.unreadable");

        var count = (advice.FpsUncapped ? 1 : 0) +
                    (advice.InactiveCapOff ? 1 : 0) +
                    (advice.AfkCapOff ? 1 : 0);
        return count switch
        {
            0 => Loc.T("fps_advice.good"),
            1 => Loc.T("fps_advice.hint_one"),
            _ => Loc.Tf("fps_advice.hint_many", count),
        };
    }

    public static IReadOnlyList<string> FormatFpsAdviceRecommendations(in GameFpsAdvice advice)
    {
        if (advice.ChillFramesLoaded)
            return [Loc.T("fps_advice.chillframes_rec")];

        if (advice.SettingsUnreadable)
            return [];

        var list = new List<string>(3);
        if (advice.FpsUncapped)
            list.Add(Loc.T("fps_advice.rec_uncapped"));
        if (advice.InactiveCapOff)
            list.Add(Loc.T("fps_advice.rec_inactive"));
        if (advice.AfkCapOff)
            list.Add(Loc.T("fps_advice.rec_afk"));
        return list;
    }

    public static string FormatMeasurePhase(in EffectMeasureTickOutput tick)
    {
        var secs = (int)Math.Ceiling(Math.Max(0.0, tick.RemainingSeconds));
        return tick.Phase switch
        {
            EffectMeasurePhase.SamplingOn => Loc.Tf("measure.phase_on", secs),
            EffectMeasurePhase.Settling => Loc.Tf("measure.phase_settle", secs),
            EffectMeasurePhase.SamplingOff => Loc.Tf("measure.phase_off", secs),
            EffectMeasurePhase.Completed => Loc.T("measure.phase_done"),
            EffectMeasurePhase.Cancelled => Loc.T("measure.phase_cancelled"),
            _ => Loc.T("measure.phase_ready"),
        };
    }

    public static string LocalizeAbortReason(string reason) => reason switch
    {
        "Cancelled by user." => Loc.T("measure.abort_user"),
        "Aborted: logged out." => Loc.T("measure.abort_logout"),
        "Aborted: duty ready." => Loc.T("measure.abort_duty_pop"),
        "Aborted: entered combat." => Loc.T("measure.abort_combat"),
        "Measurement cancelled." => Loc.T("measure.abort_generic"),
        _ => reason,
    };

    public static string LocalizePowerText(string rawPowerText)
    {
        var sys = SystemPowerRegex().Match(rawPowerText);
        if (sys.Success)
            return Loc.Tf("power.system_fmt", sys.Groups[1].Value);

        var boardTemp = GpuBoardTempRegex().Match(rawPowerText);
        if (boardTemp.Success)
            return Loc.Tf("power.gpu_board_temp_fmt", boardTemp.Groups[1].Value, boardTemp.Groups[2].Value);

        var board = GpuBoardRegex().Match(rawPowerText);
        if (board.Success)
            return Loc.Tf("power.gpu_board_fmt", board.Groups[1].Value);

        var temp = GpuTempRegex().Match(rawPowerText);
        if (temp.Success)
            return Loc.Tf("power.gpu_temp_fmt", temp.Groups[1].Value);

        return rawPowerText;
    }

    public static string ContextChipLabel(string key, int seconds = 0) => key switch
    {
        "active" => Loc.T("ctx.active"),
        "bg" => Loc.T("ctx.bg"),
        "minimized" => Loc.T("ctx.minimized"),
        "afk" => Loc.T("ctx.afk"),
        "idle" => Loc.Tf("ctx.idle", seconds),
        "crafting" => Loc.T("ctx.crafting"),
        "combat" => Loc.T("ctx.combat"),
        "duty" => Loc.T("ctx.duty"),
        "cutscene" => Loc.T("ctx.cutscene"),
        "gpose" => Loc.T("ctx.gpose"),
        "portrait" => Loc.T("ctx.portrait"),
        "loading" => Loc.T("ctx.loading"),
        _ => key,
    };

    public static string FormatDuration(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        if (elapsed.TotalHours >= 1)
            return $"{(int)elapsed.TotalHours}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        return $"{(int)elapsed.TotalMinutes:D2}:{elapsed.Seconds:D2}";
    }

    public static bool IsWarmupStalled(HookDiagnosticsSnapshot world3D, TimeSpan elapsedSinceStart) =>
        world3D.Status.InstallState is InstallState.Resolved or InstallState.NotScanned &&
        world3D.CallCount == 0 &&
        elapsedSinceStart >= TimeSpan.FromSeconds(5);

    public static bool MatchesLogCategory(string line, ActivityLogCategory category)
    {
        if (category == ActivityLogCategory.All)
            return true;

        return category switch
        {
            ActivityLogCategory.Policy =>
                ContainsAny(line, "[Policy]", "Preset ", "Saved ", "Temporary restore", "Resumed saving", "manual override", "Game 2D UI ", "World-space UI ", "3D world ", "All rendering "),
            ActivityLogCategory.Auto =>
                ContainsAny(line, "[Auto]", "Automation "),
            ActivityLogCategory.Hook =>
                ContainsAny(line, "state:", "error:", "hook", "Hook", "Observation", "Quarantined", "Resolved"),
            ActivityLogCategory.Lifecycle =>
                ContainsAny(line, "[Lifecycle]", "Plugin loaded", "Runtime lifecycle", "Logged in", "Logged out", "Territory changed"),
            ActivityLogCategory.Gpu =>
                ContainsAny(line, "[GPU]", "DXGI", "VRAM", "Trim", "NVML"),
            _ => true,
        };
    }

    public static string Age(DateTime? timestampUtc, DateTime nowUtc)
    {
        if (timestampUtc is null)
            return "never";

        var elapsed = nowUtc - timestampUtc.Value;
        if (elapsed < TimeSpan.FromSeconds(1))
            return "just now";
        if (elapsed < TimeSpan.FromMinutes(1))
            return $"{(int)elapsed.TotalSeconds}s ago";
        if (elapsed < TimeSpan.FromHours(1))
            return $"{(int)elapsed.TotalMinutes}m ago";
        if (elapsed < TimeSpan.FromDays(1))
            return $"{(int)elapsed.TotalHours}h ago";
        return $"{(int)elapsed.TotalDays}d ago";
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
