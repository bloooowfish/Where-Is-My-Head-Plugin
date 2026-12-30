namespace WhereIsMyHead.Runtime;

// Pure visibility decisions keeping Dalamud UI and recovery paths alive under suppression.
internal static class RecoveryVisibilityPolicy
{
    public static bool ShouldDisableCutsceneAndUserUiHide(in PolicyDecision decision, bool confirmationActive) =>
        decision.IsAnySuppressed || confirmationActive;

    public static bool ShouldHideNormalWindows(bool gameUiHidden, bool cutsceneActive) =>
        gameUiHidden || cutsceneActive;

    public static bool ShouldShowRecoveryBar(
        bool showSetting,
        bool restoreHotkeySet,
        bool isLoggedIn,
        bool game2DUiEnabled,
        bool hasAlert)
    {
        if (!isLoggedIn)
            return false;

        // Prevent lockout when Game 2D UI is OFF and no restore hotkey is bound.
        if (!game2DUiEnabled)
            return showSetting || !restoreHotkeySet;

        return showSetting && hasAlert;
    }
}
