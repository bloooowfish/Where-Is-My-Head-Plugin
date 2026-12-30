using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PluginIpcPayloadTests
{
    [Fact]
    public void FromDecision_AndToChangedMessage_MapAllFields()
    {
        var decision = new PolicyDecision(
            new(RenderArea.Game2DUi, true, PolicySource.Saved, PolicyReason.SavedSetting),
            new(RenderArea.WorldSpaceUi, false, PolicySource.Manual, PolicyReason.ManualOverride),
            new(RenderArea.World3D, false, PolicySource.AutoSave, PolicyReason.Background),
            OverallStatus.Saving,
            "background active");

        var state = PluginIpcPayload.FromDecision(in decision);
        Assert.True(state.Game2DUi);
        Assert.False(state.WorldSpaceUi);
        Assert.False(state.World3D);
        Assert.True(state.IsAnySuppressed);
        Assert.Equal("Saving", state.State);
        Assert.Equal("background active", state.Reason);

        var msg = PluginIpcPayload.ToChangedMessage(in decision);
        Assert.True(msg.Game2DUi);
        Assert.False(msg.WorldSpaceUi);
        Assert.False(msg.World3D);
        Assert.Equal("Saving", msg.State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateRestoreRequest_RejectsBlankOwner(string? owner)
    {
        Assert.False(PluginIpcPayload.ValidateRestoreRequest(owner, 30, out var normalized, out _));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void ValidateRestoreRequest_RejectsOversizedOwner()
    {
        var tooLong = new string('a', PluginIpcPayload.MaxOwnerLength + 1);
        Assert.False(PluginIpcPayload.ValidateRestoreRequest(tooLong, 30, out _, out _));
    }

    [Theory]
    [InlineData(-10, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(45, 45)]
    [InlineData(300, 300)]
    [InlineData(9999, 300)]
    public void ValidateRestoreRequest_ClampsSecondsAndTrimsOwner(int inputSeconds, int expectedSeconds)
    {
        Assert.True(PluginIpcPayload.ValidateRestoreRequest("  CompanionPlugin  ", inputSeconds, out var normalized, out var clamped));
        Assert.Equal("CompanionPlugin", normalized);
        Assert.Equal(expectedSeconds, clamped);
    }

    [Fact]
    public void EndpointNames_MatchV1Contract()
    {
        Assert.Equal("WhereIsMyHead.v1.GetState", PluginIpcPayload.GetStateEndpoint);
        Assert.Equal("WhereIsMyHead.v1.StateChanged", PluginIpcPayload.StateChangedEndpoint);
        Assert.Equal("WhereIsMyHead.v1.RequestRestore", PluginIpcPayload.RequestRestoreEndpoint);
    }
}
