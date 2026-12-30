using System;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;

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

internal static class DiagnosticPresentation
{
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

    public static string PresetLabel(RenderPreset preset) => preset switch
    {
        RenderPreset.Full => Loc.T("preset.full"),
        RenderPreset.Eco3D => Loc.T("preset.eco3d"),
        RenderPreset.UiOnly => Loc.T("preset.uionly"),
        RenderPreset.Blackout => Loc.T("preset.blackout"),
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

    public static string SourceTag(AreaDecision decision) => decision.Source switch
    {
        PolicySource.Saved => decision.Reason == PolicyReason.AutoApplyDisabled ? "not applied" : "preset",
        PolicySource.Manual => decision.Reason == PolicyReason.TemporaryRestore ? "manual: pause" : "manual",
        PolicySource.AutoSave => $"auto: {ReasonShort(decision.Reason)}",
        PolicySource.AutoRestore => $"auto: {ReasonShort(decision.Reason)}",
        PolicySource.Safety => $"safety: {ReasonShort(decision.Reason)}",
        _ => decision.Source.ToString(),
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
