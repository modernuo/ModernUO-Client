using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Renderer;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.Ecs;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public class RenderItemVariantTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Custom_amount_variants_draw_one_noncontiguous_sprite(bool enabled)
    {
        var facts = new ItemVisualFacts(ItemVisualFields.AmountVariants, 0, 0, 0)
        { AmountVariants = new ItemAmountVariants([new(2, 0x0E76), new(6, 0x0A15)]) };
        var resolver = new RenderFactResolver(new RenderMetadata([new(0x0E75, facts)]), enabled);
        var (arts, _) = DynamicSpriteTests.ArtFixture();
        var extract = new ItemSpriteExtract(arts, null) { PoseResolverForTests = resolver };
        var input = new ItemSpriteInput { Graphic = 0x0E75, Amount = 6, TileStackable = true,
            AllowedToDraw = true, AlphaHue = 255, OnGround = true };
        Assert.True(extract.Select(in input, false, 700, 300, 1));
        Assert.Equal(enabled ? 1 : 2, extract.Selected.Length);
        Assert.Equal(enabled ? 0x0A15u : 0x0E75u, extract.Selected[^1].Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_stack_offset_composes_with_item_offset_and_preview(bool enabled)
    {
        var facts = new ItemVisualFacts(ItemVisualFields.StackOffset, 0, 0, 0) { StackOffset = new(17, -12) };
        var resolver = new RenderFactResolver(new RenderMetadata([new(0x0E75, facts)]), enabled);
        var (arts, _) = DynamicSpriteTests.ArtFixture();
        var extract = new ItemSpriteExtract(arts, null) { PoseResolverForTests = resolver };
        var input = new ItemSpriteInput { Graphic = 0x0E75, Amount = 2, TileStackable = true,
            AllowedToDraw = true, AlphaHue = 255, PlacementPreview = true, Offset = new(3, 4, 5) };
        Assert.True(extract.Select(in input, false, 700, 300, 1));
        Assert.Equal(2, extract.Selected.Length);
        var copy = extract.Selected[0]; var main = extract.Selected[1];
        Assert.Equal(enabled ? 17 : -5, copy.X - main.X);
        Assert.Equal(enabled ? -12 : -5, copy.Y - main.Y);
        Assert.Equal(703, main.X); Assert.Equal(293, main.Y);
        Assert.Equal(0.5f, main.Hue.Z); Assert.Equal(1f, copy.Hue.Z);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Custom_field_replacement_uses_original_identity_and_explicit_zero(bool enabled)
    {
        var metadata = new RenderMetadata([new(0x0E75,
            new ItemVisualFacts(ItemVisualFields.FieldReplacement, 0, 0, 0)
            { FieldReplacement = new(0x0A15, 0) })]);
        var (arts, _) = DynamicSpriteTests.ArtFixture();
        var extract = new ItemSpriteExtract(arts, null) { PoseResolverForTests = new(metadata, enabled) };
        var input = new ItemSpriteInput { Graphic = 0x0E75, Hue = 0x55, Amount = 1,
            AllowedToDraw = true, AlphaHue = 255, OnGround = true, ReplaceFields = true };
        Assert.True(extract.Select(in input, false, 700, 300, 1));
        Assert.Equal(enabled ? 0x0A15u : 0x0E75u, extract.Selected[0].Id);
        Assert.Equal(enabled ? 0f : 0x54, extract.Selected[0].Hue.X);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Every_coin_boundary_and_absent_data_keep_frozen_outputs(bool enabled)
    {
        var records = new List<RenderItemRecord>();
        foreach (ushort g in new ushort[] { 0x0EEA, 0x0EED, 0x0EF0 })
            records.Add(new(g, new ItemVisualFacts(ItemVisualFields.AmountVariants, 0, 0, 0)
                { AmountVariants = new([new(2, (ushort)(g + 1)), new(6, (ushort)(g + 2))]) }));
        var r = new RenderFactResolver(new RenderMetadata(records), enabled);
        foreach (ushort g in new ushort[] { 0x0EEA, 0x0EED, 0x0EF0 })
        foreach (var pair in new (ushort Amount, int Add)[] { (0,0), (1,0), (2,1), (5,1), (6,2), (65535,2) })
        {
            var result = ItemVisualRules.Resolve(r, g, pair.Amount, false, 0, true);
            Assert.Equal(g + pair.Add, result.Graphic);
            Assert.False(result.Stack);
        }
        Assert.Equal(new ResolvedItemVisual(42, true, new(-5,-5)), ItemVisualRules.Resolve(r, 42, 2, false, 0, true));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Explicit_zero_and_empty_variants_are_present_and_corpse_multi_stay_canonical(bool enabled)
    {
        var f = new ItemVisualFacts(ItemVisualFields.AmountVariants | ItemVisualFields.StackOffset, 0, 0, 0)
        { AmountVariants = new([]), StackOffset = default };
        var r = new RenderFactResolver(new RenderMetadata([new(0x0EEA,f),new(0x2006,f),new(42,f)]), enabled);
        var coin = ItemVisualRules.Resolve(r, 0x0EEA, 100, false, 0, true);
        Assert.Equal(enabled ? 0x0EEA : 0x0EEC, coin.Graphic);
        Assert.Equal(enabled ? default : new StaticPixelPoint(-5,-5), coin.StackOffset);
        Assert.Equal(0x2006, ItemVisualRules.Resolve(r, 0x2006, 0x190, false, 0, true).Graphic);
        Assert.Equal(77, ItemVisualRules.Resolve(r, 42, 2, true, 77, true).Graphic);
        Assert.False(ItemVisualRules.Resolve(r, 42, 2, true, 77, true).Stack);
    }

    [Theory]
    [InlineData(-17,-12)] [InlineData(17,12)] [InlineData(0,0)] [InlineData(17,-12)]
    public void Stack_bounds_contain_every_drawn_pixel(int dx, int dy)
    {
        var visual = new ResolvedItemVisual(42, true, new((short)dx,(short)dy));
        for (int y = 0; y < 60; y++)
        for (int x = 0; x < 44; x++)
        {
            Assert.False(Item.OutsidePickBounds(0,16,x,y,visual));
            Assert.False(Item.OutsidePickBounds(0,16,x+dx,y+dy,visual));
        }
        Assert.True(Item.OutsidePickBounds(0,16,100,100,visual));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Field_classes_colors_and_original_drawn_clear_have_shared_precedence(bool enabled)
    {
        foreach (var pair in new (FieldVisualClass Kind, ushort Hue)[] {
            (FieldVisualClass.Fire,0x20), (FieldVisualClass.Paralyze,0x58), (FieldVisualClass.Energy,0x70),
            (FieldVisualClass.Poison,0x44), (FieldVisualClass.Stone,0x38A) })
        {
            var original = new StaticVisualFacts { Fields = StaticVisualFields.Field, Field = pair.Kind };
            var r = new RenderFactResolver(new RenderMetadata([], [new(42,RenderContext.World,original)], []), enabled);
            Assert.Equal(enabled, StaticFilters.FieldAppearance(r,42,43,out var replacement));
            if (enabled) { Assert.Equal((ushort)0x1826,replacement.Graphic); Assert.Equal(pair.Hue,replacement.Hue); }
            r = new(new RenderMetadata([], [new(42,RenderContext.World,original),
                new(43,RenderContext.World,new() { Fields=StaticVisualFields.Field, Field=FieldVisualClass.None })], []), enabled);
            Assert.False(StaticFilters.FieldAppearance(r,42,43,out _));
            r = new(new RenderMetadata([], [new(42,RenderContext.World,original),
                new(43,RenderContext.World,new() { ClearFields=StaticVisualFields.Field })], []), enabled);
            Assert.False(StaticFilters.FieldAppearance(r,42,43,out _));
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Amount_gather_display_and_cached_signatures_follow_switch_without_world_writes(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var f = new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,77)]) };
        fixture.Metadata(new RenderMetadata([new(42,f)]));
        var world = new World(); var item = world.GetOrCreateItem(0x40000001);
        item.TestSetGraphic(42); item.TestSetAmount(6); world.Ecs.Sync(item);
        var input = default(ItemSpriteInput);
        ItemSpriteInput.ReadRecord(item,fixture.Seam.Game.UO.FileManager.TileData.StaticData,ref input,out _);
        Assert.Equal(enabled ? 6 : 0,input.Amount);
        Assert.Equal(enabled ? 77 : 42,item.WorldDisplayedGraphic);
        Assert.Equal(42,item.DisplayedGraphic);
        Assert.Equal((ushort)42,item.Graphic); Assert.Equal((ushort)6,item.Amount);
        ChunkItemRules.Signature(item,false,18,out ulong a,out ulong b);
        Settings.GlobalSettings.RenderMetadata=!enabled;
        ChunkItemRules.Signature(item,false,18,out ulong otherA,out ulong otherB);
        Assert.Equal(a,otherA); Assert.NotEqual(b,otherB);
    }

    [Fact]
    public void Schema2_pack_admission_and_bad_descriptor_are_atomic()
    {
        var f = new ItemVisualFacts(ItemVisualFields.StackOffset,0,0,0) { StackOffset=new(17,-12) };
        using var fixture = new RenderMountMetadataTests.PackFixture(new RenderMetadata([new(42,f)]));
        fixture.Manifest.RenderMetadata[0].Schema=2; fixture.SaveManifest();
        using (var pack = PackAssets.OpenForTests(fixture.Root))
        { Assert.Null(pack.RenderMetadataReason); Assert.Equal(f,pack.RenderMetadata.ResolveItem(42)); }
        fixture.Manifest.RenderMetadata[0].Schema=1; fixture.SaveManifest();
        using (var pack = PackAssets.OpenForTests(fixture.Root))
        { Assert.NotNull(pack.RenderMetadataReason); Assert.Equal(default,pack.RenderMetadata.ResolveItem(42)); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Warmed_selection_and_both_renderer_records_allocate_nothing(bool enabled)
    {
        var f=new ItemVisualFacts(ItemVisualFields.StackOffset,0,0,0) { StackOffset=new(17,-12) };
        var (arts,tables)=DynamicSpriteTests.ArtFixture();
        var extract=new ItemSpriteExtract(arts,null) { PoseResolverForTests=new(new RenderMetadata([new(0x0E75,f)]),enabled) };
        var input=new ItemSpriteInput { Graphic=0x0E75,Amount=6,TileStackable=true,AllowedToDraw=true,AlphaHue=255 };
        void Batch()
        {
            for (int i=0;i<1000;i++)
            { extract.Select(input,false,700,300,1); extract.Emit(input,tables,0,0,700,300,1); }
        }
        AllocationAssert.Zero(Batch);
        Assert.Equal(2,extract.Instances.Length);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Actual_picker_hits_displaced_copy_with_both_early_rejects_enabled(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var facts = new ItemVisualFacts(ItemVisualFields.StackOffset,0,0,0) { StackOffset=new(300,-12) };
        fixture.Metadata(new RenderMetadata([new(0x0E75,facts)]));
        var (arts,_) = DynamicSpriteTests.ArtFixture();
        var loader=fixture.Seam.Game.UO.FileManager.Arts;
        loader.SetTablesForTests(arts.PackSpriteEntries);
        fixture.Seam.Game.UO.FileManager.TileData.StaticData[0x0E75] = new StaticTiles { Flags=TileFlag.Generic };
        fixture.Seam.Game.UO.Arts.SetResidentForTests(0x0E75,
            ClassicUO.UnitTests.Network.Packets.GameSeam.TextureWithoutDevice(),44,60);
        var picker=(PixelPicker)fixture.Seam.Game.UO.Arts.GetType().GetField("_picker",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(fixture.Seam.Game.UO.Arts);
        picker.Set(0x0E75,44,60,Enumerable.Repeat(uint.MaxValue,44*60).ToArray());
        var world=new World();
        var item=world.Writer.UpsertWorldItem(0x40000001,0x0E75,0,2,1000,1000,0,0,0,0,0,out _,out _);
        item.RealScreenPosition=new(100,200);
        var mouse=SelectedObject.TranslatedMousePositionByViewport; var selected=SelectedObject.Object;
        bool active=PickBox.ItemActive; var pickOverride=ItemPick.OverrideForTests;
        try
        {
            PickBox.SetBounds(44,60); PickBox.ItemActive=true; ItemPick.OverrideForTests=true;
            SelectedObject.Object=null; SelectedObject.TranslatedMousePositionByViewport=new(443,172);
            Assert.Equal(enabled,item.CheckMouseSelection());
            AllocationAssert.Zero(() => item.CheckMouseSelection(),operationsPerBatch:100);
        }
        finally
        {
            SelectedObject.TranslatedMousePositionByViewport=mouse; SelectedObject.Object=selected;
            PickBox.ItemActive=active; ItemPick.OverrideForTests=pickOverride;
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Animation_offset_applies_after_amount_selection_in_both_renderer_records(bool enabled)
    {
        var facts=new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,0x0E76)]) };
        var (arts,tables)=DynamicSpriteTests.ArtFixture();
        arts.GetEntry(0x0E76+0x4000).AnimOffset=1;
        var extract=new ItemSpriteExtract(arts,null) { PoseResolverForTests=new(new RenderMetadata([new(0x0E75,facts)]),enabled) };
        var input=new ItemSpriteInput { Graphic=0x0E75,Amount=2,AllowedToDraw=true,AlphaHue=255 };
        extract.Select(input,false,100,200,1);
        Assert.Equal(enabled ? 0x0E77u : 0x0E75u,extract.Selected[0].Id);
        var selected=extract.Selected[0];
        extract.Emit(input,tables,0,0,100,200,1);
        SpriteInstance[] expected=new SpriteInstance[2]; int count=0;
        GpuSpriteResolve.Resolve(tables,selected,0,0,ref expected,ref count);
        Assert.Equal(expected[0],extract.Instances[0]);
    }


    [Theory]
    [InlineData(false,false)] [InlineData(true,false)]
    [InlineData(false,true)] [InlineData(true,true)]
    public void Actual_picker_uses_variant_animation_frame_without_changing_protocol_graphic(bool enabled, bool fieldSelection)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        var facts = fieldSelection
            ? new ItemVisualFacts(ItemVisualFields.FieldReplacement,0,0,0) { FieldReplacement=new(0x0E76,0) }
            : new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,0x0E76)]) };
        fixture.Metadata(new RenderMetadata([new(0x0E75,facts)]));
        var (arts,_) = DynamicSpriteTests.ArtFixture();
        arts.PackSpriteEntries[0x0E77+0x4000]=arts.PackSpriteEntries[0x0E75+0x4000];
        var loader=fixture.Seam.Game.UO.FileManager.Arts; loader.SetTablesForTests(arts.PackSpriteEntries);
        loader.GetEntry(0x0E76+0x4000).AnimOffset=1;
        foreach (uint graphic in new uint[] { 0x0E75,0x0E76,0x0E77 })
            fixture.Seam.Game.UO.Arts.SetResidentForTests(graphic,
                ClassicUO.UnitTests.Network.Packets.GameSeam.TextureWithoutDevice(),44,60);
        var picker=(PixelPicker)fixture.Seam.Game.UO.Arts.GetType().GetField("_picker",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(fixture.Seam.Game.UO.Arts);
        picker.Set(0x0E75,44,60,new uint[44*60]); picker.Set(0x0E76,44,60,new uint[44*60]);
        picker.Set(0x0E77,44,60,Enumerable.Repeat(uint.MaxValue,44*60).ToArray());
        var world=new World();
        var item=world.Writer.UpsertWorldItem(0x40000001,0x0E75,0,2,1000,1000,0,0,0,0,0,out _,out _);
        item.RealScreenPosition=new(100,200);
        var mouse=SelectedObject.TranslatedMousePositionByViewport; var selected=SelectedObject.Object;
        bool active=PickBox.ItemActive;
        var profile=ClassicUO.Configuration.ProfileManager.CurrentProfile;
        int fieldsType=profile.FieldsType; profile.FieldsType=2;
        try
        {
            PickBox.ItemActive=false; SelectedObject.Object=null;
            SelectedObject.TranslatedMousePositionByViewport=new(110,194);
            Assert.Equal(enabled,item.CheckMouseSelection());
            Assert.Equal((ushort)0x0E75,item.Graphic); Assert.Equal((ushort)2,item.Amount);
        }
        finally
        { SelectedObject.TranslatedMousePositionByViewport=mouse; SelectedObject.Object=selected; PickBox.ItemActive=active; profile.FieldsType=fieldsType; }
    }


    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Item_field_context_overrides_world_class_without_changing_world_or_effect_facts(bool enabled)
    {
        foreach (var pair in new (FieldVisualClass Kind, ushort Hue)[] { (FieldVisualClass.None,0),
            (FieldVisualClass.Fire,32), (FieldVisualClass.Paralyze,88), (FieldVisualClass.Energy,112),
            (FieldVisualClass.Poison,68), (FieldVisualClass.Stone,906) })
        {
            var item=new ItemVisualFacts(ItemVisualFields.Field,0,0,0) { Field=pair.Kind };
            var metadata=new RenderMetadata([new(42,item)], [new(42,RenderContext.World,
                new() { Fields=StaticVisualFields.Field, Field=FieldVisualClass.Fire }),
                new(42,RenderContext.Effect,new() { Fields=StaticVisualFields.Field, Field=FieldVisualClass.Energy })], []);
            var r=new RenderFactResolver(metadata,enabled);
            bool present=StaticFilters.FieldAppearance(r,42,42,out var replacement);
            Assert.Equal(enabled && pair.Kind!=FieldVisualClass.None,present);
            Assert.Equal(enabled ? FieldVisualClass.Fire : FieldVisualClass.None,StaticFilters.FieldClass(r,42,42));
            if (present) Assert.Equal(new FieldReplacement(0x1826,pair.Hue),replacement);
            Assert.Equal(FieldVisualClass.Energy,metadata.ResolveStatic(42,42,default,RenderContext.Effect).Field);
#if CUO_DEVTOOLS
            Assert.False(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.DifferentField(r,42,42,present,replacement));
            Assert.True(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.DifferentField(r,42,42,!present,replacement));
            if (present) Assert.True(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.DifferentField(r,42,42,present,new(0x1826,7)));
#endif
        }
    }


    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Gather_admits_explicit_field_appearance_without_a_duplicate_animation_flag(bool enabled)
    {
        using var fixture = new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([new(0x0E75,new ItemVisualFacts(ItemVisualFields.FieldReplacement,0,0,0)
            { FieldReplacement=new(0x0E76,0) })]));
        var (arts,_) = DynamicSpriteTests.ArtFixture();
        fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(arts.PackSpriteEntries);
        var world=new World();
        var item=world.Writer.UpsertWorldItem(0x40000001,0x0E75,0,1,1000,1000,0,0,0,0,0,out _,out _);
        var profile=ProfileManager.CurrentProfile; int fieldsType=profile.FieldsType;
        try
        {
            profile.FieldsType=2; ItemSpriteInput.BeginFrame(); ItemSpriteInput.Gather(item,out var input);
            Assert.True(input.AllowedToDraw); Assert.False(input.TileAnimated);
            Assert.Equal(enabled,input.ReplaceFields);
        }
        finally { profile.FieldsType=fieldsType; ItemSpriteInput.BeginFrame(); }
    }

#if CUO_DEVTOOLS
    [Fact]
    public void Checker_detects_wrong_graphic_missing_copy_and_wrong_offset()
    {
        var r=new RenderFactResolver(RenderMetadata.Empty,false);
        Assert.False(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.Different(r,42,2,false,0,true,new(42,true,new(-5,-5))));
        Assert.True(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.Different(r,42,2,false,0,true,new(43,true,new(-5,-5))));
        Assert.True(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.Different(r,42,2,false,0,true,new(42,false,new(-5,-5))));
        Assert.True(global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.Different(r,42,2,false,0,true,new(42,true,new(0,0))));
    }
#endif
}
