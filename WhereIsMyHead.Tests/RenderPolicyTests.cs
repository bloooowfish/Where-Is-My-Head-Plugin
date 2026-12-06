using Xunit;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Tests;

public sealed class RenderPolicyTests
{
    [Fact]
    public void DefaultPolicy_MatchesExistingMonitorDefaults()
    {
        var policy = RenderPolicy.Default;

        Assert.True(policy.Game2DUiEnabled);
        Assert.False(policy.WorldSpaceUiEnabled);
        Assert.False(policy.World3DEnabled);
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
}
