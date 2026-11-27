#if CUO_DEVTOOLS
using ClassicUO.Game.Scenes;
using ClassicUO.OrderDiagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public class OrderPoseTests
{
    private static OrderPoseKey Key(int x = 100) => new(16016, 200, 3, x, 101, 0x37CC, true, true);

    [Theory]
    [InlineData((int)EffectOrderDecision.ConflictResolvedByNearest)]
    [InlineData((int)EffectOrderDecision.ConflictResolvedIntact)]
    public void ResolvedConflictSplitRemainsVisibleAndFailsPose(int decision)
    {
        var pose = new OrderPoseAccumulator(1);
        pose.Begin("invalid");
        pose.Record(Key(), (EffectOrderDecision)decision, true, 0, false);
        pose.End("invalid");
        Assert.Equal(1, pose.Entries[0].Split);
        Assert.Equal(1, pose.Entries[0].ResolvedSplit);
        Assert.Equal(1, pose.Errors);
        Assert.Equal(0, pose.Entries[0].Impossible);
    }

    [Fact]
    public void ImpossibleConflictAndIntactFallbackHaveSeparateCountersWithoutHidingSplits()
    {
        var pose = new OrderPoseAccumulator(2);
        pose.Begin("fallback");
        pose.Record(Key(), EffectOrderDecision.ConflictImpossible, true, 0, false);
        pose.Record(Key(101), EffectOrderDecision.ConflictResolvedIntact, false, 0, false);
        pose.End("fallback");
        Assert.Equal(1, pose.Entries[0].Split);
        Assert.Equal(0, pose.Entries[0].Adjusted);
        Assert.Equal(1, pose.Entries[1].Adjusted);
        Assert.Equal(0, pose.Entries[1].Split);
        Assert.Equal(0, pose.Entries[1].ConflictNearest);
        Assert.Equal(1, pose.Entries[0].Impossible);
        Assert.Equal(1, pose.Entries[1].ConflictIntact);
    }

    [Fact]
    public void NearestResolutionCountsAsAdjustedWithoutUnresolvedConflict()
    {
        var pose = new OrderPoseAccumulator(2);
        pose.Begin("nearest");
        pose.Record(Key(), EffectOrderDecision.ConflictResolvedByNearest, false, 0, false);
        pose.End("nearest");
        Assert.Equal(1, pose.Entries[0].Adjusted);
        Assert.Equal(0, pose.Entries[0].Conflict);
        Assert.Equal(1, pose.Entries[0].ConflictNearest);
        Assert.Equal(0, pose.Entries[0].Split);
    }

    [Fact]
    public void EveryObservationContributesIncludingUnsampledFailures()
    {
        var pose = new OrderPoseAccumulator(4);
        Assert.True(pose.Begin("pose1"));
        pose.Record(Key(), EffectOrderDecision.Unchanged, false, 0, false);
        pose.Record(Key(), EffectOrderDecision.ClampBlocked, true, 1, true);
        pose.Record(Key(), EffectOrderDecision.Adjusted, false, 0, false);
        Assert.True(pose.End("pose1"));
        Assert.Equal(1, pose.Count);
        var entry = pose.Entries[0];
        Assert.Equal(3, entry.Checked);
        Assert.Equal(1, entry.Split);
        Assert.Equal(1, entry.Crossings);
        Assert.Equal(1, entry.Parity);
        Assert.Equal(1, entry.Blocked);
        Assert.Equal(1, entry.Adjusted);
    }

    [Fact]
    public void NewPoseResetsAndInactiveObservationsDoNotLeak()
    {
        var pose = new OrderPoseAccumulator(2);
        pose.Record(Key(), EffectOrderDecision.Adjusted, true, 1, true);
        Assert.Equal(0, pose.Count);
        Assert.True(pose.Begin("first"));
        pose.Record(Key(), EffectOrderDecision.Adjusted, true, 1, true);
        Assert.True(pose.End("first"));
        Assert.True(pose.Begin("next"));
        Assert.Equal(0, pose.Count);
        pose.Record(Key(), EffectOrderDecision.MultiMobileConflict, false, 0, false);
        Assert.True(pose.End("next"));
        Assert.Equal(1, pose.Entries[0].Checked);
        Assert.Equal(1, pose.Entries[0].Conflict);
        Assert.Equal(0, pose.Entries[0].Split);
        Assert.Equal(0, pose.Errors);
    }

    [Fact]
    public void OverflowIsVisibleAndExistingKeysStillAccumulate()
    {
        var pose = new OrderPoseAccumulator(1);
        Assert.True(pose.Begin("bounded"));
        pose.Record(Key(), EffectOrderDecision.Unchanged, false, 0, false);
        pose.Record(Key(200), EffectOrderDecision.Unchanged, true, 0, false);
        pose.Record(Key(), EffectOrderDecision.Unchanged, true, 0, false);
        Assert.True(pose.End("bounded"));
        Assert.Equal(1, pose.Overflow);
        Assert.True(pose.Errors > 0);
        Assert.Equal(1, pose.Count);
        Assert.Equal(2, pose.Entries[0].Checked);
        Assert.Equal(1, pose.Entries[0].Split);
    }

    [Fact]
    public void NestedAndMismatchedCheckpointsCannotProduceCleanEnd()
    {
        var pose = new OrderPoseAccumulator(2);
        Assert.False(pose.End("absent"));
        Assert.True(pose.Begin("first"));
        Assert.False(pose.Begin("nested"));
        Assert.False(pose.End("wrong"));
        Assert.True(pose.End("first"));
        Assert.Equal(2, pose.Errors);
    }
}
#endif
