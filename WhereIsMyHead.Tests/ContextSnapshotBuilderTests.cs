using WhereIsMyHead.Runtime;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class ContextSnapshotBuilderTests
{
    [Fact]
    public void Build_WhenLoggedOut_ReturnsLoggedOutSnapshot()
    {
        var snap = ContextSnapshotBuilder.Build(
            isLoggedIn: false,
            windowInactive: true,
            windowMinimized: true,
            isAfk: true,
            inputTimerSeconds: 999f,
            inCombat: true,
            boundByDuty: true,
            boundByDuty56: false,
            boundByDuty95: false,
            occupiedInCutSceneEvent: true,
            watchingCutscene: false,
            watchingCutscene78: false,
            betweenAreas: true,
            betweenAreas51: false,
            crafting: true,
            editingPortrait: true,
            isGPosing: true,
            idleDelaySeconds: 10);

        Assert.False(snap.IsLoggedIn);
        Assert.False(snap.IsAfk);
        Assert.False(snap.IsInCombat);
        Assert.True(snap.IsWindowActive);
    }

    [Fact]
    public void Build_MapsFlagsAndCompositeConditionsAccurately()
    {
        var snap = ContextSnapshotBuilder.Build(
            isLoggedIn: true,
            windowInactive: false,
            windowMinimized: true,
            isAfk: true,
            inputTimerSeconds: 120f,
            inCombat: true,
            boundByDuty: false,
            boundByDuty56: true,
            boundByDuty95: false,
            occupiedInCutSceneEvent: false,
            watchingCutscene: false,
            watchingCutscene78: true,
            betweenAreas: false,
            betweenAreas51: true,
            crafting: true,
            editingPortrait: true,
            isGPosing: true,
            idleDelaySeconds: 120,
            isOnBattery: true);

        Assert.True(snap.IsLoggedIn);
        Assert.False(snap.IsWindowActive);
        Assert.True(snap.IsWindowMinimized);
        Assert.True(snap.IsAfk);
        Assert.True(snap.IsIdle);
        Assert.Equal(120d, snap.IdleSeconds);
        Assert.True(snap.IsInCombat);
        Assert.True(snap.IsInDuty);
        Assert.True(snap.IsInCutscene);
        Assert.True(snap.IsBetweenAreas);
        Assert.True(snap.IsCrafting);
        Assert.True(snap.IsInPortrait);
        Assert.True(snap.IsInGpose);
        Assert.True(snap.IsOnBattery);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(-5f)]
    public void Build_SanitizesInvalidInputTimerSeconds(float badValue)
    {
        var snap = ContextSnapshotBuilder.Build(
            isLoggedIn: true,
            windowInactive: false,
            windowMinimized: false,
            isAfk: false,
            inputTimerSeconds: badValue,
            inCombat: false,
            boundByDuty: false,
            boundByDuty56: false,
            boundByDuty95: false,
            occupiedInCutSceneEvent: false,
            watchingCutscene: false,
            watchingCutscene78: false,
            betweenAreas: false,
            betweenAreas51: false,
            crafting: false,
            editingPortrait: false,
            isGPosing: false,
            idleDelaySeconds: 10);

        Assert.Equal(0d, snap.IdleSeconds);
        Assert.False(snap.IsIdle);
    }

    [Fact]
    public void HasMaterialChange_IgnoresSubThresholdIdleDrift_DetectsThresholdCross()
    {
        var a = new ContextSnapshot(IsLoggedIn: true, IsIdle: false, IdleSeconds: 10);
        var b = new ContextSnapshot(IsLoggedIn: true, IsIdle: false, IdleSeconds: 11);
        var c = new ContextSnapshot(IsLoggedIn: true, IsIdle: true, IdleSeconds: 300);

        Assert.False(ContextSnapshotBuilder.HasMaterialChange(in a, in b));
        Assert.True(ContextSnapshotBuilder.HasMaterialChange(in b, in c));
    }
}
