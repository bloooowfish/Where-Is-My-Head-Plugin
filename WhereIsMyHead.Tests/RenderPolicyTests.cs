using Xunit;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Ui;

namespace WhereIsMyHead.Tests;

public sealed class RenderPolicyTests
{
    [Fact]
    public void DefaultPolicy_EnablesAllRenderAreas()
    {
        var policy = RenderPolicy.Default;

        Assert.True(policy.Game2DUiEnabled);
        Assert.True(policy.WorldSpaceUiEnabled);
        Assert.True(policy.World3DEnabled);
        Assert.Equal(RenderPolicy.AllEnabled, policy);
    }

    [Fact]
    public void Configuration_FreshInstallDefaultsToAllRenderingEnabled()
    {
        var config = new Configuration();

        Assert.True(config.Game2DUiEnabled);
        Assert.True(config.WorldSpaceUiEnabled);
        Assert.True(config.World3DEnabled);
        Assert.True(config.AutoApplyAfterLogin);
        Assert.True(config.ShowDtrVram);
        Assert.False(config.OpenOnLogin);
        Assert.True(config.ShowRecoveryBar);
        Assert.Equal(RecoveryBarCorner.BottomRight, config.RecoveryBarCorner);
        Assert.Equal(RenderPolicy.AllEnabled, config.ToRenderPolicy());
    }

    [Fact]
    public void ArmedAndDisabledByPolicy_IsSuppressed()
    {
        var status = new HookStatus(InstallState.Armed, PolicyState.DisabledByPolicy, DiagnosticCode.None);

        Assert.True(status.ShouldUseWorld3DClearOnly);
    }

    [Fact]
    public void ArmedAndDisabledByPolicy_SkipsGame2DUiDraw()
    {
        var status = new HookStatus(InstallState.Armed, PolicyState.DisabledByPolicy, DiagnosticCode.None);

        Assert.True(status.ShouldSkipGame2DUiDraw);
    }

    [Fact]
    public void ArmedAndDisabledByPolicy_SkipsWorldSpaceUiUpdate()
    {
        var status = new HookStatus(InstallState.Armed, PolicyState.DisabledByPolicy, DiagnosticCode.None);

        Assert.True(status.ShouldSkipWorldSpaceUiUpdate);
    }

    [Fact]
    public void Quarantined_NeverSuppresses()
    {
        var status = new HookStatus(InstallState.Quarantined, PolicyState.DisabledByPolicy, DiagnosticCode.ThreadInstability);

        Assert.False(status.ShouldUseWorld3DClearOnly);
        Assert.False(status.ShouldSkipGame2DUiDraw);
        Assert.False(status.ShouldSkipWorldSpaceUiUpdate);
    }

    [Fact]
    public void With_ChangesOnlyRequestedArea()
    {
        var policy = RenderPolicy.AllEnabled.With(RenderArea.World3D, false);

        Assert.Equal(new RenderPolicy(true, true, false), policy);
        Assert.False(policy.IsEnabled(RenderArea.World3D));
        Assert.True(policy.IsEnabled(RenderArea.Game2DUi));
        Assert.Equal(new RenderPolicy(false, true, false), policy.With(RenderArea.Game2DUi, false));
        Assert.Equal(new RenderPolicy(true, false, false), policy.With(RenderArea.WorldSpaceUi, false));
    }

    [Theory]
    [InlineData("Full", true, true, true)]
    [InlineData("Eco3D", true, true, false)]
    [InlineData("UiOnly", true, false, false)]
    [InlineData("Blackout", false, false, false)]
    public void Preset_RoundTripsWithRenderPolicy(string presetName, bool g2d, bool ws, bool w3d)
    {
        var preset = System.Enum.Parse<RenderPreset>(presetName);
        var policy = RenderPolicy.FromPreset(preset);

        Assert.Equal(new RenderPolicy(g2d, ws, w3d), policy);
        Assert.Equal(preset, policy.MatchPreset());
    }

    [Fact]
    public void MatchPreset_ReturnsCustom_ForNonStandardCombination()
    {
        Assert.Equal(RenderPreset.Custom, new RenderPolicy(false, true, true).MatchPreset());
        Assert.Equal(RenderPreset.Custom, new RenderPolicy(true, false, true).MatchPreset());
        Assert.Equal(RenderPreset.Custom, new RenderPolicy(false, false, true).MatchPreset());
    }
}
