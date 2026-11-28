using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using ClassicUO.Game.Managers;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public unsafe class RenderAnimationPhaseTests
{
    private static AnimDataFrame Animation()
    {
        var result = new AnimDataFrame { FrameCount = 8, FrameInterval = 3, FrameStart = 2 };
        for (int i = 0; i < 8; i++) result.FrameData[i] = (sbyte)(i * 2 - 7);
        return result;
    }

    private static Settings High(bool enabled)
    {
        var settings = new Settings();
        GraphicsTiers.Apply(settings, QualityTier.High);
        settings.RenderAnimationPhase = enabled;
        return settings;
    }

    private static RenderFactResolver Resolver(bool enabled = true, bool eligible = true) => new(
        new RenderMetadata([], [
            new(42, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = eligible })
        ], []), enabled);

    [Fact]
    public void PresetsNeverEnableTheExperimentalSwitch()
    {
        var settings = new Settings();
        Assert.False(settings.RenderAnimationPhase);
        foreach (QualityTier tier in Enum.GetValues<QualityTier>())
        {
            settings.RenderAnimationPhase = true;
            GraphicsTiers.Apply(settings, tier);
            Assert.False(settings.RenderAnimationPhase);
        }
    }

    [Theory]
    [InlineData(false, true, true, 2)]
    [InlineData(true, false, true, 2)]
    [InlineData(true, true, false, 2)]
    [InlineData(true, true, true, 0)]
    [InlineData(true, true, true, 1)]
    public void DisabledAbsentAndLowerTiersKeepTheExactCanonicalOffset(bool optIn, bool metadata, bool eligible, int tier)
    {
        var settings = High(optIn);
        GraphicsTiers.Apply(settings, (QualityTier)tier);
        settings.RenderAnimationPhase = optIn;
        var animation = Animation();
        var source = AnimationPhaseSource.Static(0, 100, 200, -5, 42);
        Assert.Equal(29, RenderAnimationPhase.SelectOffset(Resolver(metadata, eligible), settings, 42, 42,
            default, source, animation, 3, 29));
    }

    [Fact]
    public void ExplicitOptInIsCustomAndRoundTripsWithoutChangingOtherSettings()
    {
        var settings = High(true);
        Assert.Null(GraphicsTiers.Detect(settings));
        string json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsJsonContext.RealDefault.Settings);
        var loaded = System.Text.Json.JsonSerializer.Deserialize(json, SettingsJsonContext.RealDefault.Settings);
        Assert.True(loaded.RenderAnimationPhase);
        Assert.Null(GraphicsTiers.Detect(loaded));
        Assert.True(GraphicsTiers.Matches(loaded, QualityTier.High));
    }

    [Fact]
    public void OptedInTorchesHaveStableCoordinatePhasesWithoutAStoredClock()
    {
        var animation = Animation();
        var offsets = new HashSet<sbyte>();
        for (ushort x = 100; x < 132; x++)
        {
            var source = AnimationPhaseSource.Static(0, x, 200, -5, 42);
            sbyte first = RenderAnimationPhase.SelectOffset(Resolver(), High(true), 42, 42, default, source, animation, 3, -1);
            offsets.Add(first);
            // Recreating an identity after teleport/unload needs no retained phase state.
            Assert.Equal(first, RenderAnimationPhase.SelectOffset(Resolver(), High(true), 42, 42, default,
                AnimationPhaseSource.Static(0, x, 200, -5, 42), animation, 3, -1));
        }
        Assert.True(offsets.Count > 1);
    }

    [Fact]
    public void DynamicItemsUseSerialAndExplicitGroupsIgnoreMemberGraphicAndPosition()
    {
        Assert.Equal(AnimationPhaseSource.Item(123), AnimationPhaseSource.Item(123));
        Assert.NotEqual(AnimationPhaseSource.Item(123), AnimationPhaseSource.Item(124));
        var group = new RenderGroupIdentity(false, 1, 77);
        var a = new RenderGroupBinding(group, 9, 0, new(42, 0, 0, 0, RenderGroupRole.AnimationSync, 0));
        var b = new RenderGroupBinding(group, 9, 1, new(43, 3, -2, 5, RenderGroupRole.AnimationSync, 0));
        Assert.Equal(AnimationPhaseSource.Group(a), AnimationPhaseSource.Group(b));
        Assert.NotEqual(AnimationPhaseSource.Group(a), AnimationPhaseSource.Group(a with { Group = group with { IsMulti = true } }));
        Assert.Equal(default, AnimationPhaseSource.Group(a with { Facts = a.Facts with { Role = RenderGroupRole.Foliage } }));
        Assert.Equal(default, AnimationPhaseSource.Item(0));
    }

    [Fact]
    public void StaticIdentityIncludesMapXYZAndOriginalGraphic()
    {
        var sources = new HashSet<AnimationPhaseSource>
        {
            AnimationPhaseSource.Static(0, 100, 200, -5, 42),
            AnimationPhaseSource.Static(1, 100, 200, -5, 42),
            AnimationPhaseSource.Static(0, 101, 200, -5, 42),
            AnimationPhaseSource.Static(0, 100, 201, -5, 42),
            AnimationPhaseSource.Static(0, 100, 200, -4, 42),
            AnimationPhaseSource.Static(0, 100, 200, -5, 43)
        };
        Assert.Equal(6, sources.Count);
        Assert.Equal(2698628433u, AnimationPhaseSource.Static(0, 100, 200, -5, 42).Seed);
        Assert.Equal(2132927112u, AnimationPhaseSource.Item(123).Seed);
        Assert.Equal(4188931438u, AnimationPhaseSource.Group(new(new(false, 1, 77), 9, 0,
            new(42, 0, 0, 0, RenderGroupRole.AnimationSync, 0))).Seed);
    }

    [Theory]
    [InlineData(0u, 0, -7)]
    [InlineData(2u, 3, 3)]
    [InlineData(uint.MaxValue, 7, 5)]
    public void RotationHandlesZeroWrapAndLargeSeeds(uint seed, int frame, sbyte expected)
        => Assert.Equal(expected, AnimationPhase.SelectOffset(Animation(), frame, seed, 29));

    [Fact]
    public void UnknownWaterFountainsAndUngroupedMultiComponentsStaySynchronized()
    {
        var animation = Animation();
        foreach (ushort graphic in new ushort[] { 43, 0x1796, 0x1739 })
            Assert.Equal(-3, RenderAnimationPhase.SelectOffset(Resolver(), High(true), graphic, graphic, default,
                AnimationPhaseSource.Static(0, 100, 200, 0, graphic), animation, 2, -3));
        Assert.Equal(-3, RenderAnimationPhase.SelectOffset(Resolver(), High(true), 42, 42, default,
            default, animation, 2, -3));
    }

    [Fact]
    public void PhaseChangesOnlyTheOrdinalAndPreservesTheCompleteCycleAndTiming()
    {
        var animation = Animation();
        var values = new HashSet<sbyte>();
        for (int frame = 0; frame < 8; frame++)
            values.Add(AnimationPhase.SelectOffset(animation, frame, 12345, 29));
        Assert.Equal(Enumerable.Range(0, 8).Select(i => (sbyte)(i * 2 - 7)).Order(), values.Order());
        Assert.Equal(8, animation.FrameCount);
        Assert.Equal(3, animation.FrameInterval);
        Assert.Equal(2, animation.FrameStart);
        for (int i = 0; i < 8; i++) Assert.Equal(i * 2 - 7, animation.FrameData[i]);
    }

    [Fact]
    public void InvalidOrEmptyAnimationKeepsTheSuppliedFallback()
    {
        var animation = Animation();
        Assert.Equal(29, AnimationPhase.SelectOffset(animation, -1, 123, 29));
        Assert.Equal(29, AnimationPhase.SelectOffset(animation, 8, 123, 29));
        animation.FrameCount = 0;
        Assert.Equal(29, AnimationPhase.SelectOffset(animation, 0, 123, 29));
        animation.FrameCount = 65;
        Assert.Equal(29, AnimationPhase.SelectOffset(animation, 0, 123, 29));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void DrawnOverrideOrClearWinsOverOriginalEligibility(bool clear, bool effectOnly)
    {
        var resolver = new RenderFactResolver(new RenderMetadata([], [
            new(42, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true }),
            new(43, effectOnly ? RenderContext.Effect : RenderContext.World, clear
                ? new() { ClearFields = StaticVisualFields.PhaseEligible }
                : new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = false })
        ], []), true);
        var animation = Animation();
        var source = AnimationPhaseSource.Static(0, 100, 200, -5, 42);
        sbyte result = RenderAnimationPhase.SelectOffset(resolver, High(true), 42, 43, default, source, animation, 3, 29);
        if (effectOnly) Assert.NotEqual(29, result);
        else Assert.Equal(29, result);
    }

    [Fact]
    public void SerialAndGroupPhasesRotateRealFramesWithoutChangingCadence()
    {
        var animation = Animation();
        var resolver = Resolver();
        var settings = High(true);
        var group = new RenderGroupIdentity(true, 0, 123);
        var member = new RenderGroupBinding(group, 9, 0, new(42, 0, 0, 0, RenderGroupRole.AnimationSync, 0));
        var other = member with { Member = 1, Facts = member.Facts with { X = 7, Graphic = 43 } };
        var itemOffsets = new HashSet<sbyte>();
        for (uint serial = 1; serial <= 32; serial++)
            itemOffsets.Add(RenderAnimationPhase.SelectOffset(resolver, settings, 42, 42, default,
                AnimationPhaseSource.Item(serial), animation, 0, 29));
        Assert.True(itemOffsets.Count > 1);
        for (int frame = 0; frame < 8; frame++)
            Assert.Equal(RenderAnimationPhase.SelectOffset(resolver, settings, 42, 42, default,
                    AnimationPhaseSource.Group(member), animation, frame, 29),
                RenderAnimationPhase.SelectOffset(resolver, settings, 42, 42, default,
                    AnimationPhaseSource.Group(other), animation, frame, 29));
    }

