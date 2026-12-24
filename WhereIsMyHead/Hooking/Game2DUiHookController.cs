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
                lock (this.gate)
                {
                    this.diagnostics.SetStatus(this.diagnostics.Status with
                    {
                        InstallState = decision.State,
                        DiagnosticCode = decision.DiagnosticCode,
                    });
                    this.diagnostics.RecordError(decision.DiagnosticCode, decision.Diagnostics);
                }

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
                    this.diagnostics.SetStatus(this.diagnostics.Status with
                    {
                        InstallState = InstallState.Armed,
                        DiagnosticCode = DiagnosticCode.None,
                    });
                }
            }

            if (disposeAfterUnlock)
                localHook.Dispose();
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
        lock (this.gate)
        {
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                PolicyState = policy.Game2DUiEnabled ? PolicyState.Enabled : PolicyState.DisabledByPolicy,
            });
        }
    }

    public void ResetObservation()
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.ResetObservationCore();
        }
    }

    public bool RecoverQuarantined()
    {
        lock (this.gate)
        {
            // 정상(Armed)이거나 설치 실패 상태는 건드리지 않고, 런타임 격리만 지역 이동 때 재시도한다.
            if (this.disposed || (!this.faulted && !this.diagnostics.Status.IsRuntimeQuarantined))
                return false;

            this.ResetObservationCore();
            return true;
        }
    }

    private void ResetObservationCore()
    {
        this.faulted = false;
        this.diagnostics.SetStatus(this.diagnostics.Status with
        {
            InstallState = this.hook is null ? InstallState.NotScanned : InstallState.Armed,
            DiagnosticCode = DiagnosticCode.None,
        });
    }

    public void Dispose()
    {
        Hook<UIModule.Delegates.Draw2D>? localHook;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            this.diagnostics.SetStatus(this.diagnostics.Status with { PolicyState = PolicyState.Enabled });
            localHook = this.hook;
            this.hook = null;
        }

        localHook?.Dispose();
    }

    private void Detour(UIModule* uiModule)
    {
        var originalInvoked = false;
        try
        {
            var skip = false;
            lock (this.gate)
            {
                // 해제 중이거나 격리된 훅은 상태를 덮어쓰지 않고 원본만 호출한다.
                if (!this.disposed && !this.faulted)
                {
                    this.diagnostics.RecordCall();
                    this.diagnostics.SetStatus(this.diagnostics.Status with
                    {
                        InstallState = InstallState.Armed,
                        DiagnosticCode = DiagnosticCode.None,
                    });
                    skip = this.diagnostics.Status.ShouldSkipGame2DUiDraw;
                    if (skip)
                        this.diagnostics.RecordSuppression();
                }
            }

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
        lock (this.gate)
        {
            if (code == DiagnosticCode.DetourException)
                this.faulted = true;
            if (this.diagnostics.RecordError(code, $"{ex.GetType().Name}: {ex.Message}"))
                PluginServices.Log.Error(ex, "Game2DUI hook quarantined: {Code}", code);
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                InstallState = InstallState.Quarantined,
                DiagnosticCode = code,
            });
        }
    }
}
