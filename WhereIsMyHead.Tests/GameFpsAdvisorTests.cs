using System;
using Dalamud.Plugin;
using WhereIsMyHead.Telemetry;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class GameFpsAdvisorTests
{
    [Theory]
    [InlineData("ChillFrames", true, true)]
    [InlineData("chillframes", true, true)]
    [InlineData("ChillFrames", false, false)]
    [InlineData("OtherPlugin", true, false)]
    [InlineData(null, true, false)]
    public void IsChillFramesPlugin_MatchesInternalNameWhenLoaded(string? internalName, bool isLoaded, bool expected)
    {
        Assert.Equal(expected, GameFpsAdvisor.IsChillFramesPlugin(internalName, isLoaded));
    }

    [Fact]
    public void IsChillFramesLoaded_HandlesNullAndEmpty()
    {
        Assert.False(GameFpsAdvisor.IsChillFramesLoaded(null));
        Assert.False(GameFpsAdvisor.IsChillFramesLoaded(Array.Empty<IExposedPlugin>()));
    }

    [Fact]
    public void Evaluate_AllUnavailable_ReturnsInfo()
    {
        var advice = GameFpsAdvisor.Evaluate(null, null, null, chillFramesLoaded: false);

        Assert.Equal(GameFpsAdviceSeverity.Info, advice.Severity);
        Assert.False(advice.ChillFramesLoaded);
        Assert.True(advice.SettingsUnreadable);
        Assert.False(advice.FpsUncapped);
        Assert.False(advice.InactiveCapOff);
        Assert.False(advice.AfkCapOff);
        Assert.Empty(advice.Recommendations);
        Assert.Contains("Unable to read", advice.Summary);
    }

    [Fact]
    public void Evaluate_AllOptimizedWithoutChillFrames_ReturnsGood()
    {
        var advice = GameFpsAdvisor.Evaluate(fps: 1u, fpsInActive: 1u, fpsDownAfk: 1u, chillFramesLoaded: false);

        Assert.Equal(GameFpsAdviceSeverity.Good, advice.Severity);
        Assert.False(advice.SettingsUnreadable);
        Assert.False(advice.FpsUncapped);
        Assert.False(advice.InactiveCapOff);
        Assert.False(advice.AfkCapOff);
        Assert.Empty(advice.Recommendations);
    }

    [Fact]
    public void Evaluate_UnlimitedAndDisabledBackgroundAfk_ReturnsHints()
    {
        var advice = GameFpsAdvisor.Evaluate(fps: 0u, fpsInActive: 0u, fpsDownAfk: 0u, chillFramesLoaded: false);

        Assert.Equal(GameFpsAdviceSeverity.Hint, advice.Severity);
        Assert.False(advice.SettingsUnreadable);
        Assert.True(advice.FpsUncapped);
        Assert.True(advice.InactiveCapOff);
        Assert.True(advice.AfkCapOff);
        Assert.Equal(3, advice.Recommendations.Length);
        Assert.Contains("3 in-game FPS settings", advice.Summary);
    }

    [Fact]
    public void Evaluate_SingleSettingOff_ReturnsSingularHint()
    {
        var advice = GameFpsAdvisor.Evaluate(fps: 1u, fpsInActive: 0u, fpsDownAfk: 1u, chillFramesLoaded: false);

        Assert.Equal(GameFpsAdviceSeverity.Hint, advice.Severity);
        Assert.False(advice.SettingsUnreadable);
        Assert.False(advice.FpsUncapped);
        Assert.True(advice.InactiveCapOff);
        Assert.False(advice.AfkCapOff);
        Assert.Single(advice.Recommendations);
        Assert.Contains("1 in-game FPS setting", advice.Summary);
    }

    [Fact]
    public void Evaluate_ChillFramesLoaded_ReturnsInfoAndAvoidsCompetingHints()
    {
        var advice = GameFpsAdvisor.Evaluate(fps: 0u, fpsInActive: 0u, fpsDownAfk: 0u, chillFramesLoaded: true);

        Assert.Equal(GameFpsAdviceSeverity.Info, advice.Severity);
        Assert.True(advice.ChillFramesLoaded);
        Assert.False(advice.SettingsUnreadable);
        Assert.True(advice.FpsUncapped);
        Assert.True(advice.InactiveCapOff);
        Assert.True(advice.AfkCapOff);
        Assert.Single(advice.Recommendations);
        Assert.Contains("ChillFrames", advice.Summary);
    }
}
