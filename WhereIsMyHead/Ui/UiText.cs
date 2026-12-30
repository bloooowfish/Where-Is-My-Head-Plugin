namespace WhereIsMyHead.Ui;

internal static class UiText
{
    public const string WindowTitle = "Where Is My Head###WhereIsMyHeadMain";
    public const string ManagementWindowTitle = "WIMH Settings & Diagnostics###WhereIsMyHeadManagement";
    public const string CommandHelp =
        "Toggle the window. Subcommands: 3d|2d|worldui [on|off|toggle], mode full|3doff|eco|ui|blackout, all [on|off], restore, resume, pause [minutes], auto [on|off|toggle], apply, status, config, diag, trim, help.";
    public const string TrimHelp = "Driver may defer or ignore immediate VRAM release.";
    public const string BudgetHelp = "VRAM budget is the process memory budget, not the GPU's total physical memory.";
    public const string CounterHelp = "Runtime ON/OFF is the active policy. Counters cover this plugin session; 3D observation restarts on logout or quarantine recovery. Counters confirm hook activity, not final visual output.";
    public const string RestoreAllHelp = "Temporarily pauses saving and turns Game 2D UI, World-space UI and 3D world back ON without overwriting saved defaults. While Game 2D UI is OFF it also works when hidden chat input still has focus.";
    public const string RecoveryBarHelp = "Appears in the selected corner while Game 2D UI is OFF (or forced visible if no restore hotkey is bound). Translucent until hovered.";
    public const string HotkeyHelp = "A hotkey without Ctrl/Alt/Shift does not fire while Ctrl, Alt, Shift or Win is held.";
    public const string AutomationPhase2Note = "Settings are saved now. Live background/AFK/idle/crafting/combat/duty context sensors arrive in Phase 2.";
    public const string Game2DAutoSaveNote = "Game 2D UI is never suppressed automatically to prevent accidental lockout.";
    public const string OnboardingBody = "Choose how Where Is My Head should manage rendering by default. You can change this anytime in Settings.";
}
