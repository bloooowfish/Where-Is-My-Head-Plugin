using System;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Hooking;

internal sealed unsafe class Game2DUiHookController : IRenderHookController, IDisposable
{
    private readonly object gate = new();
    private readonly HookDiagnosticsTracker diagnostics;
    private Hook<UIModule.Delegates.Draw2D>? hook;
    private UIModule.Delegates.Draw2D? detour;
    private UIModule.Delegates.Draw2D? original;
    private bool installing;
    private bool faulted;
    private bool disposed;

    public Game2DUiHookController(PluginLogBuffer? activity = null)
    {
        this.diagnostics = new HookDiagnosticsTracker("Game2DUI",
            new(InstallState.NotScanned, PolicyState.Enabled, DiagnosticCode.None), activity);
    }

    public event Action<HookStatus>? StatusChanged;

    public HookStatus Status
    {
        get { lock (this.gate) return this.diagnostics.Status; }
    }

    public string ResolverDiagnostics
    {
        get { lock (this.gate) return this.diagnostics.ResolverDiagnostics; }
    }

    public HookDiagnosticsSnapshot Diagnostics
    {
        get { lock (this.gate) return this.diagnostics.Snapshot(); }
    }

    public void InstallIfNeeded()
    {
        lock (this.gate)
        {
            // 동시에 들어온 두 번째 호출이 같은 주소에 훅을 하나 더 만들지 않게 한다.
            if (this.disposed || this.hook is not null || this.installing)
                return;
            this.installing = true;
        }

        try
        {
            // UIModule wrapper의 주소와 this 타입을 라이브러리 정의 그대로 사용한다.
            var decision = InternalHookSupport.ValidateFunctionPointer(
                (nint)UIModule.MemberFunctionPointers.Draw2D, PluginServices.SigScanner, "UIModule.Draw2D");
            lock (this.gate)
                this.diagnostics.RecordResolver(decision.Diagnostics);
            PluginServices.Log.Information("Game2DUI resolver: {Diagnostics}", decision.Diagnostics);
            if (decision.State != InstallState.Resolved || decision.Address == 0)
            {
                HookStatus failPrev;
                HookStatus failNext;
                lock (this.gate)
                {
                    failPrev = this.diagnostics.Status;
                    failNext = failPrev with
                    {
                        InstallState = decision.State,
                        DiagnosticCode = decision.DiagnosticCode,
                    };
                    this.diagnostics.SetStatus(failNext);
                    this.diagnostics.RecordError(decision.DiagnosticCode, decision.Diagnostics);
                }

                this.RaiseStatusChanged(failPrev, failNext);
                return;
            }

            var localDetour = new UIModule.Delegates.Draw2D(this.Detour);
            var localHook = PluginServices.Interop.HookFromAddress(decision.Address, localDetour);
            var localOriginal = localHook.Original;
            try
            {
                localHook.Enable();
            }
            catch (Exception ex)
            {
                localHook.Dispose();
                this.Quarantine(DiagnosticCode.EnableHookFailed, ex);
                return;
            }

            var disposeAfterUnlock = false;
            HookStatus prev = default;
            HookStatus next = default;
            lock (this.gate)
            {
                if (this.disposed)
                {
                    // 설치 도중 해제되었다면 훅을 버린다. Dispose()와 같이 잠금 밖에서 해제한다.
                    disposeAfterUnlock = true;
                }
                else
                {
                    this.detour = localDetour;
                    this.hook = localHook;
                    this.original = localOriginal;
                    prev = this.diagnostics.Status;
                    next = prev with
                    {
                        InstallState = InstallState.Armed,
                        DiagnosticCode = DiagnosticCode.None,
                    };
                    this.diagnostics.SetStatus(next);
                }
            }

            if (disposeAfterUnlock)
                localHook.Dispose();
            else
                this.RaiseStatusChanged(prev, next);
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.CreateHookFailed, ex);
        }
        finally
        {
            lock (this.gate)
                this.installing = false;
        }
    }

    public void SetPolicy(RenderPolicy policy)
    {
        if (this.SetPolicyCore(policy, out var prev, out var next))
            this.RaiseStatusChanged(prev, next);
    }

    internal bool SetPolicyCore(RenderPolicy policy, out HookStatus prev, out HookStatus next)
    {
        lock (this.gate)
        {
            prev = this.diagnostics.Status;
            next = prev with
            {
                PolicyState = policy.Game2DUiEnabled ? PolicyState.Enabled : PolicyState.DisabledByPolicy,
            };
            this.diagnostics.SetStatus(next);
            return prev != next;
        }
    }

    public void ResetObservation()
    {
        HookStatus prev;
        HookStatus next;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            (prev, next) = this.ResetObservationCore();
        }

        this.RaiseStatusChanged(prev, next);
    }

    public bool RecoverQuarantined()
    {
        HookStatus prev;
        HookStatus next;
        lock (this.gate)
        {
            // 정상(Armed)이거나 설치 실패 상태는 건드리지 않고, 런타임 격리만 지역 이동 때 재시도한다.
            if (this.disposed || (!this.faulted && !this.diagnostics.Status.IsRuntimeQuarantined))
                return false;

            (prev, next) = this.ResetObservationCore();
        }

        this.RaiseStatusChanged(prev, next);
        return true;
    }

    private (HookStatus Prev, HookStatus Next) ResetObservationCore()
    {
        this.faulted = false;
        var prev = this.diagnostics.Status;
        var next = prev with
        {
            InstallState = this.hook is null ? InstallState.NotScanned : InstallState.Armed,
            DiagnosticCode = DiagnosticCode.None,
        };
        this.diagnostics.SetStatus(next);
        return (prev, next);
    }

    public void Dispose()
    {
        Hook<UIModule.Delegates.Draw2D>? localHook;
        HookStatus prev;
        HookStatus next;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            prev = this.diagnostics.Status;
            next = prev with { PolicyState = PolicyState.Enabled };
            this.diagnostics.SetStatus(next);
            localHook = this.hook;
            this.hook = null;
        }

        this.RaiseStatusChanged(prev, next);
        localHook?.Dispose();
    }

    private void Detour(UIModule* uiModule)
    {
        var originalInvoked = false;
        try
        {
            var skip = false;
            HookStatus prev = default;
            HookStatus next = default;
            lock (this.gate)
            {
                // 해제 중이거나 격리된 훅은 상태를 덮어쓰지 않고 원본만 호출한다.
                if (!this.disposed && !this.faulted)
                {
                    this.diagnostics.RecordCall();
                    prev = this.diagnostics.Status;
                    next = prev with
                    {
                        InstallState = InstallState.Armed,
                        DiagnosticCode = DiagnosticCode.None,
                    };
                    this.diagnostics.SetStatus(next);
                    skip = next.ShouldSkipGame2DUiDraw;
                    if (skip)
                        this.diagnostics.RecordSuppression();
                }
            }

            this.RaiseStatusChanged(prev, next);

            if (!skip)
            {
                originalInvoked = true;
                this.original?.Invoke(uiModule);
            }
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.DetourException, ex);
            if (!originalInvoked)
                this.original?.Invoke(uiModule);
        }
    }

    private void Quarantine(DiagnosticCode code, Exception ex)
    {
        HookStatus prev;
        HookStatus next;
        lock (this.gate)
        {
            if (code == DiagnosticCode.DetourException)
                this.faulted = true;
            if (this.diagnostics.RecordError(code, $"{ex.GetType().Name}: {ex.Message}"))
                PluginServices.Log.Error(ex, "Game2DUI hook quarantined: {Code}", code);
            prev = this.diagnostics.Status;
            next = prev with
            {
                InstallState = InstallState.Quarantined,
                DiagnosticCode = code,
            };
            this.diagnostics.SetStatus(next);
        }

        this.RaiseStatusChanged(prev, next);
    }

    internal void RaiseStatusChanged(HookStatus previous, HookStatus current)
    {
        if (previous == current)
            return;

        var handler = this.StatusChanged;
        if (handler is null)
            return;

        try
        {
            handler(current);
        }
        catch
        {
            // Listener faults must never quarantine a healthy render hook.
        }
    }
}
