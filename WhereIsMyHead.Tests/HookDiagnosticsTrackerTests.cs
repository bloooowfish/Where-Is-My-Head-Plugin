using System;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class HookDiagnosticsTrackerTests
{
    private static readonly HookStatus Initial = new(InstallState.NotScanned, PolicyState.Enabled, DiagnosticCode.None);

    [Fact]
    public void CountsAndTimestamps_AreIndependentFromRequestedPolicy()
    {
        var now = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var tracker = new HookDiagnosticsTracker("test", Initial, utcNow: () => now);
        tracker.SetStatus(Initial with { InstallState = InstallState.Armed, PolicyState = PolicyState.DisabledByPolicy });
        Assert.Equal(0, tracker.Snapshot().SuppressionCount);
        Assert.Null(tracker.Snapshot().LastCallUtc);

        tracker.RecordCall();
        now = now.AddSeconds(1);
        tracker.RecordCall();
        tracker.RecordSuppression();

        var snapshot = tracker.Snapshot();
        Assert.Equal(2, snapshot.CallCount);
        Assert.Equal(1, snapshot.SuppressionCount);
        Assert.Equal(now, snapshot.LastCallUtc);
        Assert.Equal(now, snapshot.LastSuppressionUtc);
    }

    [Fact]
    public void RecoveryAndObservationReset_PreserveSessionCountsAndLastError()
    {
        var now = DateTime.UnixEpoch;
        var tracker = new HookDiagnosticsTracker("test", Initial, utcNow: () => now);
        tracker.RecordResolver("resolved before hook creation");
        tracker.RecordCall();
        tracker.RecordSuppression();
        tracker.RecordError(DiagnosticCode.EnableHookFailed, "InvalidOperationException: enable failed");
        tracker.SetStatus(Initial with { InstallState = InstallState.Quarantined, DiagnosticCode = DiagnosticCode.EnableHookFailed });
        now = now.AddSeconds(1);
        tracker.SetStatus(Initial with { InstallState = InstallState.Armed });
        tracker.SetStatus(Initial);

        var snapshot = tracker.Snapshot(observationCount: 0, observationTarget: 120);
        Assert.Equal(1, snapshot.CallCount);
        Assert.Equal(1, snapshot.SuppressionCount);
        Assert.Equal(DiagnosticCode.None, snapshot.Status.DiagnosticCode);
        Assert.Equal(DiagnosticCode.EnableHookFailed, snapshot.LastErrorCode);
        Assert.Equal("InvalidOperationException: enable failed", snapshot.LastErrorMessage);
        Assert.Equal(DateTime.UnixEpoch, snapshot.LastErrorUtc);
        Assert.Equal("resolved before hook creation", snapshot.ResolverDiagnostics);
        Assert.Equal(0u, snapshot.ObservationCount);
        Assert.Equal(120u, snapshot.ObservationTarget);
    }

    [Fact]
    public void AlternatingFailureAndRecovery_RateLimitsBothStatesAndRepeatedError()
    {
        var now = DateTime.UnixEpoch;
        var activity = new PluginLogBuffer();
        var tracker = new HookDiagnosticsTracker("test", Initial, activity, () => now);
        var failed = Initial with { InstallState = InstallState.Quarantined, DiagnosticCode = DiagnosticCode.DetourException };
        var recovered = Initial with { InstallState = InstallState.Armed };

        for (var i = 0; i < 100; i++)
        {
            tracker.SetStatus(failed);
            tracker.RecordError(DiagnosticCode.DetourException, "same failure");
            tracker.SetStatus(recovered);
            tracker.RecordCall();
        }

        Assert.Equal(3, activity.Snapshot().Lines.Length);
        Assert.Equal(100, tracker.Snapshot().CallCount);
        now = now.AddSeconds(6);
        tracker.SetStatus(failed);
        tracker.RecordError(DiagnosticCode.DetourException, "same failure");
        tracker.SetStatus(recovered);
        Assert.Equal(6, activity.Snapshot().Lines.Length);
        Assert.Equal(now, tracker.Snapshot().LastErrorUtc);
    }

    [Fact]
    public void RapidPolicyChanges_AreLoggedEvenWhenReturningToRecentState()
    {
        var activity = new PluginLogBuffer();
        var tracker = new HookDiagnosticsTracker("test", Initial, activity, () => DateTime.UnixEpoch);
        var disabled = Initial with { PolicyState = PolicyState.DisabledByPolicy };
        tracker.SetStatus(disabled);
        tracker.SetStatus(Initial);
        tracker.SetStatus(disabled);
        tracker.SetStatus(disabled);

        Assert.Equal(3, activity.Snapshot().Lines.Length);
    }

    [Fact]
    public void ObservationCount_TracksCallsAndResetsSeparatelyFromSessionCounters()
    {
        var observation = new World3DObservation();
        var tracker = new HookDiagnosticsTracker("test", Initial);
        observation.Record(1, 0x1000, false);
        tracker.RecordCall();
        Assert.Equal(1u, observation.ObservationCount);
        observation.Reset();
        Assert.Equal(0u, observation.ObservationCount);
        Assert.Equal(1, tracker.Snapshot().CallCount);
        Assert.Equal(120u, World3DObservation.ArmCallThreshold);
    }
}
