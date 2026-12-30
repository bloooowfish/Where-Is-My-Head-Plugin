using System;
using System.Collections.Generic;
using WhereIsMyHead.Hooking;
using Xunit;

namespace WhereIsMyHead.Tests;

public sealed class WorldSpaceUiCandidateResolverTests
{
    [Fact]
    public void UpdatePattern_UsesDalamudWildcardBytes()
    {
        var tokens = WorldSpaceUiSignatures.UpdatePattern.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var compactLength = WorldSpaceUiSignatures.UpdatePattern.Replace(" ", string.Empty).Length / 2;

        Assert.Equal(WorldSpaceUiSignatures.UpdatePatternLength, tokens.Length);
        Assert.Equal(WorldSpaceUiSignatures.UpdatePatternLength, compactLength);
        Assert.All(tokens, token => Assert.True(
            token.Length == 2,
            $"Dalamud signatures are parsed after whitespace removal; wildcard bytes must be '??', not '{token}'."));
    }

    [Fact]
    public void CollectFacts_WhenAll9OffsetsAndLoopPresent_ReturnsAllTrue()
    {
        var bytes = BuildSyntheticBody();

        var facts = WorldSpaceUiCandidateResolver.CollectFacts(bytes, hasUpdateGameObjectsCall: true);

        Assert.True(facts.HasZeroingBlock);
        Assert.True(facts.HasFieldMarkerLoop);
        Assert.True(facts.HasUpdateGameObjectsCall);
    }

    [Theory]
    [InlineData(WorldSpaceUiSignatures.SortedObjectInfoCountOffset)]
    [InlineData(WorldSpaceUiSignatures.NamePlateObjectInfoCountOffset)]
    [InlineData(WorldSpaceUiSignatures.CharacterObjectInfoCountOffset)]
    [InlineData(WorldSpaceUiSignatures.MapObjectInfoCountOffset)]
    [InlineData(WorldSpaceUiSignatures.TargetObjectInfoOffset)]
    [InlineData(WorldSpaceUiSignatures.MemberInfoCountOffset)]
    [InlineData(WorldSpaceUiSignatures.FieldMarkerCountOffset)]
    public void CollectFacts_WhenAnyZeroingOffsetMissing_FailsZeroingBlock(uint missingOffset)
    {
        var bytes = BuildSyntheticBody(omitOffset: missingOffset);

        var facts = WorldSpaceUiCandidateResolver.CollectFacts(bytes, hasUpdateGameObjectsCall: true);

        Assert.False(facts.HasZeroingBlock);
    }

    [Theory]
    [InlineData(WorldSpaceUiSignatures.FieldMarkerCursorOffset)]
    [InlineData(WorldSpaceUiSignatures.FieldMarkerBaseOffset)]
    public void CollectFacts_WhenAnyFieldMarkerOffsetMissing_FailsLoopCheck(uint missingOffset)
    {
        var bytes = BuildSyntheticBody(omitOffset: missingOffset);

        var facts = WorldSpaceUiCandidateResolver.CollectFacts(bytes, hasUpdateGameObjectsCall: true);

        Assert.False(facts.HasFieldMarkerLoop);
    }

    [Fact]
    public void CollectFacts_WhenStrideOrLoopLimitMissing_FailsLoopCheck()
    {
        var noStride = BuildSyntheticBody(includeStride: false);
        var noLimit = BuildSyntheticBody(includeLoopLimit: false);

        Assert.False(WorldSpaceUiCandidateResolver.CollectFacts(noStride, hasUpdateGameObjectsCall: true).HasFieldMarkerLoop);
        Assert.False(WorldSpaceUiCandidateResolver.CollectFacts(noLimit, hasUpdateGameObjectsCall: true).HasFieldMarkerLoop);
    }

    [Fact]
    public void ValidationWindow_MatchesVerifiedFunctionBodySize()
    {
        Assert.Equal(0x3D8, WorldSpaceUiSignatures.ValidationWindowBytes);
    }

    private static byte[] BuildSyntheticBody(
        uint? omitOffset = null,
        bool includeStride = true,
        bool includeLoopLimit = true)
    {
        var list = new List<byte>();
        uint[] offsets =
        [
            WorldSpaceUiSignatures.SortedObjectInfoCountOffset,
            WorldSpaceUiSignatures.NamePlateObjectInfoCountOffset,
            WorldSpaceUiSignatures.CharacterObjectInfoCountOffset,
            WorldSpaceUiSignatures.MapObjectInfoCountOffset,
            WorldSpaceUiSignatures.TargetObjectInfoOffset,
            WorldSpaceUiSignatures.MemberInfoCountOffset,
            WorldSpaceUiSignatures.FieldMarkerCountOffset,
            WorldSpaceUiSignatures.FieldMarkerCursorOffset,
            WorldSpaceUiSignatures.FieldMarkerBaseOffset,
        ];
        foreach (var offset in offsets)
        {
            if (offset == omitOffset)
                continue;
            list.AddRange(BitConverter.GetBytes(offset));
        }

        if (includeStride)
            list.AddRange([0x48, 0x83, 0xC3, 0x20]);
        if (includeLoopLimit)
            list.AddRange([0x83, 0xFE, 0x08, 0x72]);

        return [.. list];
    }
}
