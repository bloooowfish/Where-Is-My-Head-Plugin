using System;
using Dalamud.Game.ClientState.Keys;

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
    RestoreAll,
}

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
}
