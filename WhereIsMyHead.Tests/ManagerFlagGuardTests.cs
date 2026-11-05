using System;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using WhereIsMyHead.Hooking;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed unsafe class ManagerFlagGuardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dispose_RestoresPreviousValue(bool previous)
    {
        using var memory = new TestManager();
        memory.Pointer->Is3DRenderingDisabled = previous;

        using (new ManagerFlagGuard(memory.Pointer, arm: true))
            Assert.True(memory.Pointer->Is3DRenderingDisabled);

        Assert.Equal(previous, memory.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void ObserveOnlyNestedGuard_SuspendsOuterClearOnlyThenRestoresIt()
    {
        using var memory = new TestManager();

        using (new ManagerFlagGuard(memory.Pointer, arm: true))
        {
            Assert.True(memory.Pointer->Is3DRenderingDisabled);

            using (new ManagerFlagGuard(memory.Pointer, arm: false))
                Assert.False(memory.Pointer->Is3DRenderingDisabled);

            Assert.True(memory.Pointer->Is3DRenderingDisabled);
        }

        Assert.False(memory.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void ObserveOnlyNestedGuard_DoesNothingForDifferentManager()
    {
        using var outer = new TestManager();
        using var other = new TestManager();
        other.Pointer->Is3DRenderingDisabled = true;

        using (new ManagerFlagGuard(outer.Pointer, arm: true))
        {
            using (new ManagerFlagGuard(other.Pointer, arm: false))
                Assert.True(other.Pointer->Is3DRenderingDisabled);

            Assert.True(outer.Pointer->Is3DRenderingDisabled);
        }

        Assert.False(outer.Pointer->Is3DRenderingDisabled);
        Assert.True(other.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void ObserveOnlyNestedGuard_PreservesExternalChange()
    {
        using var memory = new TestManager();
        memory.Pointer->Is3DRenderingDisabled = true;

        using (new ManagerFlagGuard(memory.Pointer, arm: true))
        {
            memory.Pointer->Is3DRenderingDisabled = false;

            using (new ManagerFlagGuard(memory.Pointer, arm: false))
                Assert.False(memory.Pointer->Is3DRenderingDisabled);
        }

        // 원래 값 true로 복원하지 않고 외부에서 바꾼 false를 유지해야 한다.
        Assert.False(memory.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void ObserveOnlyGuard_DoesNotChangeUnownedManager()
    {
        using var memory = new TestManager();
        memory.Pointer->Is3DRenderingDisabled = true;

        using (new ManagerFlagGuard(memory.Pointer, arm: false))
            Assert.True(memory.Pointer->Is3DRenderingDisabled);

        Assert.True(memory.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void Dispose_RestoresPreviousValueAfterException()
    {
        using var memory = new TestManager();

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var guard = new ManagerFlagGuard(memory.Pointer, arm: true);
            Assert.True(memory.Pointer->Is3DRenderingDisabled);
            throw new InvalidOperationException("Simulated render failure.");
        }));

        Assert.False(memory.Pointer->Is3DRenderingDisabled);
    }

    [Fact]
    public void NullManager_DoesNothing()
    {
        using var armed = new ManagerFlagGuard(null, arm: true);
        using var observeOnly = new ManagerFlagGuard(null, arm: false);
    }

    private sealed class TestManager : IDisposable
    {
        // Manager는 큰 구조체이므로 테스트 스택에 올리지 않는다.
        public Manager* Pointer { get; private set; } = (Manager*)NativeMemory.AllocZeroed((nuint)sizeof(Manager));

        public void Dispose()
        {
            NativeMemory.Free(this.Pointer);
            this.Pointer = null;
        }
    }
}
