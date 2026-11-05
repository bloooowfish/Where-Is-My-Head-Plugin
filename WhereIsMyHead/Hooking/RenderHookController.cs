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

    public void InstallIfNeeded()
    {
        this.World3D.InstallIfNeeded();
        this.Game2DUi.InstallIfNeeded();
        this.WorldSpaceUi.InstallIfNeeded();
    }

    public void SetPolicy(RenderPolicy policy)
    {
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

    public void Dispose()
    {
        this.WorldSpaceUi.Dispose();
        this.Game2DUi.Dispose();
        this.World3D.Dispose();
    }
}
