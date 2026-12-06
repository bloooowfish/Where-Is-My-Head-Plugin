using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Ui;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class HotkeyBindingTests
{
    [Theory]
    [InlineData(0, false, false, false, false, true)]
    [InlineData(0, true, false, false, false, false)]
    [InlineData(0, false, true, false, false, false)]
    [InlineData(0, false, false, true, false, false)]
    [InlineData(0, false, false, false, true, false)]
    [InlineData(1, true, false, false, false, true)]
    [InlineData(1, false, false, false, false, false)]
    [InlineData(1, true, false, true, false, false)]
    [InlineData(1, true, false, false, true, false)]
    [InlineData(5, true, false, true, false, true)]
    public void Matches_RequiresExactModifiersAndNoWin(int modifiers, bool ctrl, bool alt, bool shift, bool win, bool expected)
    {
        var binding = new HotkeyBinding(VirtualKey.F9, (HotkeyModifiers)modifiers);

        Assert.Equal(expected, binding.Matches(new ModifierState(ctrl, alt, shift, win)));
    }

    [Fact]
    public void Format_ListsModifiersBeforeKey()
    {
        var binding = new HotkeyBinding(VirtualKey.F9, HotkeyModifiers.Shift | HotkeyModifiers.Ctrl);

        Assert.Equal("Ctrl+Shift+F9", binding.Format(key => key.ToString()));
        Assert.Equal("None", HotkeyBinding.None.Format(key => key.ToString()));
    }
}
