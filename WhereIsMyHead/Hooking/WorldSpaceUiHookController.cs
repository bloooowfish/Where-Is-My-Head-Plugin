using System;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Hooking;

[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal delegate byte WorldSpaceUiUpdateDelegate(nint ui3DModule);

internal sealed unsafe class WorldSpaceUiHookController : IRenderHookController, IDisposable
{
    private const int NameplateCountOffset = 0x14CD8;
    private const int AllianceCountOffset = 0x14E70;
    private const int PartyCountOffset = 0x15348;
    private const int TargetCountOffset = 0x15570;
    private const int TargetPtrOffset = 0x15578;
    private const int UnknownCountOffset = 0x15E80;
    private const int FieldMarkerBaseOffset = 0x17444;
    private const int FieldMarkerStride = 0x20;
    private const int FieldMarkerCountOffset = 0x17428;
    private const int FieldMarkerCursorOffset = 0x1742C;
    private const int FieldMarkerCount = 8;

    private readonly object gate = new();
    private readonly HookDiagnosticsTracker diagnostics;
    private Hook<WorldSpaceUiUpdateDelegate>? hook;
    private WorldSpaceUiUpdateDelegate? detour;
    private WorldSpaceUiUpdateDelegate? original;
    private bool installing;
    private bool faulted;
    private bool disposed;

    public WorldSpaceUiHookController(PluginLogBuffer? activity = null)
    {
        this.diagnostics = new HookDiagnosticsTracker("WorldSpaceUI",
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
            var decision = WorldSpaceUiCandidateResolver.Resolve(PluginServices.SigScanner);
            lock (this.gate)
                this.diagnostics.RecordResolver(decision.Diagnostics);
            PluginServices.Log.Information("WorldSpaceUI resolver: {Diagnostics}", decision.Diagnostics);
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

            var localDetour = new WorldSpaceUiUpdateDelegate(this.Detour);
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
                PolicyState = policy.WorldSpaceUiEnabled ? PolicyState.Enabled : PolicyState.DisabledByPolicy,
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
        Hook<WorldSpaceUiUpdateDelegate>? localHook;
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

    private byte Detour(nint ui3DModule)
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
                    skip = this.diagnostics.Status.ShouldSkipWorldSpaceUiUpdate;
                    if (skip && ui3DModule != 0)
                        this.diagnostics.RecordSuppression();
                }
            }

            if (!skip)
            {
                originalInvoked = true;
                return this.original?.Invoke(ui3DModule) ?? 0;
            }

            ResetWorldSpaceUiState(ui3DModule);
            return 0;
        }
        catch (Exception ex)
        {
            this.Quarantine(DiagnosticCode.DetourException, ex);
            return originalInvoked ? (byte)0 : this.original?.Invoke(ui3DModule) ?? 0;
        }
    }

    private static void ResetWorldSpaceUiState(nint ui3DModule)
    {
        if (ui3DModule == 0)
            return;

        var baseAddress = (byte*)ui3DModule;
        ZeroDword(baseAddress, NameplateCountOffset);
        ZeroDword(baseAddress, AllianceCountOffset);
        ZeroDword(baseAddress, PartyCountOffset);
        ZeroDword(baseAddress, TargetCountOffset);
        *(ulong*)(baseAddress + TargetPtrOffset) = 0;
        ZeroDword(baseAddress, UnknownCountOffset);
        ZeroDword(baseAddress, FieldMarkerCountOffset);
        ZeroDword(baseAddress, FieldMarkerCursorOffset);

        for (var i = 0; i < FieldMarkerCount; i++)
            *(baseAddress + FieldMarkerBaseOffset + (FieldMarkerStride * i)) = 0;
    }

    private static void ZeroDword(byte* baseAddress, int offset) =>
        *(uint*)(baseAddress + offset) = 0;

    private void Quarantine(DiagnosticCode code, Exception ex)
    {
        lock (this.gate)
        {
            if (code == DiagnosticCode.DetourException)
                this.faulted = true;
            if (this.diagnostics.RecordError(code, $"{ex.GetType().Name}: {ex.Message}"))
                PluginServices.Log.Error(ex, "WorldSpaceUI hook quarantined: {Code}", code);
            this.diagnostics.SetStatus(this.diagnostics.Status with
            {
                InstallState = InstallState.Quarantined,
                DiagnosticCode = code,
            });
        }
    }
}
