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
            if (this.disposed || this.hook is not null)
                return;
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

            lock (this.gate)
            {
                if (this.disposed)
                {
                    localHook.Dispose();
                    return;
                }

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
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.CreateHookFailed, ex);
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
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                InstallState = this.hook is null ? InstallState.NotScanned : InstallState.Armed,
                DiagnosticCode = DiagnosticCode.None,
            });
        }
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
        try
        {
            bool skip;
            lock (this.gate)
            {
                if (this.disposed)
                {
                    this.original?.Invoke(uiModule);
                    return;
                }

                this.diagnostics.RecordCall();
                this.diagnostics.SetStatus(this.diagnostics.Status with
                {
                    InstallState = InstallState.Armed,
                    DiagnosticCode = DiagnosticCode.None,
                });
                skip = this.diagnostics.Status.ShouldSkipGame2DUiDraw;
            }

            if (!skip)
                this.original?.Invoke(uiModule);
            else
            {
                lock (this.gate)
                    this.diagnostics.RecordSuppression();
            }
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.DetourException, ex);
            this.original?.Invoke(uiModule);
        }
    }

    private void Quarantine(DiagnosticCode code, Exception ex)
    {
        lock (this.gate)
        {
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
