using System;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Hooking;

internal sealed class RenderHookController : IRenderHookController, IDisposable
{
    private readonly object policyGate = new();
    private readonly Action<HookStatus> world3DStatusHandler;
    private readonly Action<HookStatus> game2DStatusHandler;
    private readonly Action<HookStatus> worldSpaceStatusHandler;
    private RenderPolicy policy = RenderPolicy.Default;

    public RenderHookController(PluginLogBuffer? activity = null)
    {
        this.World3D = new World3DHookController(activity);
        this.Game2DUi = new Game2DUiHookController(activity);
        this.WorldSpaceUi = new WorldSpaceUiHookController(activity);

        this.world3DStatusHandler = status => this.StatusChanged?.Invoke(RenderArea.World3D, status);
        this.game2DStatusHandler = status => this.StatusChanged?.Invoke(RenderArea.Game2DUi, status);
        this.worldSpaceStatusHandler = status => this.StatusChanged?.Invoke(RenderArea.WorldSpaceUi, status);

        this.World3D.StatusChanged += this.world3DStatusHandler;
        this.Game2DUi.StatusChanged += this.game2DStatusHandler;
        this.WorldSpaceUi.StatusChanged += this.worldSpaceStatusHandler;
    }

    public event Action<RenderArea, HookStatus>? StatusChanged;

    public World3DHookController World3D { get; }
    public Game2DUiHookController Game2DUi { get; }
    public WorldSpaceUiHookController WorldSpaceUi { get; }

    // 마지막으로 적용한 런타임 정책. 각 컨트롤러의 PolicyState와 같은 값을 가진다.
    public RenderPolicy Policy
    {
        get { lock (this.policyGate) return this.policy; }
    }

    public void InstallIfNeeded()
    {
        this.World3D.InstallIfNeeded();
        this.Game2DUi.InstallIfNeeded();
        this.WorldSpaceUi.InstallIfNeeded();
    }

    public void SetPolicy(RenderPolicy policy)
    {
        HookStatus prevW3, nextW3;
        HookStatus prevG2, nextG2;
        HookStatus prevWs, nextWs;
        bool chW3, chG2, chWs;

        // 정책 값과 3개 컨트롤러 상태를 원자적으로 갱신하고, 이벤트는 잠금 밖에서 보낸다.
        lock (this.policyGate)
        {
            this.policy = policy;
            chW3 = this.World3D.SetPolicyCore(policy, out prevW3, out nextW3);
            chG2 = this.Game2DUi.SetPolicyCore(policy, out prevG2, out nextG2);
            chWs = this.WorldSpaceUi.SetPolicyCore(policy, out prevWs, out nextWs);
        }

        if (chW3)
            this.World3D.RaiseStatusChanged(prevW3, nextW3);
        if (chG2)
            this.Game2DUi.RaiseStatusChanged(prevG2, nextG2);
        if (chWs)
            this.WorldSpaceUi.RaiseStatusChanged(prevWs, nextWs);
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
        this.WorldSpaceUi.StatusChanged -= this.worldSpaceStatusHandler;
        this.Game2DUi.StatusChanged -= this.game2DStatusHandler;
        this.World3D.StatusChanged -= this.world3DStatusHandler;

        this.WorldSpaceUi.Dispose();
        this.Game2DUi.Dispose();
        this.World3D.Dispose();
    }
}
