using System;
using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Ui;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PolicyHelpersTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RecoveryVisibilityPolicy_DisablesHideWhenSuppressedOrConfirming()
    {
        var allOn = PolicyDecision.AllEnabled();
        var saving = allOn with { World3D = new(RenderArea.World3D, false, PolicySource.Manual, PolicyReason.ManualOverride) };

        Assert.False(RecoveryVisibilityPolicy.ShouldDisableCutsceneAndUserUiHide(in allOn, confirmationActive: false));
        Assert.True(RecoveryVisibilityPolicy.ShouldDisableCutsceneAndUserUiHide(in allOn, confirmationActive: true));
        Assert.True(RecoveryVisibilityPolicy.ShouldDisableCutsceneAndUserUiHide(in saving, confirmationActive: false));
    }

    [Fact]
    public void RecoveryVisibilityPolicy_HidesNormalWindowsOnUiHideOrCutscene()
    {
        Assert.False(RecoveryVisibilityPolicy.ShouldHideNormalWindows(false, false));
        Assert.True(RecoveryVisibilityPolicy.ShouldHideNormalWindows(true, false));
        Assert.True(RecoveryVisibilityPolicy.ShouldHideNormalWindows(false, true));
    }

    [Theory]
    [InlineData(false, false, false, false, false, false)]
    [InlineData(true, true, false, false, false, false)]
    [InlineData(true, true, true, false, false, true)]
    [InlineData(false, true, true, false, false, false)]
    [InlineData(false, false, true, false, false, true)] // Prevents lockout when no hotkey is bound!
    [InlineData(true, true, true, true, false, false)]
    [InlineData(true, true, true, true, true, true)]
    [InlineData(false, false, true, true, true, false)]
    public void RecoveryVisibilityPolicy_ShouldShowRecoveryBar(
        bool showSetting,
        bool restoreHotkeySet,
        bool isLoggedIn,
        bool game2DUiEnabled,
        bool hasAlert,
        bool expected)
    {
        var actual = RecoveryVisibilityPolicy.ShouldShowRecoveryBar(
            showSetting, restoreHotkeySet, isLoggedIn, game2DUiEnabled, hasAlert);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Game2DConfirmationState_ExpiresAndAutoRevertsAfter15Seconds()
    {
        var state = new Game2DConfirmationState();
        state.Start(T0);

        Assert.True(state.IsActive);
        Assert.False(state.Tick(T0.AddSeconds(10)));
        Assert.Equal(5.0, state.RemainingSeconds, precision: 3);

        Assert.True(state.Tick(T0.AddSeconds(15)));
        Assert.False(state.IsActive);
        Assert.True(state.WasReverted);
        Assert.False(state.HasConfirmed);
        // Subsequent ticks do not re-trigger revert.
        Assert.False(state.Tick(T0.AddSeconds(16)));
    }

    [Fact]
    public void Game2DConfirmationState_ConfirmAndRevertTransitions()
    {
        var state = new Game2DConfirmationState();
        state.Start(T0);
        state.Confirm();
        Assert.False(state.IsActive);
        Assert.True(state.HasConfirmed);
        Assert.False(state.WasReverted);

        state.Start(T0);
        state.Revert();
        Assert.False(state.IsActive);
        Assert.False(state.HasConfirmed);
        Assert.True(state.WasReverted);

        state.Reset();
        Assert.False(state.HasConfirmed);
        Assert.False(state.WasReverted);
    }

    [Fact]
    public void ExternalRestoreLeases_ClampsDurationAndExpires()
    {
        var leases = new ExternalRestoreLeases();
        Assert.Equal(TimeSpan.FromSeconds(1), ExternalRestoreLeases.ClampDuration(TimeSpan.FromMilliseconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(300), ExternalRestoreLeases.ClampDuration(TimeSpan.FromHours(1)));
        Assert.Null(leases.SetLease("  ", TimeSpan.FromSeconds(10), T0));

        var shortExpiry = leases.SetLease("companion", TimeSpan.Zero, T0);
        Assert.Equal(T0.AddSeconds(1), shortExpiry);
        Assert.True(leases.HasActiveLease(T0.AddMilliseconds(500)));
        Assert.False(leases.HasActiveLease(T0.AddSeconds(1)));

        var longExpiry = leases.SetLease("raid", TimeSpan.FromMinutes(20), T0);
        Assert.Equal(T0.AddSeconds(300), longExpiry);
        Assert.Single(leases.ActiveOwners(T0.AddSeconds(10)));
        Assert.True(leases.ClearLease("RAID"));
        Assert.Empty(leases.ActiveOwners(T0.AddSeconds(10)));
    }

    [Fact]
    public void PolicyTraceBuffer_EnforcesCapacity50RingBuffer()
    {
        var buffer = new PolicyTraceBuffer();
        Assert.Equal(50, buffer.Capacity);
        for (var i = 0; i < 60; i++)
            buffer.Push(new(T0.AddSeconds(i), RenderArea.World3D, i % 2 == 0, PolicySource.Manual, PolicyReason.ManualOverride, $"#{i}"));

        var snap = buffer.Snapshot();
        Assert.Equal(50, snap.Length);
        Assert.Equal("#10", snap[0].Detail);
        Assert.Equal("#59", snap[^1].Detail);
        Assert.Equal(60, buffer.Version);

        buffer.Clear();
        Assert.Equal(0, buffer.Count);
        Assert.Equal(61, buffer.Version);
    }

    [Fact]
    public void DiagnosticReportBuilder_GeneratesExpectedMarkdownSections()
    {
        var hook = new HookDiagnosticsSnapshot(
            new(InstallState.Armed, PolicyState.DisabledByPolicy, DiagnosticCode.None),
            "reason=Resolved",
            CallCount: 42,
            SuppressionCount: 10,
            LastCallUtc: T0,
            LastSuppressionUtc: T0,
            LastErrorCode: DiagnosticCode.None,
            LastErrorMessage: null,
            LastErrorUtc: null,
            ObservationCount: 5,
            ObservationTarget: 10);
        var decision = PolicyDecision.AllEnabled() with
        {
            World3D = new(RenderArea.World3D, false, PolicySource.AutoSave, PolicyReason.Background, "10s"),
            Status = OverallStatus.Saving,
        };
        var input = new DiagnosticReportInput(
            T0,
            "7.5.1.0",
            "2026.06.01",
            decision,
            RenderPolicy.AllEnabled,
            "Auto-save: Background",
            AutomationEnabled: true,
            hook,
            hook,
            hook,
            GpuSummary: "1200 / 8000 MB",
            ActiveLeases: [("HelperPlugin", T0.AddSeconds(30))],
            RecentTrace: [new(T0, RenderArea.World3D, false, PolicySource.AutoSave, PolicyReason.Background, "10s")],
            RecentLogLines: ["12:00:00 Plugin loaded."]);

        var report = DiagnosticReportBuilder.Build(in input);

        Assert.Contains("# WhereIsMyHead Diagnostic Report", report);
        Assert.Contains("## Policy Decisions", report);
        Assert.Contains("## Hook Diagnostics", report);
        Assert.Contains("## Active External Restore Leases", report);
        Assert.Contains("HelperPlugin", report);
        Assert.Contains("## Recent Policy Trace", report);
        Assert.Contains("## Recent Activity Log", report);
        Assert.Contains("1200 / 8000 MB", report);
    }

    [Fact]
    public void Configuration_FreshDefaultsToV3AndVramOnly()
    {
        var fresh = new Configuration();
        Assert.Equal(3, Configuration.CurrentVersion);
        Assert.Equal(3, fresh.Version);
        Assert.Equal(DtrDisplayMode.VramOnly, fresh.DtrDisplayMode);
    }

    [Fact]
    public void Configuration_MigrateIfNeeded_HandlesFreshDefaultAndCustomizedV1()
    {
        var freshV1 = new Configuration { Version = 1, ShowDtrVram = true };
        Assert.True(freshV1.MigrateIfNeeded());
        Assert.Equal(Configuration.CurrentVersion, freshV1.Version);
        Assert.False(freshV1.OnboardingCompleted);
        Assert.True(freshV1.ConfirmGame2DOff);
        Assert.False(freshV1.HasConfirmedGame2DOffOnce);
        Assert.False(freshV1.Automation.Enabled);
        Assert.False(freshV1.Automation.SuppressWorldSpaceUi);
        Assert.Equal(DtrDisplayMode.VramOnly, freshV1.DtrDisplayMode);
        Assert.Equal(30, freshV1.EcoFpsLimit);

        var customV1 = new Configuration
        {
            Version = 1,
            World3DEnabled = false,
            ShowDtrVram = false,
            World3DHotkey = VirtualKey.F10,
            World3DHotkeyModifiers = HotkeyModifiers.Ctrl,
            RestoreAllHotkey = VirtualKey.F12,
            RestoreAllHotkeyModifiers = HotkeyModifiers.Alt,
            EcoFpsLimit = 0,
            Automation = null!,
            Hotkeys = null!,
        };
        Assert.True(customV1.MigrateIfNeeded());
        Assert.Equal(3, customV1.Version);
        Assert.True(customV1.OnboardingCompleted);
        Assert.Equal(DtrDisplayMode.Hidden, customV1.DtrDisplayMode);
        Assert.Equal(VirtualKey.F10, customV1.Hotkeys[nameof(HotkeyAction.ToggleWorld3D)].Key);
        Assert.Equal(HotkeyModifiers.Ctrl, customV1.Hotkeys[nameof(HotkeyAction.ToggleWorld3D)].Modifiers);
        Assert.Equal(VirtualKey.F12, customV1.Hotkeys[nameof(HotkeyAction.RestoreAll)].Key);
        Assert.Equal(30, customV1.EcoFpsLimit);
        Assert.NotNull(customV1.Automation);
        // Second call is a no-op.
        Assert.False(customV1.MigrateIfNeeded());
    }

    [Theory]
    [InlineData("Compact", "VramOnly")]
    [InlineData("VramOnly", "VramOnly")]
    [InlineData("Detailed", "Detailed")]
    [InlineData("StatusOnly", "StatusOnly")]
    [InlineData("Hidden", "Hidden")]
    public void Configuration_MigrateIfNeeded_V2ToV3_MigratesCompactOnly(string initialMode, string expectedMode)
    {
        var config = new Configuration
        {
            Version = 2,
            DtrDisplayMode = Enum.Parse<DtrDisplayMode>(initialMode),
        };

        Assert.True(config.MigrateIfNeeded());
        Assert.Equal(3, config.Version);
        Assert.Equal(expectedMode, config.DtrDisplayMode.ToString());
        Assert.False(config.MigrateIfNeeded());
    }
}
