using System;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Telemetry;
using WhereIsMyHead.Ui;
using Xunit;

namespace WhereIsMyHead.Tests;

[Collection("Localization")]
public sealed class DiagnosticPresentationTests
{
    [Fact]
    public void InstalledWithoutCalls_DoesNotClaimInvocationOrSuppression()
    {
        var snapshot = Snapshot(InstallState.Armed, PolicyState.DisabledByPolicy);

        Assert.Equal("Installed; no calls yet", DiagnosticPresentation.Stage(snapshot));
        Assert.False(DiagnosticPresentation.RuntimeEnabled(snapshot));
    }

    [Theory]
    [InlineData(true, false, "Requested ON, runtime OFF.")]
    [InlineData(false, true, "Requested OFF, runtime ON.")]
    public void SavedSettingDiffersFromRuntime_ShowsBothValues(bool requested, bool runtimeEnabled, string expected)
    {
        var runtime = runtimeEnabled ? PolicyState.Enabled : PolicyState.DisabledByPolicy;
        var snapshot = Snapshot(InstallState.Armed, runtime) with { CallCount = 10 };

        Assert.True(DiagnosticPresentation.PolicyMismatch(requested, snapshot));
        Assert.Equal(expected, DiagnosticPresentation.Warning(requested, snapshot));
    }

    [Fact]
    public void World3DObservation_UsesCallCountAndDoesNotClaimArmed()
    {
        var snapshot = Snapshot(InstallState.Resolved, PolicyState.DisabledByPolicy) with
        {
            CallCount = 47,
            ObservationCount = 47,
            ObservationTarget = 120,
        };

        Assert.Equal("Observing 47/120 calls", DiagnosticPresentation.Stage(snapshot));
        Assert.Equal("47/120", DiagnosticPresentation.StageBadge(snapshot));
        Assert.Null(DiagnosticPresentation.Warning(false, snapshot));
    }

    [Fact]
    public void RetainedErrorAfterRecovery_DoesNotBecomeCurrentFailure()
    {
        var snapshot = Snapshot(InstallState.Armed, PolicyState.Enabled) with
        {
            CallCount = 200,
            LastErrorCode = DiagnosticCode.DetourException,
            LastErrorMessage = "Earlier render error",
            LastErrorUtc = DateTime.UtcNow.AddMinutes(-1),
        };

        Assert.False(DiagnosticPresentation.HasCurrentFailure(snapshot));
        Assert.Null(DiagnosticPresentation.Warning(true, snapshot));
        Assert.Equal("Installed; calls observed", DiagnosticPresentation.Stage(snapshot));
        Assert.Equal("Active", DiagnosticPresentation.StageBadge(snapshot));
    }

    [Fact]
    public void QuarantinedDespiteCalls_IsUnavailable()
    {
        var snapshot = Snapshot(InstallState.Quarantined, PolicyState.DisabledByPolicy) with
        {
            CallCount = 500,
            Status = new(InstallState.Quarantined, PolicyState.DisabledByPolicy, DiagnosticCode.ThreadInstability),
        };

        Assert.True(DiagnosticPresentation.HasCurrentFailure(snapshot));
        Assert.Equal("Unavailable; see error details", DiagnosticPresentation.Stage(snapshot));
        Assert.Equal("Quarantined", DiagnosticPresentation.StageBadge(snapshot));
        Assert.NotNull(DiagnosticPresentation.Warning(false, snapshot));
    }

    [Fact]
    public void Age_HandlesNeverFutureAndStaleCalls()
    {
        var now = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal("never", DiagnosticPresentation.Age(null, now));
        Assert.Equal("just now", DiagnosticPresentation.Age(now.AddSeconds(1), now));
        Assert.Equal("8s ago", DiagnosticPresentation.Age(now.AddSeconds(-8), now));
        Assert.Equal("2m ago", DiagnosticPresentation.Age(now.AddMinutes(-2), now));
        Assert.Equal("3h ago", DiagnosticPresentation.Age(now.AddHours(-3), now));
        Assert.Equal("4d ago", DiagnosticPresentation.Age(now.AddDays(-4), now));
    }

    [Fact]
    public void OverallStatusLabel_CoversAllFiveStates()
    {
        Assert.Equal("Full", DiagnosticPresentation.OverallStatusLabel(OverallStatus.Full));
        Assert.Equal("Starting", DiagnosticPresentation.OverallStatusLabel(OverallStatus.Starting));
        Assert.Equal("Saving", DiagnosticPresentation.OverallStatusLabel(OverallStatus.Saving));
        Assert.Equal("Paused", DiagnosticPresentation.OverallStatusLabel(OverallStatus.Paused));
        Assert.Equal("Attention", DiagnosticPresentation.OverallStatusLabel(OverallStatus.Attention));
    }

