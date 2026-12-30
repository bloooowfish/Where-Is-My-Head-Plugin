using System;
using System.Numerics;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Ui;
using Xunit;

namespace WhereIsMyHead.Tests;

[Collection("Localization")]
public sealed class RecoveryBarLayoutTests
{
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    public void ShouldShow_RequiresRecoveryBarLoggedInAndHidden2DUi(
        bool showRecoveryBar,
        bool isLoggedIn,
        bool game2DUiEnabled,
        bool expected)
    {
        Assert.Equal(
            expected,
            RecoveryBarLayout.ShouldShow(showRecoveryBar, isLoggedIn, game2DUiEnabled));
    }

    [Fact]
    public void ResolveAlpha_IsTranslucentWhenIdleAndOpaqueWhenHovered()
    {
        var idle = RecoveryBarLayout.ResolveAlpha(false);
        var hovered = RecoveryBarLayout.ResolveAlpha(true);

        Assert.InRange(idle, 0.05f, 0.60f);
        Assert.InRange(hovered, 0.70f, 1.00f);
        Assert.True(hovered > idle);
    }

    [Fact]
    public void ResolveTargetAlpha_PrioritizesAlertOverHoverAndIdle()
    {
        Assert.Equal(RecoveryBarLayout.IdleAlpha, RecoveryBarLayout.ResolveTargetAlpha(hovered: false, hasAlert: false));
        Assert.Equal(RecoveryBarLayout.HoverAlpha, RecoveryBarLayout.ResolveTargetAlpha(hovered: true, hasAlert: false));
        Assert.Equal(RecoveryBarLayout.AlertAlpha, RecoveryBarLayout.ResolveTargetAlpha(hovered: false, hasAlert: true));
        Assert.Equal(RecoveryBarLayout.AlertAlpha, RecoveryBarLayout.ResolveTargetAlpha(hovered: true, hasAlert: true));
    }

    [Fact]
    public void StepAlpha_LerpsSmoothlyAndSkipsWhenReducedMotion()
    {
        var reduced = RecoveryBarLayout.StepAlpha(RecoveryBarLayout.IdleAlpha, RecoveryBarLayout.HoverAlpha, 0.016f, reducedMotion: true);
        Assert.Equal(RecoveryBarLayout.HoverAlpha, reduced);

        var mid = RecoveryBarLayout.StepAlpha(RecoveryBarLayout.IdleAlpha, RecoveryBarLayout.HoverAlpha, 0.05f, reducedMotion: false);
        Assert.True(mid > RecoveryBarLayout.IdleAlpha && mid < RecoveryBarLayout.HoverAlpha);

        var done = RecoveryBarLayout.StepAlpha(RecoveryBarLayout.IdleAlpha, RecoveryBarLayout.HoverAlpha, 0.25f, reducedMotion: false);
        Assert.Equal(RecoveryBarLayout.HoverAlpha, done);
    }

    [Fact]
    public void BuildIdleLabel_IncludesDuration()
    {
        Assert.Equal("WIMH · UI off · 00:00", RecoveryBarLayout.BuildIdleLabel(null));
        Assert.Equal("WIMH · UI off · 02:15", RecoveryBarLayout.BuildIdleLabel(TimeSpan.FromSeconds(135)));
    }

    [Theory]
    [InlineData((int)RecoveryBarCorner.BottomRight, 100f, 50f, 1920f, 1080f, 16f, 2004f, 1114f, 1f, 1f)]
    [InlineData((int)RecoveryBarCorner.BottomLeft, 100f, 50f, 1920f, 1080f, 16f, 116f, 1114f, 0f, 1f)]
    [InlineData((int)RecoveryBarCorner.TopRight, 100f, 50f, 1920f, 1080f, 16f, 2004f, 66f, 1f, 0f)]
    [InlineData((int)RecoveryBarCorner.TopLeft, 100f, 50f, 1920f, 1080f, 16f, 116f, 66f, 0f, 0f)]
    [InlineData((int)RecoveryBarCorner.BottomRight, 0f, 0f, 1280f, 720f, 24f, 1256f, 696f, 1f, 1f)]
    [InlineData(99, 0f, 0f, 1280f, 720f, 16f, 1264f, 704f, 1f, 1f)]
    public void ComputePlacement_AnchorsEachCornerWithViewportOffsetAndMargin(
        int cornerRaw,
        float vx,
        float vy,
        float vw,
        float vh,
        float margin,
        float expectedX,
        float expectedY,
        float expectedPivotX,
        float expectedPivotY)
    {
        var placement = RecoveryBarLayout.ComputePlacement(
            (RecoveryBarCorner)cornerRaw,
            new Vector2(vx, vy),
            new Vector2(vw, vh),
            margin);

        Assert.Equal(new Vector2(expectedX, expectedY), placement.Position);
        Assert.Equal(new Vector2(expectedPivotX, expectedPivotY), placement.Pivot);
    }

    [Fact]
    public void CornerLabels_MatchEnumValues()
    {
        var values = Enum.GetValues<RecoveryBarCorner>();
        Assert.Equal(values.Length, RecoveryBarLayout.CornerLabels.Length);
        foreach (var corner in values)
            Assert.Equal(RecoveryBarLayout.CornerLabels[(int)corner], RecoveryBarLayout.Label(corner));
    }

    [Fact]
    public void BuildGame2DUiNotice_ReflectsHotkeyAndRecoveryBarAvailability()
    {
        Loc.Apply("en");
        var both = RecoveryBarLayout.BuildGame2DUiNotice(true, RecoveryBarCorner.TopLeft, "F12");
        Assert.Contains("F12", both);
        Assert.Contains("use the Top-left recovery bar", both);

        var barOnly = RecoveryBarLayout.BuildGame2DUiNotice(true, RecoveryBarCorner.BottomRight, null);
        Assert.Contains("use the Bottom-right recovery bar", barOnly);

        var hotkeyOnly = RecoveryBarLayout.BuildGame2DUiNotice(false, RecoveryBarCorner.BottomRight, "Ctrl+F12");
        Assert.Contains("Ctrl+F12", hotkeyOnly);
        Assert.DoesNotContain("recovery bar", hotkeyOnly);

        var neither = RecoveryBarLayout.BuildGame2DUiNotice(false, RecoveryBarCorner.BottomRight, null);
        Assert.Contains("enable the recovery bar or a restore-all hotkey in Settings", neither);
    }
}
