using System.Collections.Generic;
using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Runtime;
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

    [Fact]
    public void FindConflicts_DetectsAllConflictingPairsAndIgnoresUnset()
    {
        var shared = new HotkeyBinding(VirtualKey.F10, HotkeyModifiers.Ctrl);
        var unique = new HotkeyBinding(VirtualKey.F11, HotkeyModifiers.Alt);
        var bindings = new Dictionary<HotkeyAction, HotkeyBinding>
        {
            [HotkeyAction.ToggleWorld3D] = shared,
            [HotkeyAction.ToggleSaving] = shared,
            [HotkeyAction.CyclePreset] = shared,
            [HotkeyAction.ToggleGame2DUi] = unique,
            [HotkeyAction.RestoreAll] = HotkeyBinding.None,
            [HotkeyAction.ToggleWindow] = HotkeyBinding.None,
        };

        var conflicts = HotkeyBinding.FindConflicts(bindings);

        Assert.Equal(3, conflicts.Count);
        Assert.Contains(new HotkeyConflict(HotkeyAction.ToggleWorld3D, HotkeyAction.ToggleSaving, shared), conflicts);
        Assert.Contains(new HotkeyConflict(HotkeyAction.ToggleWorld3D, HotkeyAction.CyclePreset, shared), conflicts);
        Assert.Contains(new HotkeyConflict(HotkeyAction.ToggleSaving, HotkeyAction.CyclePreset, shared), conflicts);
    }

    [Theory]
    [InlineData("Full", "Eco3D")]
    [InlineData("Eco3D", "UiOnly")]
    [InlineData("UiOnly", "Full")]
    [InlineData("Blackout", "Full")]
    [InlineData("Custom", "Full")]
    public void NextCycledPreset_CyclesThroughSafePresets(string currentName, string expectedName)
    {
        var current = System.Enum.Parse<RenderPreset>(currentName);
        var expected = System.Enum.Parse<RenderPreset>(expectedName);

        Assert.Equal(expected, HotkeyBinding.NextCycledPreset(current));
    }
}
