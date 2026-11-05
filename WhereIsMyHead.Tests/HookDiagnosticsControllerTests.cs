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
}
