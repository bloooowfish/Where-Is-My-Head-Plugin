using System;
using System.Numerics;
using WhereIsMyHead.Localization;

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

    public static string[] GetLocalizedCornerLabels() =>
    [
        Loc.T("recovery.corner_br"),
        Loc.T("recovery.corner_bl"),
        Loc.T("recovery.corner_tr"),
        Loc.T("recovery.corner_tl"),
    ];

    public static RecoveryBarCorner Normalize(RecoveryBarCorner corner) =>
        corner is >= RecoveryBarCorner.BottomRight and <= RecoveryBarCorner.TopLeft
            ? corner
            : RecoveryBarCorner.BottomRight;

    public static string Label(RecoveryBarCorner corner) =>
        CornerLabels[(int)Normalize(corner)];

    public static string LocalizedLabel(RecoveryBarCorner corner) => Normalize(corner) switch
    {
        RecoveryBarCorner.BottomLeft => Loc.T("recovery.corner_bl"),
        RecoveryBarCorner.TopRight => Loc.T("recovery.corner_tr"),
        RecoveryBarCorner.TopLeft => Loc.T("recovery.corner_tl"),
        _ => Loc.T("recovery.corner_br"),
    };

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
        return Loc.Tf("recovery.idle_label", duration);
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
        var prefix = Loc.T("notice.game2d_prefix");
        var hasHotkey = !string.IsNullOrWhiteSpace(restoreAllHotkey);
        var cornerLabel = LocalizedLabel(corner);

        if (hasHotkey && showRecoveryBar)
            return prefix + Loc.Tf("notice.game2d_both", restoreAllHotkey!, cornerLabel);
        if (hasHotkey)
            return prefix + Loc.Tf("notice.game2d_hotkey", restoreAllHotkey!);
        if (showRecoveryBar)
            return prefix + Loc.Tf("notice.game2d_bar", cornerLabel);
        return prefix + Loc.T("notice.game2d_none");
    }
}