    [Fact]
    public void SourceTag_FormatsPresetManualAutoAndSafety()
    {
        Assert.Equal("preset", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, true, PolicySource.Saved, PolicyReason.SavedSetting)));
        Assert.Equal("not applied", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, true, PolicySource.Saved, PolicyReason.AutoApplyDisabled)));
        Assert.Equal("manual", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, false, PolicySource.Manual, PolicyReason.ManualOverride)));
        Assert.Equal("manual: pause", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, true, PolicySource.Manual, PolicyReason.TemporaryRestore)));
        Assert.Equal("auto: AFK", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, false, PolicySource.AutoSave, PolicyReason.Afk)));
        Assert.Equal("safety: duty ready", DiagnosticPresentation.SourceTag(new AreaDecision(RenderArea.World3D, true, PolicySource.Safety, PolicyReason.DutyPop)));
    }

    [Fact]
    public void FormatDuration_FormatsMinutesAndHours()
    {
        Assert.Equal("00:00", DiagnosticPresentation.FormatDuration(TimeSpan.FromSeconds(-3)));
        Assert.Equal("02:15", DiagnosticPresentation.FormatDuration(TimeSpan.FromSeconds(135)));
        Assert.Equal("1:05:09", DiagnosticPresentation.FormatDuration(new TimeSpan(1, 5, 9)));
    }

    [Fact]
    public void IsWarmupStalled_RequiresZeroCallsAfterFiveSeconds()
    {
        var waiting = Snapshot(InstallState.Resolved, PolicyState.Enabled);
        Assert.False(DiagnosticPresentation.IsWarmupStalled(waiting, TimeSpan.FromSeconds(4.9)));
        Assert.True(DiagnosticPresentation.IsWarmupStalled(waiting, TimeSpan.FromSeconds(5.0)));

        var called = waiting with { CallCount = 1 };
        Assert.False(DiagnosticPresentation.IsWarmupStalled(called, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void MatchesLogCategory_ClassifiesKnownMessages()
    {
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 [GPU] Telemetry available: OK", ActivityLogCategory.All));
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 [GPU] Telemetry available: OK", ActivityLogCategory.Gpu));
        Assert.False(DiagnosticPresentation.MatchesLogCategory("12:00:00 [GPU] Telemetry available: OK", ActivityLogCategory.Policy));
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 [Lifecycle] Logged in; saved rendering settings applied.", ActivityLogCategory.Lifecycle));
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 3D world state: Armed / DisabledByPolicy / None", ActivityLogCategory.Hook));
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 Preset Eco (3D OFF) requested (preset bar).", ActivityLogCategory.Policy));
        Assert.True(DiagnosticPresentation.MatchesLogCategory("12:00:00 Automation enabled (window).", ActivityLogCategory.Auto));
    }

    [Fact]
    public void LocalizedSourcePill_OnlyShowsForAutoSafetyOrHookFault()
    {
        Loc.Apply("en");
        Assert.Null(DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, true, PolicySource.Saved, PolicyReason.SavedSetting)));
        Assert.Null(DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, false, PolicySource.Manual, PolicyReason.ManualOverride)));
        Assert.Equal("Auto", DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, false, PolicySource.AutoSave, PolicyReason.Background)));
        Assert.Equal("combat restore", DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, true, PolicySource.AutoRestore, PolicyReason.Combat)));
        Assert.Equal("Hook fault", DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, true, PolicySource.Safety, PolicyReason.HookQuarantined)));
        Assert.Equal("Duty ready", DiagnosticPresentation.LocalizedSourcePill(new AreaDecision(RenderArea.World3D, true, PolicySource.Safety, PolicyReason.DutyPop)));
    }

    [Fact]
    public void FormatAutomationStatusAndHeadline_LocalizeInKoreanWithoutRawEnglish()
    {
        Loc.Apply("ko");
        try
        {
            var offState = new AutomationUiState(
                Enabled: false, BatteryOnlyAcPaused: false, DeferredByZoneChange: false,
                ActiveRestoreReason: null, ActiveSaveReason: null, WaitingTrigger: null,
                WaitElapsedSeconds: 0, WaitTargetSeconds: 0,
                BackgroundEnabled: true, BackgroundDelaySeconds: 10, MinimizedOnly: false,
                AfkEnabled: true, IdleEnabled: false, CraftingEnabled: false, SuppressWorldSpaceUi: false);
            var offText = DiagnosticPresentation.FormatAutomationStatus(in offState);
            Assert.Contains("꺼짐", offText);
            Assert.DoesNotContain("automation off", offText, StringComparison.OrdinalIgnoreCase);

            var waitState = offState with
            {
                Enabled = true,
                WaitingTrigger = PolicyReason.Background,
                WaitElapsedSeconds = 6,
                WaitTargetSeconds = 10,
            };
            var waitText = DiagnosticPresentation.FormatAutomationStatus(in waitState);
            Assert.Contains("6", waitText);
            Assert.Contains("10", waitText);

            var acState = offState with { Enabled = true, BatteryOnlyAcPaused = true };
            Assert.Contains("AC", DiagnosticPresentation.FormatAutomationStatus(in acState));
            Assert.Contains("배터리", DiagnosticPresentation.FormatAutomationStatus(in acState));

            var ecoDecision = new PolicyDecision(
                new(RenderArea.Game2DUi, true, PolicySource.Saved, PolicyReason.SavedSetting),
                new(RenderArea.WorldSpaceUi, true, PolicySource.Saved, PolicyReason.SavedSetting),
                new(RenderArea.World3D, false, PolicySource.Manual, PolicyReason.ManualOverride),
                OverallStatus.Saving,
                "3D OFF");
            Assert.Contains("3D", DiagnosticPresentation.LocalizedStatusHeadline(in ecoDecision, in offState));
            Assert.Contains("절약", DiagnosticPresentation.LocalizedStatusHeadline(in ecoDecision, in offState));
        }
        finally
        {
            Loc.Apply("en");
        }
    }

    [Fact]
    public void FormatFpsAdvice_UsesStructuredBooleansInKoreanAndEnglish()
    {
        Loc.Apply("ko");
        try
        {
            var hint = GameFpsAdvisor.Evaluate(fps: 0, fpsInActive: 0, fpsDownAfk: 1, chillFramesLoaded: false);
            Assert.Contains("2개", DiagnosticPresentation.FormatFpsAdviceSummary(in hint));
            Assert.Equal(2, DiagnosticPresentation.FormatFpsAdviceRecommendations(in hint).Count);

            var chill = GameFpsAdvisor.Evaluate(fps: 0, fpsInActive: 0, fpsDownAfk: 0, chillFramesLoaded: true);
            Assert.Contains("ChillFrames", DiagnosticPresentation.FormatFpsAdviceSummary(in chill));
            Assert.Single(DiagnosticPresentation.FormatFpsAdviceRecommendations(in chill));

            var unreadable = GameFpsAdvisor.Evaluate(null, null, null, chillFramesLoaded: false);
            Assert.Empty(DiagnosticPresentation.FormatFpsAdviceRecommendations(in unreadable));
        }
        finally
        {
            Loc.Apply("en");
        }
    }

    [Fact]
    public void FormatMeasurePhase_IncludesRemainingSeconds()
    {
        Loc.Apply("ko");
        try
        {
            var tick = new EffectMeasureTickOutput(
                EffectMeasurePhase.SamplingOn,
                RenderPolicy.AllEnabled,
                PhaseElapsedSeconds: 3.2,
                PhaseDurationSeconds: 10.0,
                Progress: 0.32,
                Result: null,
                StatusText: "Measuring baseline...");
            Assert.Contains("7", DiagnosticPresentation.FormatMeasurePhase(in tick));
        }
        finally
        {
            Loc.Apply("en");
        }
    }

    [Fact]
    public void LocalizeAbortReason_MapsKnownStringsInKorean()
    {
        Loc.Apply("ko");
        try
        {
            Assert.Contains("취소", DiagnosticPresentation.LocalizeAbortReason("Cancelled by user."));
            Assert.Contains("로그아웃", DiagnosticPresentation.LocalizeAbortReason("Aborted: logged out."));
            Assert.Contains("임무", DiagnosticPresentation.LocalizeAbortReason("Aborted: duty ready."));
            Assert.Contains("전투", DiagnosticPresentation.LocalizeAbortReason("Aborted: entered combat."));
            Assert.Equal("Custom reason", DiagnosticPresentation.LocalizeAbortReason("Custom reason"));
        }
        finally
        {
            Loc.Apply("en");
        }
    }

    [Fact]
    public void LocalizePowerText_MapsSystemAndNvmlFormatsInKorean()
    {
        Loc.Apply("ko");
        try
        {
            Assert.Equal("시스템 전체 21 W", DiagnosticPresentation.LocalizePowerText("System 21 W"));
            Assert.Equal("GPU 보드 62 W · 54°C", DiagnosticPresentation.LocalizePowerText("GPU board 62 W · 54°C"));
            Assert.Equal("GPU 보드 62 W", DiagnosticPresentation.LocalizePowerText("GPU board 62 W"));
            Assert.Equal("GPU 54°C", DiagnosticPresentation.LocalizePowerText("GPU 54°C"));
            Assert.Equal("unknown", DiagnosticPresentation.LocalizePowerText("unknown"));
        }
        finally
        {
            Loc.Apply("en");
        }
    }

    private static HookDiagnosticsSnapshot Snapshot(InstallState install, PolicyState policy) =>
        new(new(install, policy, DiagnosticCode.None), "Resolved", 0, 0, null, null,
            DiagnosticCode.None, null, null, 0, 0);
}
