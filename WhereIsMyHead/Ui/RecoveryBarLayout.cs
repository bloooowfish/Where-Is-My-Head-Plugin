using System;
using System.Numerics;

namespace WhereIsMyHead.Ui;

internal enum RecoveryBarCorner
{
    BottomRight = 0,
    BottomLeft = 1,
    TopRight = 2,
    TopLeft = 3,
}

internal readonly record struct RecoveryBarPlacement(Vector2 Position, Vector2 Pivot);

internal static class RecoveryBarLayout
{
    public const float IdleAlpha = 0.45f;
    public const float HoverAlpha = 0.96f;
    public const float AlertAlpha = 1.00f;
    public const float FadeDurationSeconds = 0.15f;
    public const float DefaultMargin = 16f;

    public static readonly string[] CornerLabels =
    [
        "Bottom-right",
        "Bottom-left",
        "Top-right",
        "Top-left",
    ];

    public static RecoveryBarCorner Normalize(RecoveryBarCorner corner) =>
        corner is >= RecoveryBarCorner.BottomRight and <= RecoveryBarCorner.TopLeft
            ? corner
            : RecoveryBarCorner.BottomRight;

    public static string Label(RecoveryBarCorner corner) =>
        CornerLabels[(int)Normalize(corner)];

    public static bool ShouldShow(bool showRecoveryBar, bool isLoggedIn, bool game2DUiEnabled) =>
        showRecoveryBar && isLoggedIn && !game2DUiEnabled;

    public static float ResolveAlpha(bool hovered) =>
        hovered ? HoverAlpha : IdleAlpha;

    public static float ResolveTargetAlpha(bool hovered, bool hasAlert) =>
        hasAlert ? AlertAlpha : (hovered ? HoverAlpha : IdleAlpha);

    public static float StepAlpha(float currentAlpha, float targetAlpha, float deltaSeconds, bool reducedMotion)
    {
        if (reducedMotion || deltaSeconds <= 0f)
            return targetAlpha;

        var maxStep = MathF.Abs(AlertAlpha - IdleAlpha) * (deltaSeconds / FadeDurationSeconds);
        var diff = targetAlpha - currentAlpha;
        if (MathF.Abs(diff) <= maxStep)
            return targetAlpha;

        return currentAlpha + MathF.Sign(diff) * maxStep;
    }

    public static string BuildIdleLabel(TimeSpan? savingElapsed)
    {
        var duration = savingElapsed is { } e ? DiagnosticPresentation.FormatDuration(e) : "00:00";
        return $"WIMH · UI off · {duration}";
    }

    public static RecoveryBarPlacement ComputePlacement(
        RecoveryBarCorner corner,
        Vector2 viewportPos,
        Vector2 viewportSize,
        float margin = DefaultMargin)
    {
        var m = MathF.Max(0f, margin);
        return Normalize(corner) switch
        {
            RecoveryBarCorner.TopLeft => new(new(viewportPos.X + m, viewportPos.Y + m), new(0f, 0f)),
            RecoveryBarCorner.TopRight => new(new(viewportPos.X + viewportSize.X - m, viewportPos.Y + m), new(1f, 0f)),
            RecoveryBarCorner.BottomLeft => new(new(viewportPos.X + m, viewportPos.Y + viewportSize.Y - m), new(0f, 1f)),
            _ => new(new(viewportPos.X + viewportSize.X - m, viewportPos.Y + viewportSize.Y - m), new(1f, 1f)),
        };
    }

    public static string BuildGame2DUiNotice(bool showRecoveryBar, RecoveryBarCorner corner, string? restoreAllHotkey)
    {
        const string prefix = "Game 2D UI is OFF: chat, hotbars and the server info bar are hidden. ";
        var hasHotkey = !string.IsNullOrWhiteSpace(restoreAllHotkey);

        if (hasHotkey && showRecoveryBar)
            return prefix + $"Turn it back on here, use {restoreAllHotkey}, or use the {Label(corner)} recovery bar.";
        if (hasHotkey)
            return prefix + $"Turn it back on here or with the restore-all hotkey ({restoreAllHotkey}).";
        if (showRecoveryBar)
            return prefix + $"Turn it back on here, or use the {Label(corner)} recovery bar.";
        return prefix + "Turn it back on here, or enable the recovery bar or a restore-all hotkey in Settings to recover without this window.";
    }
}
