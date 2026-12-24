using System;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Hooking;

internal sealed class RenderHookController : IRenderHookController, IDisposable
{
    public RenderHookController(PluginLogBuffer? activity = null)
    {
        this.World3D = new World3DHookController(activity);
        this.Game2DUi = new Game2DUiHookController(activity);
        this.WorldSpaceUi = new WorldSpaceUiHookController(activity);
    }

    public World3DHookController World3D { get; }
    public Game2DUiHookController Game2DUi { get; }
    public WorldSpaceUiHookController WorldSpaceUi { get; }

    // 마지막으로 적용한 런타임 정책. 각 컨트롤러의 PolicyState와 같은 값을 가진다.
    public RenderPolicy Policy { get; private set; } = RenderPolicy.Default;

    public void InstallIfNeeded()
    {
        this.World3D.InstallIfNeeded();
        this.Game2DUi.InstallIfNeeded();
        this.WorldSpaceUi.InstallIfNeeded();
    }

    public void SetPolicy(RenderPolicy policy)
    {
        this.Policy = policy;
        this.World3D.SetPolicy(policy);
        this.Game2DUi.SetPolicy(policy);
        this.WorldSpaceUi.SetPolicy(policy);
    }

    public void ResetObservation()
    {
        this.World3D.ResetObservation();
        this.Game2DUi.ResetObservation();
        this.WorldSpaceUi.ResetObservation();
    }

    public bool RecoverQuarantined()
    {
        var world3D = this.World3D.RecoverQuarantined();
        var game2D = this.Game2DUi.RecoverQuarantined();
        var worldSpace = this.WorldSpaceUi.RecoverQuarantined();
        return world3D || game2D || worldSpace;
    }

    public void Dispose()
    {
        this.WorldSpaceUi.Dispose();
        this.Game2DUi.Dispose();
        this.World3D.Dispose();
    }
}
