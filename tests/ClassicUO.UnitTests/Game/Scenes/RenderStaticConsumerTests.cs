using System;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed class RenderStaticConsumerTests
{
    internal static RenderFactResolver Resolver(bool enabled, params RenderStaticRecord[] rows) =>
        new(new RenderMetadata([], rows, []), enabled);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drawn_Canonical_Original_Then_Drawn_And_Clear_Are_Independent(bool enabled)
    {
        var r = Resolver(enabled,
            new(42, RenderContext.World, new() { Fields = StaticVisualFields.Classification | StaticVisualFields.LightEnabled,
                Classification = StaticClassification.Vegetation, LightEnabled = false }),
            new(43, RenderContext.World, new() { ClearFields = StaticVisualFields.Classification,
                Fields = StaticVisualFields.LightShape, LightShape = 0 }));
        var canonical = new StaticVisualFacts { Fields = StaticVisualFields.Classification | StaticVisualFields.LightEnabled |
            StaticVisualFields.LightShape, Classification = StaticClassification.Rock, LightEnabled = true, LightShape = 9 };
        var result = StaticRenderFacts.Resolve(r, 42, 43, default, canonical);
        Assert.Equal(StaticClassification.Rock, result.Classification);
        Assert.Equal(!enabled, result.LightEnabled);
        Assert.Equal(enabled ? 0 : 9, result.LightShape);
        var effect = StaticRenderFacts.Resolve(r, 42, 43, default, canonical, RenderContext.Effect);
        Assert.Equal(canonical, effect);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Passable_Vegetation_And_Conditional_Trees_Use_Drawn_Canonical_Impassable(bool impassable)
    {
        var f = new StaticVisualFacts { Fields = StaticVisualFields.Classification | StaticVisualFields.Tree,
            Classification = StaticClassification.PassableVegetation, Tree = TreePresentation.ImpassablePlain };
        Assert.Equal(!impassable, StaticRenderFacts.IsVegetation(f, impassable));
        Assert.Equal(impassable, StaticRenderFacts.IsTree(f, impassable, out int stump));
        if (impassable) Assert.Equal(1, stump);
        Assert.True(StaticRenderFacts.IsVegetation(f with { Classification = StaticClassification.Vegetation }, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Warm_Static_Season_And_Light_Resolution_Allocates_Zero(bool enabled)
    {
        var r = Resolver(enabled, new RenderStaticRecord(42, RenderContext.World, new() { Fields = StaticVisualFields.LightShape, LightShape = 0 }));
        var canonical = new StaticVisualFacts { Fields = StaticVisualFields.LightShape, LightShape = 9 };
        for (int i = 0; i < 10000; i++) StaticRenderFacts.Resolve(r, 42, 43, default, canonical);
        int sum = 0;
        void Batch()
        {
            for (int i = 0; i < 1000; i++) sum += StaticRenderFacts.Resolve(r, 42, 43, default, canonical).LightShape;
        }
        AllocationAssert.Zero(Batch, setup: () => sum = 0);
        Assert.Equal(enabled ? 0 : 9000, sum);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_Field_Uses_The_Same_Original_Drawn_Clear_And_Context_Precedence(bool enabled)
    {
        var canonical = new StaticVisualFacts { Fields = StaticVisualFields.All,
            Classification = StaticClassification.Rock, Tree = TreePresentation.Hatched,
            Field = FieldVisualClass.Fire, Chair = new(0, 2, 4, 6, 7, 8, true),
            LightEnabled = true, LightShape = 9, LightColor = new(17, true), LightClass = LightClass.Surface,
            LightPoint = new(11, 13), LightExtent = new(-3, 29), Facing = StaticFacing.X,
            Cot = CotOverride.Exempt, FieldReplacement = new(92, 93), EffectOrigin = new(17, 19), EffectPivot = new(23, 29), ContactAlignment = new(31, 37), CotExtent = new(-5, 13), RoofRole = StaticRoofRole.CutoffCover, ShadowCaster = StaticShadowCaster.Never, ShadowOrigin = new(41, 43), PhaseEligible = true };
        var zero = new StaticVisualFacts { Fields = StaticVisualFields.All };
        var identity = new PlacementKey(1, 123, 456, -7, 42, 3);
        for (int bit = 1; bit <= (int)StaticVisualFields.PhaseEligible; bit <<= 1)
        {
            var field = (StaticVisualFields)bit;
            // Zero/false/none in the original wins over the drawn canonical field.
            var original = canonical.Overlay(zero with { Fields = field });
            var r = Resolver(enabled, new RenderStaticRecord(42, RenderContext.World, original));
            Assert.Equal(enabled ? original : canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical));
            // A drawn clear masks that zero and selects this field's canonical fallback.
            r = Resolver(enabled, new(42, RenderContext.World, original),
                new(43, RenderContext.World, new() { ClearFields = field }));
            Assert.Equal(canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical));
            // A drawn authored zero overrides the original's full nonzero record.
            r = Resolver(enabled, new(42, RenderContext.World, canonical), new(43, RenderContext.World, zero with { Fields = field }));
            Assert.Equal(enabled ? original : canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical));
            Assert.Equal(canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical, RenderContext.Effect));
            Assert.Equal((ushort)42, identity.OriginalGraphic);
            Assert.Equal((uint)3, identity.Occurrence);
            var patches = new RenderPlacementPatchSet(1, [new(identity, RenderContext.World,
                zero with { Fields = field }, new string('0', 64))]);
            r = new RenderFactResolver(new RenderMetadata(new RenderMetadata([], [new RenderStaticRecord(43, RenderContext.World, canonical)], []), patches), enabled);
            Assert.Equal(enabled ? original : canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical));
            patches = new RenderPlacementPatchSet(1, [new(identity, RenderContext.World,
                new() { ClearFields = field }, new string('0', 64))]);
            r = new RenderFactResolver(new RenderMetadata(new RenderMetadata([], [new RenderStaticRecord(43, RenderContext.World, zero with { Fields = field })], []), patches), enabled);
            Assert.Equal(canonical, StaticRenderFacts.Resolve(r, 42, 43, identity, canonical));
        }
    }
}
