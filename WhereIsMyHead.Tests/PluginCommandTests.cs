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
    [InlineData("mode")]
    [InlineData("mode ultra")]
    [InlineData("pause 0")]
    [InlineData("pause abc")]
    [InlineData("auto maybe")]
    [InlineData("status now")]
    [InlineData("config now")]
    [InlineData("diag now")]
    public void Parse_InvalidArguments_ShowsHelpWithError(string arguments)
    {
        var parsed = PluginCommand.Parse(arguments);

        Assert.Equal(CommandKind.Help.ToString(), parsed.Kind.ToString());
        Assert.False(string.IsNullOrWhiteSpace(parsed.Error));
    }

    [Theory]
    [InlineData("mode full", "Full")]
    [InlineData("mode 3doff", "Eco3D")]
    [InlineData("mode eco", "Eco3D")]
    [InlineData("mode ui", "UiOnly")]
    [InlineData("mode blackout", "Blackout")]
    public void Parse_ModePresets(string arguments, string expected)
    {
        var parsed = PluginCommand.Parse(arguments);

        Assert.Null(parsed.Error);
        Assert.Equal(CommandKind.SetPreset, parsed.Kind);
        Assert.Equal(expected, parsed.Preset.ToString());
    }

    [Theory]
    [InlineData("restore", "Restore", "Toggle", null)]
    [InlineData("resume", "Resume", "Toggle", null)]
    [InlineData("pause", "Pause", "Toggle", null)]
    [InlineData("pause 15", "Pause", "Toggle", 15)]
    [InlineData("auto", "SetAutomation", "Toggle", null)]
    [InlineData("auto on", "SetAutomation", "On", null)]
    [InlineData("auto off", "SetAutomation", "Off", null)]
    [InlineData("status", "Status", "Toggle", null)]
    [InlineData("config", "Config", "Toggle", null)]
    [InlineData("diag", "Diagnostics", "Toggle", null)]
    public void Parse_Wave1ACommands(string arguments, string expectedKind, string expectedMode, int? expectedMinutes)
    {
        var parsed = PluginCommand.Parse(arguments);

        Assert.Null(parsed.Error);
        Assert.Equal(expectedKind, parsed.Kind.ToString());
        Assert.Equal(expectedMode, parsed.Mode.ToString());
        Assert.Equal(expectedMinutes, parsed.PauseMinutes);
    }
}
