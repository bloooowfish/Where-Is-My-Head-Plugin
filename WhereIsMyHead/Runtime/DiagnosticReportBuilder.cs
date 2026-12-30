using System;
using System.Collections.Generic;
using System.Text;

namespace WhereIsMyHead.Runtime;

internal readonly record struct DiagnosticReportInput(
    DateTime GeneratedUtc,
    string PluginVersion,
    string? GameVersion,
    PolicyDecision Decision,
    RenderPolicy SavedPolicy,
    string AutomationSummary,
    bool AutomationEnabled,
    HookDiagnosticsSnapshot Game2D,
    HookDiagnosticsSnapshot WorldSpaceUi,
    HookDiagnosticsSnapshot World3D,
    string? GpuSummary = null,
    IReadOnlyList<(string Owner, DateTime ExpiresUtc)>? ActiveLeases = null,
    IReadOnlyList<PolicyTraceEntry>? RecentTrace = null,
    IReadOnlyList<string>? RecentLogLines = null);

// Pure static Markdown diagnostic report generator. Contains no secrets or PII.
internal static class DiagnosticReportBuilder
{
    public static string Build(in DiagnosticReportInput input)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine("# WhereIsMyHead Diagnostic Report");
        sb.AppendLine();
        sb.AppendLine($"- Generated (UTC): {input.GeneratedUtc:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- Plugin Version: {input.PluginVersion}");
        sb.AppendLine($"- Game Version: {(string.IsNullOrWhiteSpace(input.GameVersion) ? "unknown" : input.GameVersion)}");
        sb.AppendLine($"- Overall Status: {input.Decision.Status}");
        sb.AppendLine($"- Saved Preset: {RenderPolicy.PresetLabel(input.SavedPolicy.MatchPreset())}");
        sb.AppendLine($"- Effective Preset: {RenderPolicy.PresetLabel(input.Decision.EffectivePolicy.MatchPreset())}");
        sb.AppendLine($"- Automation: {(input.AutomationEnabled ? "Enabled" : "Disabled")} ({input.AutomationSummary})");
        if (!string.IsNullOrWhiteSpace(input.GpuSummary))
            sb.AppendLine($"- GPU Telemetry: {input.GpuSummary}");
        sb.AppendLine();

        sb.AppendLine("## Policy Decisions");
        sb.AppendLine();
        sb.AppendLine("| Area | State | Source | Reason | Detail |");
        sb.AppendLine("|---|---|---|---|---|");
        AppendArea(sb, input.Decision.Game2DUi);
        AppendArea(sb, input.Decision.WorldSpaceUi);
        AppendArea(sb, input.Decision.World3D);
        sb.AppendLine();

        sb.AppendLine("## Hook Diagnostics");
        sb.AppendLine();
        AppendHook(sb, "Game 2D UI", input.Game2D);
        AppendHook(sb, "World-space UI", input.WorldSpaceUi);
        AppendHook(sb, "3D world", input.World3D);

        if (input.ActiveLeases is { Count: > 0 } leases)
        {
            sb.AppendLine("## Active External Restore Leases");
            sb.AppendLine();
            foreach (var (owner, expiresUtc) in leases)
                sb.AppendLine($"- `{owner}` until {expiresUtc:HH:mm:ss} UTC");
            sb.AppendLine();
        }

        if (input.RecentTrace is { Count: > 0 } trace)
        {
            sb.AppendLine("## Recent Policy Trace");
            sb.AppendLine();
            foreach (var entry in trace)
            {
                var detail = string.IsNullOrWhiteSpace(entry.Detail) ? string.Empty : $" ({entry.Detail})";
                sb.AppendLine($"- `{entry.TimestampUtc:HH:mm:ss}` {RenderPolicy.Label(entry.Area)} -> {(entry.Enabled ? "ON" : "OFF")} [{entry.Source}/{entry.Reason}]{detail}");
            }
            sb.AppendLine();
        }

        if (input.RecentLogLines is { Count: > 0 } logLines)
        {
            sb.AppendLine("## Recent Activity Log");
            sb.AppendLine();
            sb.AppendLine("```text");
            foreach (var line in logLines)
                sb.AppendLine(line);
            sb.AppendLine("```");
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static void AppendArea(StringBuilder sb, AreaDecision area) =>
        sb.AppendLine($"| {RenderPolicy.Label(area.Area)} | {(area.Enabled ? "ON" : "OFF")} | {area.Source} | {area.Reason} | {area.Detail} |");

    private static void AppendHook(StringBuilder sb, string label, HookDiagnosticsSnapshot hook)
    {
        sb.AppendLine($"### {label}");
        sb.AppendLine($"- State: {hook.Status.InstallState} / {hook.Status.PolicyState} / {hook.Status.DiagnosticCode}");
        sb.AppendLine($"- Calls: {hook.CallCount:N0}, Suppressions: {hook.SuppressionCount:N0}");
        if (hook.ObservationTarget > 0)
            sb.AppendLine($"- Observation: {hook.ObservationCount:N0}/{hook.ObservationTarget:N0}");
        sb.AppendLine($"- Resolver: `{hook.ResolverDiagnostics}`");
        if (hook.LastErrorCode != DiagnosticCode.None)
            sb.AppendLine($"- Last Error: {hook.LastErrorCode} ({hook.LastErrorMessage})");
        sb.AppendLine();
    }
}
