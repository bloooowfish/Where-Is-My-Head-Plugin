using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PluginLogBufferTests
{
    [Fact]
    public void Push_BeyondCapacity_KeepsNewestEntriesInOrder()
    {
        var buffer = new PluginLogBuffer();
        for (var i = 0; i < PluginLogBuffer.Capacity + 5; i++)
            buffer.Push($"line {i}");

        var all = buffer.Snapshot();
        var recent = buffer.Snapshot(3);

        Assert.Equal(PluginLogBuffer.Capacity, all.TotalCount);
        Assert.Equal(PluginLogBuffer.Capacity, all.Lines.Length);
        Assert.EndsWith("line 5", all.Lines[0]);
        Assert.EndsWith($"line {PluginLogBuffer.Capacity + 4}", all.Lines[^1]);
        Assert.Equal(3, recent.Lines.Length);
        Assert.EndsWith($"line {PluginLogBuffer.Capacity + 2}", recent.Lines[0]);
        Assert.EndsWith($"line {PluginLogBuffer.Capacity + 4}", recent.Lines[^1]);
    }

    [Fact]
    public void Version_ChangesOnPushAndClear()
    {
        var buffer = new PluginLogBuffer();
        var initial = buffer.Version;

        buffer.Push("first");
        var afterPush = buffer.Version;
        buffer.Clear();

        Assert.NotEqual(initial, afterPush);
        Assert.NotEqual(afterPush, buffer.Version);
        Assert.Equal(0, buffer.Snapshot().TotalCount);
        Assert.Empty(buffer.Snapshot().Lines);
    }

    [Fact]
    public void Snapshot_RequestLargerThanCount_ReturnsAvailableEntries()
    {
        var buffer = new PluginLogBuffer();
        buffer.Push("only");

        var snapshot = buffer.Snapshot(100);

        Assert.Single(snapshot.Lines);
        Assert.Equal(1, snapshot.TotalCount);
    }
}
