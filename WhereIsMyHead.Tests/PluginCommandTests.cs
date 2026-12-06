using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class PluginCommandTests
{
    [Theory]
    [InlineData("", "ToggleWindow", "World3D", "Toggle")]
    [InlineData("   ", "ToggleWindow", "World3D", "Toggle")]
    [InlineData("3d", "SetArea", "World3D", "Toggle")]
    [InlineData("3D OFF", "SetArea", "World3D", "Off")]
    [InlineData("world on", "SetArea", "World3D", "On")]
    [InlineData("2d toggle", "SetArea", "Game2DUi", "Toggle")]
    [InlineData("ui off", "SetArea", "Game2DUi", "Off")]
    [InlineData("worldui on", "SetArea", "WorldSpaceUi", "On")]
    [InlineData("all", "SetAll", "World3D", "On")]
    [InlineData("all off", "SetAll", "World3D", "Off")]
    [InlineData("apply", "ApplySaved", "World3D", "Toggle")]
    [InlineData("trim", "Trim", "World3D", "Toggle")]
    [InlineData("help", "Help", "World3D", "Toggle")]
    public void Parse_RecognizesCommands(string arguments, string kind, string area, string mode)
    {
        var parsed = PluginCommand.Parse(arguments);

        Assert.Null(parsed.Error);
        Assert.Equal(kind, parsed.Kind.ToString());
        Assert.Equal(area, parsed.Area.ToString());
        Assert.Equal(mode, parsed.Mode.ToString());
    }

    [Theory]
    [InlineData("jump")]
    [InlineData("3d maybe")]
    [InlineData("3d on now")]
    [InlineData("all toggle")]
    [InlineData("all maybe")]
    [InlineData("trim now")]
    public void Parse_InvalidArguments_ShowsHelpWithError(string arguments)
    {
        var parsed = PluginCommand.Parse(arguments);

        Assert.Equal(CommandKind.Help.ToString(), parsed.Kind.ToString());
        Assert.False(string.IsNullOrWhiteSpace(parsed.Error));
    }
}
