namespace WhereIsMyHead.Ui;

internal static class UiText
{
    public const string WindowTitle = "Where Is My Head";
    public const string CommandHelp =
        "Toggle the window. Subcommands: 3d|2d|worldui [on|off|toggle], all [on|off], apply, trim, help.";
    public const string TrimHelp = "Driver may defer or ignore immediate VRAM release.";
    public const string BudgetHelp = "VRAM budget is the process memory budget, not the GPU's total physical memory.";
    public const string CounterHelp = "Runtime ON/OFF is the active policy. Counters cover this plugin session; 3D observation restarts on logout or quarantine recovery. Counters confirm hook activity, not final visual output.";
    public const string RestoreAllHelp = "Turns Game 2D UI, World-space UI and 3D world back ON. While Game 2D UI is OFF it also works when the hidden chat input still has focus.";
    public const string RecoveryBarHelp = "Appears in the selected corner while Game 2D UI is OFF. Translucent until hovered.";
    public const string HotkeyHelp = "A hotkey without Ctrl/Alt/Shift does not fire while Ctrl, Alt, Shift or Win is held.";
}
