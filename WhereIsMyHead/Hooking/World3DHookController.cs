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
    private bool installing;
    private bool faulted;
    private bool disposed;

    [ThreadStatic]
    private static bool reentrancyGuard;

    public World3DHookController(PluginLogBuffer? activity = null)
    {
        this.diagnostics = new HookDiagnosticsTracker("World3D",
            new(InstallState.NotScanned, PolicyState.Enabled, DiagnosticCode.None), activity);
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
            // 동시에 들어온 두 번째 호출이 같은 주소에 훅을 하나 더 만들지 않게 한다.
            if (this.disposed || this.hook is not null || this.installing)
                return;
            this.installing = true;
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
                        InstallState = InstallState.Resolved,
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
            if (this.disposed)
                return;

            this.ResetObservationCore();
        }
    }

    public bool RecoverQuarantined()
    {
        lock (this.gate)
        {
            // 정상(Armed/관찰 중)이거나 설치 실패 상태는 건드리지 않고, 런타임 격리만 지역 이동 때 재시도한다.
            if (this.disposed || (!this.faulted && !this.diagnostics.Status.IsRuntimeQuarantined))
                return false;

            this.ResetObservationCore();
            return true;
        }
    }

    private void ResetObservationCore()
    {
        this.faulted = false;
        this.observation.Reset();
        this.diagnostics.SetStatus(this.diagnostics.Status with
        {
            InstallState = this.hook is null ? InstallState.NotScanned : InstallState.Resolved,
            DiagnosticCode = DiagnosticCode.None,
        });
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
        var originalInvoked = false;

        try
        {
            var threadId = NativeMethods.GetCurrentThreadId();
            var useClearOnly = false;
            lock (this.gate)
            {
                // 해제 중이거나 격리된 훅은 관찰 상태를 덮어쓰지 않고 차단 없이 원본만 호출한다.
                if (!this.disposed && !this.faulted)
                {
                    this.diagnostics.RecordCall();
                    this.observation.Record(threadId, (nuint)manager, reentered);
                    var installState = this.observation.DecideInstallState();
                    var code = this.observation.DiagnosticCode;
                    var codeChanged = code != this.diagnostics.Status.DiagnosticCode;
                    this.diagnostics.SetStatus(this.diagnostics.Status with
                    {
                        InstallState = installState,
                        DiagnosticCode = code,
                    });

                    // 관찰 오류는 새로 생기거나 바뀔 때만 기록해 렌더 호출마다 문자열을 만들지 않는다.
                    if (codeChanged && code != DiagnosticCode.None)
                        this.diagnostics.RecordError(code, $"Runtime observation: {code}");

                    useClearOnly = manager != null && this.diagnostics.Status.ShouldUseWorld3DClearOnly;
                }
            }

            // 차단하지 않는 호출도 관찰 전용 guard를 거쳐, 바깥 호출이 켠 차단을 중첩 호출 동안 잠시 푼다.
            using var guard = new ManagerFlagGuard(manager, useClearOnly, unchecked((int)threadId));
            // arm=true의 guard 생성이 끝났으면 실제 필드 쓰기가 완료된 상태다.
            if (useClearOnly)
            {
                lock (this.gate)
                    this.diagnostics.RecordSuppression();
            }

            originalInvoked = true;
            this.original?.Invoke(manager);
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.DetourException, ex);
            if (!originalInvoked)
                this.original?.Invoke(manager);
        }
        finally
        {
            // 중첩 호출이 끝나도 바깥 호출의 재진입 표시는 유지한다.
            reentrancyGuard = reentered;
        }
    }

    private void Quarantine(DiagnosticCode code, Exception ex)
    {
        lock (this.gate)
        {
            if (code == DiagnosticCode.DetourException)
                this.faulted = true;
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
