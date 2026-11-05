using System;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal static class DiagnosticPresentation
{
    public static string OnOff(bool enabled) => enabled ? "ON" : "OFF";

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
}
