using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class RenderControlTests
{
    [Fact]
    public void Set_WhenSavedDiffersFromRuntime_ChangesOnlyRequestedArea()
    {
        // 자동 적용을 끈 재로그인 직후: 저장값은 모두 OFF, 런타임은 모두 ON.
        using var fixture = new Fixture(saved: new(false, false, false), runtime: RenderPolicy.AllEnabled);

        fixture.Control.Set(RenderArea.World3D, false, "test");

        Assert.Equal(new RenderPolicy(true, true, false), fixture.Control.RuntimePolicy);
        Assert.Equal(PolicyState.Enabled, fixture.Hooks.Game2DUi.Status.PolicyState);
        Assert.Equal(PolicyState.Enabled, fixture.Hooks.WorldSpaceUi.Status.PolicyState);
        Assert.Equal(PolicyState.DisabledByPolicy, fixture.Hooks.World3D.Status.PolicyState);
        Assert.Equal(new RenderPolicy(false, false, false), fixture.Control.SavedPolicy);
        Assert.Equal(1, fixture.SaveCount);
        Assert.EndsWith("3D world OFF requested (test).", fixture.LastLog);
    }

    [Fact]
    public void Set_UpdatesSavedValueForRequestedAreaOnly()
    {
        using var fixture = new Fixture(saved: new(true, false, false), runtime: new(true, false, false));

        fixture.Control.Set(RenderArea.WorldSpaceUi, true, "test");

        Assert.Equal(new RenderPolicy(true, true, false), fixture.Control.SavedPolicy);
        Assert.Equal(new RenderPolicy(true, true, false), fixture.Control.RuntimePolicy);
    }

    [Fact]
    public void Toggle_FlipsRuntimeStateNotSavedState()
    {
        // 저장값은 3D OFF지만 런타임은 ON: 화면에 보이는 ON을 끈다.
        using var fixture = new Fixture(saved: new(true, true, false), runtime: RenderPolicy.AllEnabled);

        var enabled = fixture.Control.Toggle(RenderArea.World3D, "test");

        Assert.False(enabled);
        Assert.False(fixture.Control.RuntimePolicy.World3DEnabled);
        Assert.False(fixture.Control.SavedPolicy.World3DEnabled);
        Assert.Equal(1, fixture.SaveCount);
    }

    [Fact]
    public void Toggle_WhenRuntimeOffAndSavedOn_TurnsOn()
    {
        using var fixture = new Fixture(saved: new(true, true, true), runtime: new(true, true, false));

        var enabled = fixture.Control.Toggle(RenderArea.World3D, "test");

        Assert.True(enabled);
        Assert.True(fixture.Control.RuntimePolicy.World3DEnabled);
        Assert.True(fixture.Control.SavedPolicy.World3DEnabled);
    }

    [Theory]
    [InlineData(true, "All rendering ON requested (test).")]
    [InlineData(false, "All rendering OFF requested (test).")]
    public void SetAll_UpdatesSavedRuntimeAndLog(bool enabled, string expectedLog)
    {
        using var fixture = new Fixture(saved: new(!enabled, enabled, !enabled), runtime: new(enabled, !enabled, enabled));

        fixture.Control.SetAll(enabled, "test");

        var expected = new RenderPolicy(enabled, enabled, enabled);
        Assert.Equal(expected, fixture.Control.SavedPolicy);
        Assert.Equal(expected, fixture.Control.RuntimePolicy);
        Assert.Equal(1, fixture.SaveCount);
        Assert.EndsWith(expectedLog, fixture.LastLog);
    }

    [Fact]
    public void ApplySaved_CopiesSavedPolicyToRuntimeWithoutSaving()
    {
        using var fixture = new Fixture(saved: new(false, true, false), runtime: RenderPolicy.AllEnabled);

        fixture.Control.ApplySaved("test");

        Assert.Equal(new RenderPolicy(false, true, false), fixture.Control.RuntimePolicy);
        Assert.Equal(PolicyState.DisabledByPolicy, fixture.Hooks.Game2DUi.Status.PolicyState);
        Assert.Equal(0, fixture.SaveCount);
        Assert.EndsWith("Saved rendering settings requested (test).", fixture.LastLog);
    }

    private sealed class Fixture : System.IDisposable
    {
        private readonly PluginLogBuffer log = new();

        public Fixture(RenderPolicy saved, RenderPolicy runtime)
        {
            var configuration = new Configuration
            {
                Game2DUiEnabled = saved.Game2DUiEnabled,
                WorldSpaceUiEnabled = saved.WorldSpaceUiEnabled,
                World3DEnabled = saved.World3DEnabled,
            };
            this.Hooks = new RenderHookController();
            this.Hooks.SetPolicy(runtime);
            this.Control = new RenderControl(configuration, this.Hooks, this.log, () => this.SaveCount++);
        }

        public RenderHookController Hooks { get; }

        public RenderControl Control { get; }

        public int SaveCount { get; private set; }

        public string LastLog => this.log.Snapshot(1).Lines[0];

        public void Dispose() => this.Hooks.Dispose();
    }
}
