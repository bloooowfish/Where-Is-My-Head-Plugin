using System;
using System.Collections.Generic;

namespace WhereIsMyHead.Runtime;

internal readonly record struct HookDiagnosticsSnapshot(
    HookStatus Status,
    string ResolverDiagnostics,
    long CallCount,
    long SuppressionCount,
    DateTime? LastCallUtc,
    DateTime? LastSuppressionUtc,
    DiagnosticCode LastErrorCode,
    string? LastErrorMessage,
    DateTime? LastErrorUtc,
    uint ObservationCount,
    uint ObservationTarget);

// 호출자는 controller의 gate 안에서만 사용한다. 렌더 호출마다 로그를 만들지 않는다.
internal sealed class HookDiagnosticsTracker
{
    private readonly string label;
    private readonly PluginLogBuffer? activity;
    private readonly Func<DateTime> utcNow;
    private readonly Dictionary<string, DateTime> lastActivityUtc = new();
    private long callCount;
    private long suppressionCount;
    private DateTime? lastCallUtc;
    private DateTime? lastSuppressionUtc;
    private DiagnosticCode lastErrorCode;
    private string? lastErrorMessage;
    private DateTime? lastErrorUtc;

    public HookDiagnosticsTracker(string label, HookStatus status, PluginLogBuffer? activity = null, Func<DateTime>? utcNow = null)
    {
        this.label = label;
        this.Status = status;
        this.activity = activity;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public HookStatus Status { get; private set; }

    public string ResolverDiagnostics { get; private set; } = "Not scanned.";

    public void RecordResolver(string diagnostics) => this.ResolverDiagnostics = diagnostics;

    public void SetStatus(HookStatus status)
    {
        if (this.Status == status)
            return;

        var policyChanged = this.Status.PolicyState != status.PolicyState;
        this.Status = status;
        this.RecordActivity($"state: {status.InstallState} / {status.PolicyState} / {status.DiagnosticCode}", policyChanged);
    }

    public void RecordCall()
    {
        this.callCount++;
        this.lastCallUtc = this.utcNow();
    }

    public void RecordSuppression()
    {
        this.suppressionCount++;
        this.lastSuppressionUtc = this.utcNow();
    }

    public bool RecordError(DiagnosticCode code, string message)
    {
        if (code == DiagnosticCode.None)
            return false;

        this.lastErrorCode = code;
        this.lastErrorMessage = message;
        this.lastErrorUtc = this.utcNow();
        return this.RecordActivity($"error: {code}: {message}");
    }

    public HookDiagnosticsSnapshot Snapshot(uint observationCount = 0, uint observationTarget = 0) =>
        new(this.Status, this.ResolverDiagnostics, this.callCount, this.suppressionCount,
            this.lastCallUtc, this.lastSuppressionUtc, this.lastErrorCode, this.lastErrorMessage,
            this.lastErrorUtc, observationCount, observationTarget);

    private bool RecordActivity(string message, bool policyChanged = false)
    {
        var now = this.utcNow();
        // 같은 오류/복구가 렌더 루프에서 반복되어도 활동 로그가 매 호출마다 쌓이지 않게 한다.
        if (!policyChanged && this.lastActivityUtc.TryGetValue(message, out var last) && now - last < TimeSpan.FromSeconds(5))
            return false;

        if (this.lastActivityUtc.Count >= 128)
            this.lastActivityUtc.Clear();
        this.lastActivityUtc[message] = now;
        this.activity?.Push($"{this.label} {message}");
        return true;
    }
}
