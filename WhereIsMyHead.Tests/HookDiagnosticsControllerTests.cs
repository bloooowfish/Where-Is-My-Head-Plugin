using System;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI;
using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed unsafe class HookDiagnosticsControllerTests
{
    [Fact]
    public void Game2D_CountsActualEntriesAndSkippedBranchesAcrossObservationReset()
    {
        using var controller = new Game2DUiHookController();
        var draw = typeof(Game2DUiHookController).GetMethod("Detour", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<UIModule.Delegates.Draw2D>(controller);

        draw(null);
        Assert.Equal(1, controller.Diagnostics.CallCount);
        Assert.Equal(0, controller.Diagnostics.SuppressionCount);
        controller.SetPolicy(new(false, true, true));
        Assert.Equal(0, controller.Diagnostics.SuppressionCount);
        draw(null);
        controller.ResetObservation();

        var snapshot = controller.Diagnostics;
        Assert.Equal(2, snapshot.CallCount);
        Assert.Equal(1, snapshot.SuppressionCount);
        Assert.NotNull(snapshot.LastCallUtc);
        Assert.NotNull(snapshot.LastSuppressionUtc);
        Assert.Equal(0u, snapshot.ObservationTarget);
    }

    [Fact]
    public void WorldSpace_DoesNotCountNullResetAsSuppression()
    {
        using var controller = new WorldSpaceUiHookController();
        var update = typeof(WorldSpaceUiHookController).GetMethod("Detour", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<WorldSpaceUiUpdateDelegate>(controller);
        var memory = (UI3DModule*)NativeMemory.AllocZeroed((nuint)sizeof(UI3DModule));
        try
        {
            controller.SetPolicy(new(true, false, true));
            update(0);
            Assert.Equal(1, controller.Diagnostics.CallCount);
            Assert.Equal(0, controller.Diagnostics.SuppressionCount);
            memory->SortedObjectInfoCount = 10;
            update((nint)memory);
            Assert.Equal(0, memory->SortedObjectInfoCount);
            controller.ResetObservation();
            Assert.Equal(2, controller.Diagnostics.CallCount);
            Assert.Equal(1, controller.Diagnostics.SuppressionCount);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void World3D_CountsAppliedGuardsAndRetainsObservationErrorAfterReset()
    {
        using var controller = new World3DHookController();
        var render = typeof(World3DHookController).GetMethod("Detour", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Manager.Delegates.Render>(controller);
        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            controller.SetPolicy(new(true, true, false));
            for (var i = 0; i < World3DObservation.ArmCallThreshold - 1; i++)
                render(memory);
            Assert.Equal(0, controller.Diagnostics.SuppressionCount);
            render(memory);
            Assert.Equal(1, controller.Diagnostics.SuppressionCount);
            Assert.False(memory->Is3DRenderingDisabled);
            Assert.Equal(World3DObservation.ArmCallThreshold, controller.Diagnostics.ObservationCount);

            controller.ResetObservation();
            Assert.Equal(0u, controller.Diagnostics.ObservationCount);
            Assert.Equal((long)World3DObservation.ArmCallThreshold, controller.Diagnostics.CallCount);
            render(null);
            Assert.Equal(DiagnosticCode.ManagerInstability, controller.Diagnostics.LastErrorCode);
            controller.ResetObservation();

            var snapshot = controller.Diagnostics;
            Assert.Equal(DiagnosticCode.None, snapshot.Status.DiagnosticCode);
            Assert.Equal(DiagnosticCode.ManagerInstability, snapshot.LastErrorCode);
            Assert.NotNull(snapshot.LastErrorMessage);
            Assert.NotNull(snapshot.LastErrorUtc);
            Assert.Equal(1, snapshot.SuppressionCount);
            Assert.Equal((long)World3DObservation.ArmCallThreshold + 1, snapshot.CallCount);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void Game2D_DetourExceptionKeepsQuarantineUntilObservationReset()
    {
        TestPluginLog.Install();
        using var controller = new Game2DUiHookController();
        var draw = CreateDetour<UIModule.Delegates.Draw2D>(controller);
        var originalCalls = 0;
        SetOriginal(controller, new UIModule.Delegates.Draw2D(_ =>
        {
            if (++originalCalls == 1)
                throw new InvalidOperationException("Simulated detour failure.");
        }));

        draw(null);
        Assert.Equal(1, originalCalls);
        Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);

        // 격리 중에는 OFF 정책이어도 원본을 그대로 그리고 상태를 Armed로 되돌리지 않는다.
        controller.SetPolicy(new(false, true, true));
        draw(null);
        Assert.Equal(2, originalCalls);
        Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);
        Assert.Equal(DiagnosticCode.DetourException, controller.Status.DiagnosticCode);
        Assert.Equal(0, controller.Diagnostics.SuppressionCount);

        controller.ResetObservation();
        draw(null);
        Assert.Equal(2, originalCalls);
        Assert.Equal(InstallState.Armed, controller.Status.InstallState);
        Assert.Equal(1, controller.Diagnostics.SuppressionCount);
    }

    [Fact]
    public void WorldSpace_DetourExceptionKeepsQuarantineUntilObservationReset()
    {
        TestPluginLog.Install();
        using var controller = new WorldSpaceUiHookController();
        var update = CreateDetour<WorldSpaceUiUpdateDelegate>(controller);
        var originalCalls = 0;
        SetOriginal(controller, new WorldSpaceUiUpdateDelegate(_ =>
        {
            if (++originalCalls == 1)
                throw new InvalidOperationException("Simulated detour failure.");
            return 1;
        }));

        controller.SetPolicy(new(true, true, true));
        Assert.Equal(0, update(0));
        Assert.Equal(1, originalCalls);

        controller.SetPolicy(new(true, false, true));
        Assert.Equal(1, update(0));
        Assert.Equal(2, originalCalls);
        Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);
        Assert.Equal(DiagnosticCode.DetourException, controller.Status.DiagnosticCode);

        controller.ResetObservation();
        Assert.Equal(0, update(0));
        Assert.Equal(2, originalCalls);
        Assert.Equal(InstallState.Armed, controller.Status.InstallState);
    }

    [Fact]
    public void World3D_DetourExceptionKeepsQuarantineUntilObservationReset()
    {
        TestPluginLog.Install();
        using var controller = new World3DHookController();
        var render = CreateDetour<Manager.Delegates.Render>(controller);
        var originalCalls = 0;
        SetOriginal(controller, new Manager.Delegates.Render(_ =>
        {
            if (++originalCalls == 1)
                throw new InvalidOperationException("Simulated detour failure.");
        }));
        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            render(memory);
            Assert.Equal(1, originalCalls);
            Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);

            controller.SetPolicy(new(true, true, false));
            // 관찰 기준치를 넘겨도 격리가 유지되어 3D 차단이 다시 무장되지 않는다.
            for (var i = 0; i < World3DObservation.ArmCallThreshold; i++)
                render(memory);
            Assert.Equal(1 + (int)World3DObservation.ArmCallThreshold, originalCalls);
            Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);
            Assert.Equal(DiagnosticCode.DetourException, controller.Status.DiagnosticCode);
            Assert.Equal(0, controller.Diagnostics.SuppressionCount);
            Assert.False(memory->Is3DRenderingDisabled);

            controller.ResetObservation();
            render(memory);
            Assert.Equal(InstallState.Resolved, controller.Status.InstallState);
            Assert.Equal(DiagnosticCode.None, controller.Status.DiagnosticCode);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void World3D_NestedRenderKeepsOuterReentrancyMarker()
    {
        using var controller = new World3DHookController();
        var render = CreateDetour<Manager.Delegates.Render>(controller);
        var marker = typeof(World3DHookController).GetField("reentrancyGuard", BindingFlags.Static | BindingFlags.NonPublic)!;
        var depth = 0;
        bool? markerAfterNested = null;
        SetOriginal(controller, new Manager.Delegates.Render(manager =>
        {
            if (depth++ != 0)
                return;

            render(manager);
            markerAfterNested = (bool)marker.GetValue(null)!;
        }));
        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            render(memory);

            Assert.True(markerAfterNested);
            Assert.False((bool)marker.GetValue(null)!);
            Assert.Equal(DiagnosticCode.ReentrancyDetected, controller.Status.DiagnosticCode);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void World3D_ObservationErrorIsRecordedOnceWhileUnchanged()
    {
        using var controller = new World3DHookController();
        var render = CreateDetour<Manager.Delegates.Render>(controller);

        render(null);
        var first = controller.Diagnostics.LastErrorUtc;
        render(null);

        Assert.Equal(DiagnosticCode.ManagerInstability, controller.Diagnostics.LastErrorCode);
        Assert.NotNull(first);
        Assert.Equal(first, controller.Diagnostics.LastErrorUtc);
    }

    [Fact]
    public void World3D_RecoverQuarantined_KeepsArmedStateAndImmediateSuppression()
    {
        using var controller = new World3DHookController();
        var render = CreateDetour<Manager.Delegates.Render>(controller);
        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        var differentMemory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            controller.SetPolicy(new(true, true, false));
            for (var i = 0; i < World3DObservation.ArmCallThreshold; i++)
                render(memory);

            Assert.Equal(InstallState.Armed, controller.Status.InstallState);
            Assert.Equal(1, controller.Diagnostics.SuppressionCount);

            Assert.False(controller.RecoverQuarantined());
            Assert.Equal(InstallState.Armed, controller.Status.InstallState);
            Assert.Equal(World3DObservation.ArmCallThreshold, controller.Diagnostics.ObservationCount);

            // 정상(Armed) 상태에서는 다음 호출에서 즉시 차단된다.
            render(memory);
            Assert.Equal(2, controller.Diagnostics.SuppressionCount);

            // 다른 Manager* 인스턴스가 들어오면 즉시 격리되고 플래그를 건드리지 않는다.
            var sawDisabledOnDifferentManager = false;
            SetOriginal(controller, new Manager.Delegates.Render(m =>
            {
                if (m == differentMemory)
                    sawDisabledOnDifferentManager = m->Is3DRenderingDisabled;
            }));
            render(differentMemory);
            Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);
            Assert.Equal(DiagnosticCode.ManagerInstability, controller.Status.DiagnosticCode);
            Assert.False(sawDisabledOnDifferentManager);
            Assert.False(differentMemory->Is3DRenderingDisabled);
            Assert.Equal(2, controller.Diagnostics.SuppressionCount);
        }
        finally
        {
            NativeMemory.Free(differentMemory);
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void World3D_RecoverQuarantined_ResetsRuntimeInstabilityAndRearmsAfterObservation()
    {
        using var controller = new World3DHookController();
        var render = CreateDetour<Manager.Delegates.Render>(controller);
        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            controller.SetPolicy(new(true, true, false));
            render(null);
            Assert.Equal(InstallState.Quarantined, controller.Status.InstallState);
            Assert.Equal(DiagnosticCode.ManagerInstability, controller.Status.DiagnosticCode);

            Assert.True(controller.RecoverQuarantined());
            Assert.Equal(DiagnosticCode.None, controller.Status.DiagnosticCode);
            Assert.Equal(DiagnosticCode.ManagerInstability, controller.Diagnostics.LastErrorCode);
            Assert.Equal(0u, controller.Diagnostics.ObservationCount);

            for (var i = 0; i < World3DObservation.ArmCallThreshold; i++)
                render(memory);

            Assert.Equal(InstallState.Armed, controller.Status.InstallState);
            Assert.Equal(1, controller.Diagnostics.SuppressionCount);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void RenderHookController_RecoverQuarantined_RecoversAllFaultedControllersWithoutShortCircuit()
    {
        TestPluginLog.Install();
        using var renderHooks = new RenderHookController();

        var render = CreateDetour<Manager.Delegates.Render>(renderHooks.World3D);
        var draw = CreateDetour<UIModule.Delegates.Draw2D>(renderHooks.Game2DUi);
        var update = CreateDetour<WorldSpaceUiUpdateDelegate>(renderHooks.WorldSpaceUi);
        SetOriginal(renderHooks.World3D, new Manager.Delegates.Render(_ => throw new InvalidOperationException("World3D failure.")));
        SetOriginal(renderHooks.Game2DUi, new UIModule.Delegates.Draw2D(_ => throw new InvalidOperationException("Game2D failure.")));
        SetOriginal(renderHooks.WorldSpaceUi, new WorldSpaceUiUpdateDelegate(_ => throw new InvalidOperationException("WorldSpace failure.")));

        var memory = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));
        try
        {
            render(memory);
            draw(null);
            update(0);

            Assert.Equal(InstallState.Quarantined, renderHooks.World3D.Status.InstallState);
            Assert.Equal(InstallState.Quarantined, renderHooks.Game2DUi.Status.InstallState);
            Assert.Equal(InstallState.Quarantined, renderHooks.WorldSpaceUi.Status.InstallState);

            Assert.True(renderHooks.RecoverQuarantined());
            Assert.NotEqual(InstallState.Quarantined, renderHooks.World3D.Status.InstallState);
            Assert.NotEqual(InstallState.Quarantined, renderHooks.Game2DUi.Status.InstallState);
            Assert.NotEqual(InstallState.Quarantined, renderHooks.WorldSpaceUi.Status.InstallState);
            Assert.Equal(DiagnosticCode.None, renderHooks.World3D.Status.DiagnosticCode);
            Assert.Equal(DiagnosticCode.None, renderHooks.Game2DUi.Status.DiagnosticCode);
            Assert.Equal(DiagnosticCode.None, renderHooks.WorldSpaceUi.Status.DiagnosticCode);
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    [Fact]
    public void HookStatus_IsRuntimeQuarantined_DistinguishesRuntimeFromInstallFailures()
    {
        var cases = new[]
        {
            (InstallState.Quarantined, DiagnosticCode.ThreadInstability, true),
            (InstallState.Quarantined, DiagnosticCode.ManagerInstability, true),
            (InstallState.Quarantined, DiagnosticCode.ReentrancyDetected, true),
            (InstallState.Quarantined, DiagnosticCode.DetourException, true),
            (InstallState.Quarantined, DiagnosticCode.PatternNotFound, false),
            (InstallState.Quarantined, DiagnosticCode.PatternAmbiguous, false),
            (InstallState.Quarantined, DiagnosticCode.RuntimeValidationFailed, false),
            (InstallState.Quarantined, DiagnosticCode.CreateHookFailed, false),
            (InstallState.Quarantined, DiagnosticCode.EnableHookFailed, false),
            (InstallState.Quarantined, DiagnosticCode.None, false),
            (InstallState.Armed, DiagnosticCode.None, false),
            (InstallState.Resolved, DiagnosticCode.DetourException, false),
        };

        foreach (var (installState, diagnosticCode, expected) in cases)
        {
            var status = new HookStatus(installState, PolicyState.Enabled, diagnosticCode);
            Assert.Equal(expected, status.IsRuntimeQuarantined);
        }
    }

    private static T CreateDetour<T>(object controller)
        where T : Delegate =>
        controller.GetType().GetMethod("Detour", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<T>(controller);

    private static void SetOriginal(object controller, Delegate original) =>
        controller.GetType().GetField("original", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(controller, original);
}
