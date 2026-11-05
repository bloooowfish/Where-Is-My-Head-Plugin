using System;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Hooking;

internal sealed unsafe class World3DHookController : IRenderHookController, IDisposable
{
    private readonly object gate = new();
    private readonly HookDiagnosticsTracker diagnostics;
    private readonly World3DObservation observation = new();
    private Hook<Manager.Delegates.Render>? hook;
    private Manager.Delegates.Render? detour;
    private Manager.Delegates.Render? original;
    private bool disposed;

    [ThreadStatic]
    private static bool reentrancyGuard;

    public World3DHookController(PluginLogBuffer? activity = null)
    {
        this.diagnostics = new HookDiagnosticsTracker("World3D",
            new(InstallState.NotScanned, PolicyState.DisabledByPolicy, DiagnosticCode.None), activity);
    }

    public HookStatus Status
    {
        get { lock (this.gate) return this.diagnostics.Status; }
    }

    public RenderPolicy Policy { get; private set; } = RenderPolicy.Default;

    public string ResolverDiagnostics
    {
        get { lock (this.gate) return this.diagnostics.ResolverDiagnostics; }
    }

    public HookDiagnosticsSnapshot Diagnostics
    {
        get { lock (this.gate) return this.diagnostics.Snapshot(this.observation.ObservationCount, World3DObservation.ArmCallThreshold); }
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
            // 주소와 호출 규약은 Dalamud가 제공하는 FFXIVClientStructs 정의를 따른다.
            var decision = InternalHookSupport.ValidateFunctionPointer(
                (nint)Manager.MemberFunctionPointers.Render, PluginServices.SigScanner, "Manager.Render");
            lock (this.gate)
                this.diagnostics.RecordResolver(decision.Diagnostics);
            PluginServices.Log.Information("World3D resolver: {Diagnostics}", decision.Diagnostics);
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

            var localDetour = new Manager.Delegates.Render(this.Detour);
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
                    InstallState = InstallState.Resolved,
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
            this.Policy = policy;
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                PolicyState = policy.World3DEnabled ? PolicyState.Enabled : PolicyState.DisabledByPolicy,
            });
        }
    }

    public void ResetObservation()
    {
        lock (this.gate)
        {
            this.observation.Reset();
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                InstallState = this.hook is null ? InstallState.NotScanned : InstallState.Resolved,
                DiagnosticCode = DiagnosticCode.None,
            });
        }
    }

    public void Dispose()
    {
        Hook<Manager.Delegates.Render>? localHook;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            this.Policy = RenderPolicy.AllEnabled;
            this.diagnostics.SetStatus(this.diagnostics.Status with { PolicyState = PolicyState.Enabled });
            localHook = this.hook;
            this.hook = null;
        }

        localHook?.Dispose();
    }

    private void Detour(Manager* manager)
    {
        var reentered = reentrancyGuard;
        reentrancyGuard = true;

        try
        {
            bool useClearOnly;
            lock (this.gate)
            {
                if (this.disposed)
                {
                    this.original?.Invoke(manager);
                    return;
                }

                this.diagnostics.RecordCall();
                this.observation.Record(NativeMethods.GetCurrentThreadId(), (nuint)manager, reentered);
                var installState = this.observation.DecideInstallState();
                this.diagnostics.SetStatus(this.diagnostics.Status with
                {
                    InstallState = installState,
                    DiagnosticCode = this.observation.DiagnosticCode,
                });

                if (this.observation.DiagnosticCode != DiagnosticCode.None)
                    this.diagnostics.RecordError(this.observation.DiagnosticCode,
                        $"Runtime observation: {this.observation.DiagnosticCode}");

                useClearOnly = manager != null && this.diagnostics.Status.ShouldUseWorld3DClearOnly;
            }

            using var guard = new ManagerFlagGuard(manager, useClearOnly);
            // arm=true의 guard 생성이 끝났으면 실제 필드 쓰기가 완료된 상태다.
            if (useClearOnly)
            {
                lock (this.gate)
                    this.diagnostics.RecordSuppression();
            }
            this.original?.Invoke(manager);
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.DetourException, ex);
            this.original?.Invoke(manager);
        }
        finally
        {
            reentrancyGuard = false;
        }
    }

    private void Quarantine(DiagnosticCode code, Exception ex)
    {
        lock (this.gate)
        {
            if (this.diagnostics.RecordError(code, $"{ex.GetType().Name}: {ex.Message}"))
                PluginServices.Log.Error(ex, "World3D hook quarantined: {Code}", code);
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                InstallState = InstallState.Quarantined,
                DiagnosticCode = code,
            });
        }
    }
}
