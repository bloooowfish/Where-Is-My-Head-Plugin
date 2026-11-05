using WhereIsMyHead.Hooking;
using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class FunctionPointerValidationTests
{
    [Fact]
    public void UnresolvedLibraryPointer_DoesNotInstallHook()
    {
        var decision = InternalHookSupport.ValidateFunctionPointer(0, 0x1000, 0x2000, "test");
        Assert.Equal(InstallState.Quarantined, decision.State);
        Assert.Equal(DiagnosticCode.PatternNotFound, decision.DiagnosticCode);
        Assert.Equal(0, decision.Address);
    }

    [Theory]
    [InlineData(0xFFF)]
    [InlineData(0x2000)]
    public void PointerOutsideExecutableText_DoesNotInstallHook(int address)
    {
        var decision = InternalHookSupport.ValidateFunctionPointer(address, 0x1000, 0x2000, "test");
        Assert.Equal(InstallState.Quarantined, decision.State);
        Assert.Equal(DiagnosticCode.RuntimeValidationFailed, decision.DiagnosticCode);
        Assert.Equal(0, decision.Address);
    }

    [Fact]
    public void ResolvedLibraryPointer_IsUsedWithoutFollowingItsJumpTarget()
    {
        var decision = InternalHookSupport.ValidateFunctionPointer(0x1100, 0x1000, 0x2000, "UIModule.Draw2D");
        Assert.Equal(InstallState.Resolved, decision.State);
        Assert.Equal(0x1100, decision.Address);
    }
}
