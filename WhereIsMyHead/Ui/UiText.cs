using WhereIsMyHead.Localization;

namespace WhereIsMyHead.Ui;

internal static class UiText
{
    public const string WindowTitle = "Where Is My Head###WhereIsMyHeadMain";
    public const string ManagementWindowTitle = "WIMH Settings & Diagnostics###WhereIsMyHeadManagement";

    public static string CommandHelp => Loc.T("cmd.help");
    public static string TrimHelp => Loc.T("diag.trim_help");
    public static string BudgetHelp => Loc.T("diag.budget_help");
    public static string CounterHelp => Loc.T("diag.counter_help");
    public static string RestoreAllHelp => Loc.T("shortcuts.restore_help");
    public static string RecoveryBarHelp => Loc.T("recovery.help");
    public static string HotkeyHelp => Loc.T("shortcuts.hotkey_help");
    public static string Game2DAutoSaveNote => Loc.T("auto.target_2d_note");
    public static string OnboardingBody => Loc.T("main.onboarding_body");
}