#if CUO_DEVTOOLS
    [Fact]
    public void CheckerAcceptsAuthoredRotationAndDetectsAnIncorrectFrame()
    {
        var animation = Animation();
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderAnimationPhaseCheck.Matches(animation, 3, 2, -1, true, -1));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderAnimationPhaseCheck.Matches(animation, 3, 2, 29, true, 3));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderAnimationPhaseCheck.Matches(animation, 3, 2, 29, false, 29));
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderAnimationPhaseCheck.Matches(animation, 3, 2, 29, false, 3));
    }
#endif

    [Fact]
    public void WarmSharedSelectionAllocatesNothing()
    {
        var animation = Animation();
        var resolver = Resolver();
        var settings = High(true);
        var source = AnimationPhaseSource.Static(0, 100, 200, -5, 42);
        sbyte result = 0;
        AllocationAssert.Zero(() => result = RenderAnimationPhase.SelectOffset(resolver, settings, 42, 42,
            default, source, animation, 3, -1), operationsPerBatch: 1024);
        Assert.Contains(result, Enumerable.Range(0, 8).Select(i => (sbyte)(i * 2 - 7)));
    }

    [Fact]
    public void ManagerPublishesTheOrdinalWithoutChangingTheCanonicalOffsetOrCadence()
    {
        var animation = Animation();
        var entry = new ArtEntry { AnimOffset = 29 };
        Assert.False(RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            AnimationPhaseSource.Item(123), animation, entry).Active);
        AnimatedStaticsManager.PublishFrame(ref entry, animation, 3);
        Assert.Equal(-1, entry.AnimOffset);
        var resolved = RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            AnimationPhaseSource.Item(123), animation, entry);
        Assert.True(resolved.Active);
        Assert.Contains(resolved.Offset, Enumerable.Range(0, 8).Select(i => (sbyte)(i * 2 - 7)));
        AnimatedStaticsManager.PublishFrame(ref entry, animation, 0, suppressPhase: true);
        Assert.Equal(-1, entry.AnimOffset);
        Assert.False(RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            AnimationPhaseSource.Item(123), animation, entry).Active);
        Assert.Equal(3, animation.FrameInterval);
    }

    [Fact]
    public void ActiveZeroPhaseStillSelectsTheAnimatedPickGraphicAndGpuUsesTheSelectedOffset()
    {
        var animation = Animation();
        var entry = new ArtEntry();
        AnimatedStaticsManager.PublishFrame(ref entry, animation, 3);
        var phase = RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            new AnimationPhaseSource(true, 0), animation, entry);
        Assert.True(phase.Active);
        Assert.Equal(41, phase.PickGraphic(42));
        Assert.Equal(42, (phase with { Active = false }).PickGraphic(42));
        Assert.True(phase.NeedsGpuReplacement);
        Assert.False((phase with { Offset = 0 }).NeedsGpuReplacement);
        // Actual selection, not the global offset, decides which frame needs a replacement.
        entry.AnimOffset = 0;
        phase = RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            new AnimationPhaseSource(true, 2), animation, entry);
        Assert.Equal(3, phase.Offset);
        Assert.True(phase.NeedsGpuReplacement);
        animation.FrameData[5] = 0;
        entry.AnimOffset = 7;
        phase = RenderAnimationPhase.ResolveFrame(Resolver(), High(true), 42, 42, default,
            new AnimationPhaseSource(true, 2), animation, entry);
        Assert.Equal(0, phase.Offset);
        Assert.False(phase.NeedsGpuReplacement);
    }

    [Fact]
    public void BoundGroupMembersWithDifferentGraphicsStayCoherentThroughReloadAndRevocation()
    {
        var catalog = new RenderGroupCatalog([new(7, [
            new(42, 0, 0, 0, RenderGroupRole.AnimationSync, 0),
            new(43, 1, 0, 0, RenderGroupRole.AnimationSync, 0)])]);
        var block = new BlockData(new LandCell[64], [new() { Graphic = 42 }, new() { Graphic = 43, X = 1 }]);
        string hash = RenderPlacementSource.Hash(block);
        var ka = new PlacementKey(0, 0, 0, 0, 42, 0);
        var kb = new PlacementKey(0, 1, 0, 0, 43, 0);
        var set = new RenderPlacementSet(0, catalog, [new(ka, 12, 7, 0, hash), new(kb, 12, 7, 1, hash)]);
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "phase-group-" + Guid.NewGuid().ToString("N"));
        try
        {
            ReplacingFile.WriteAllBytes(System.IO.Path.Combine(root, RenderGroupFile.FileName), RenderMetadataFile.Encode(RenderGroupFile.Table(catalog)));
            ReplacingFile.WriteAllBytes(System.IO.Path.Combine(root, RenderPlacementFile.FileName(0)), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            var index = RenderGroupIndex.Load(root, 0, true, _ => block, out string reason);
            Assert.Null(reason);
            object a = new(), b = new();
            index.LoadBlock(ka.Block, hash);
            index.BindSourceObject(a, ka.Block, 0);
            index.BindSourceObject(b, kb.Block, 1);
            RenderFactResolver resolver = new(new RenderMetadata([], [
                new(42, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true }),
                new(43, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true })
            ], []), true);
            var sa = RenderAnimationPhase.GroupSource(index, a, resolver, 0);
            var sb = RenderAnimationPhase.GroupSource(index, b, resolver, 0);
            Assert.True(sa.Supported);
            Assert.Equal(sa, sb);
            var animation = Animation();
            for (int frame = 0; frame < 8; frame++)
                Assert.Equal(RenderAnimationPhase.SelectOffset(resolver, High(true), 42, 42, ka, sa, animation, frame, 29),
                    RenderAnimationPhase.SelectOffset(resolver, High(true), 43, 43, kb, sb, animation, frame, 29));
            var partial = Resolver(); // only graphic 42 is eligible
            Assert.False(RenderAnimationPhase.GroupSource(index, a, partial, 0).Supported);
            Assert.False(RenderAnimationPhase.GroupSource(index, b, partial, 0).Supported);
            var cleared = new RenderFactResolver(new RenderMetadata([], [
                new(42, RenderContext.World, new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true }),
                new(43, RenderContext.World, new() { ClearFields = StaticVisualFields.PhaseEligible })
            ], []), true);
            Assert.False(RenderAnimationPhase.GroupSource(index, a, cleared, 0).Supported);
            index.UnloadBlock(ka.Block);
            Assert.False(RenderAnimationPhase.GroupSource(index, a, resolver, 0).Supported);
            index.LoadBlock(ka.Block, hash);
            index.BindSourceObject(a, ka.Block, 0);
            index.BindSourceObject(b, kb.Block, 1);
            Assert.Equal(sa, RenderAnimationPhase.GroupSource(index, b, resolver, 0));
            index.ReplaceBlock(ka.Block);
            Assert.False(RenderAnimationPhase.GroupSource(index, a, resolver, 0).Supported);
        }
        finally { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
    }
}
