using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

[Flags]
internal enum HotkeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
}

internal enum HotkeyAction
{
    ToggleWorld3D,
    ToggleSaving,
    CyclePreset,
    ToggleGame2DUi,
    RestoreAll,
    ToggleWindow,
}

internal readonly record struct HotkeyConflict(
    HotkeyAction First,
    HotkeyAction Second,
    HotkeyBinding Binding);

internal readonly record struct ModifierState(bool Ctrl, bool Alt, bool Shift, bool Win)
{
    public HotkeyModifiers Flags =>
        (this.Ctrl ? HotkeyModifiers.Ctrl : HotkeyModifiers.None) |
        (this.Alt ? HotkeyModifiers.Alt : HotkeyModifiers.None) |
        (this.Shift ? HotkeyModifiers.Shift : HotkeyModifiers.None);
}

internal readonly record struct HotkeyBinding(VirtualKey Key, HotkeyModifiers Modifiers)
{
    public static HotkeyBinding None => new(VirtualKey.NO_KEY, HotkeyModifiers.None);

    public bool IsSet => this.Key != VirtualKey.NO_KEY;

    // 조합키는 정확히 일치해야 한다. 조합키 없이 등록한 키는 Ctrl/Alt/Shift/Win과 함께 눌리면 반응하지 않는다.
    public bool Matches(ModifierState state) => !state.Win && state.Flags == this.Modifiers;

    public string Format(Func<VirtualKey, string> keyName)
    {
        if (!this.IsSet)
            return "None";

        var prefix = string.Empty;
        if (this.Modifiers.HasFlag(HotkeyModifiers.Ctrl))
            prefix += "Ctrl+";
        if (this.Modifiers.HasFlag(HotkeyModifiers.Alt))
            prefix += "Alt+";
        if (this.Modifiers.HasFlag(HotkeyModifiers.Shift))
            prefix += "Shift+";
        return prefix + keyName(this.Key);
    }

    public static IReadOnlyList<HotkeyConflict> FindConflicts(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings)
    {
        var actions = Enum.GetValues<HotkeyAction>();
        var conflicts = new List<HotkeyConflict>();
        for (var i = 0; i < actions.Length; i++)
        {
            var first = actions[i];
            if (!bindings.TryGetValue(first, out var firstBinding) || !firstBinding.IsSet)
                continue;

            for (var j = i + 1; j < actions.Length; j++)
            {
                var second = actions[j];
                if (!bindings.TryGetValue(second, out var secondBinding) || !secondBinding.IsSet)
                    continue;

                if (firstBinding == secondBinding)
                    conflicts.Add(new HotkeyConflict(first, second, firstBinding));
            }
        }

        return conflicts;
    }

    public static RenderPreset NextCycledPreset(RenderPreset current) => current switch
    {
        RenderPreset.Full => RenderPreset.Eco3D,
        RenderPreset.Eco3D => RenderPreset.UiOnly,
        RenderPreset.UiOnly => RenderPreset.Full,
        _ => RenderPreset.Full,
    };
}
