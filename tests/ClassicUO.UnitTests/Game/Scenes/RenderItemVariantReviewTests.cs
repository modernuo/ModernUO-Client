using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Input;
using ClassicUO.Network;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public class RenderItemVariantReviewTests
{
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static void Set(object target,string field,object value) => target.GetType().GetField(field,Private).SetValue(target,value);
    private static T Get<T>(object target,string field) => (T)target.GetType().GetField(field,Private).GetValue(target);
    private static World WorldWithPlayer()
    {
        var world=new World(); world.CreatePlayer(1,new List<SkillEntry>()); world.RangeSize=new(1,1); return world;
    }

    [Theory]
    [InlineData(false,true)] [InlineData(true,true)] [InlineData(false,false)] [InlineData(true,false)]
    public void Metadata_cannot_change_overhead_drop_packet_destination(bool enabled,bool sameProtocolGraphic)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        var sourceFacts=new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0)
            { AmountVariants=new([new(2,900),new(6,901)]) };
        fixture.Metadata(new RenderMetadata([new(42,sourceFacts),new(43,sourceFacts with { AmountVariants=new([new(0,901)]) })]));
        var tiles=fixture.Seam.Game.UO.FileManager.TileData.StaticData;
        tiles[42]=tiles[43]=new StaticTiles { Flags=TileFlag.Generic };
        var world=WorldWithPlayer();
        var source=world.Writer.UpsertWorldItem(0x40000001,42,0,6,1,1,0,0,0,0,0,out _,out _);
        var target=world.Writer.UpsertWorldItem(0x40000002,(ushort)(sameProtocolGraphic?42:43),0,2,1,1,0,0,0,0,0,out _,out _);
        var (client,socket)=OutgoingPacketTests.Connected();
        var property=typeof(NetClient).GetProperty(nameof(NetClient.Socket)); var previous=property.GetValue(null);
        property.SetValue(null,client);
        var gump=new NameOverheadGump(world,target.Serial);
        try
        {
            fixture.Seam.Game.UO.GameCursor.ItemHold.Set(source,6);
            typeof(NameOverheadGump).GetMethod("OnMouseUp",Private).Invoke(gump,new object[] {0,0,MouseButtonType.Left});
            client.Flush();
            if (sameProtocolGraphic)
            {
                Assert.NotEmpty(socket.Bytes);
                var bytes=socket.Bytes.ToArray(); Assert.Equal(0x08,bytes[0]);
                Assert.Equal(target.Serial,BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(bytes.Length-4)));
            }
            else Assert.Empty(socket.Bytes);
            Assert.Equal((ushort)42,source.DisplayedGraphic);
            Assert.Equal((ushort)6,source.Amount);
        }
        finally { gump.Dispose(); property.SetValue(null,previous); }
    }

    [Theory]
    [InlineData(false,0)] [InlineData(true,0)] [InlineData(false,1)] [InlineData(true,1)]
    [InlineData(false,2)] [InlineData(true,2)] [InlineData(false,3)] [InlineData(true,3)]
    public void Both_chunk_caches_refuse_authored_appearance_instead_of_reusing_incomplete_mouse_boxes(bool enabled,int category)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        ItemVisualFacts facts=category switch
        {
            0=>new(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,77)]) },
            1=>new(ItemVisualFields.StackOffset,0,0,0) { StackOffset=new(300,0) },
            2=>new(ItemVisualFields.FieldReplacement,0,0,0) { FieldReplacement=new(77,0) },
            _=>default
        };
        fixture.Metadata(new RenderMetadata(category==3?[]:[new(1,facts)],category==3?
            [new(1,RenderContext.World,new() { Fields=StaticVisualFields.Field,Field=FieldVisualClass.Fire })]:[],[]));
        var world=new World(); var chunk=new Chunk(world);
        var item=LegacyChunkItemEligibilityTests.Ground(world,chunk); var data=new StaticTiles { Height=1 };
        Assert.Equal(enabled?1:0,ChunkItemRules.Reason(item,ref data,100,100,false,150,null));
        Assert.Equal(enabled?1:0,ChunkItemRules.LegacyReason(item,chunk,ref data,100,100,false,150,null,null));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Gpu_generation_changes_on_both_switch_transitions_before_trusted_tiles_can_serve(bool initial)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(initial);
        var scene=new GameScene(WorldWithPlayer());
        Set(scene,"_gpuSkipEnabled",true);
        Set(scene,"_gpuWorld",RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
        var begin=typeof(GameScene).GetMethod("GpuItemCacheBegin",Private);
        begin.Invoke(scene,new object[] {false}); int generation=Get<int>(scene,"_gpuItemGeneration");
        Settings.GlobalSettings.RenderMetadata=!initial;
        begin.Invoke(scene,new object[] {false}); Assert.Equal(generation+1,Get<int>(scene,"_gpuItemGeneration"));
        begin.Invoke(scene,new object[] {false}); Assert.Equal(generation+1,Get<int>(scene,"_gpuItemGeneration"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Legacy_generation_changes_on_both_switch_transitions_before_trusted_tiles_can_serve(bool initial)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(initial);
        var scene=new GameScene(WorldWithPlayer());
        var batcher=(UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        typeof(UltimaBatcher2D).GetProperty(nameof(UltimaBatcher2D.SupportsInstancing)).SetValue(batcher,true);
        var oldChunk=LegacyChunkItems.OverrideForTests; var oldInstances=LegacyInstancedSprites.OverrideForTests;
        var oldDepth=DepthModel.OverrideForTests; var profile=ProfileManager.CurrentProfile; bool oldCot=profile.UseCircleOfTransparency;
        var begin=typeof(GameScene).GetMethod("LegacyItemCacheBegin",Private).MakeGenericMethod(typeof(int));
        void Frame()
        {
            var admission=new LegacyItemAdmission(); admission.BeginFrame(true);
            for (int i=0;i<512;i++) admission.ObserveItem();
            Set(scene,"_legacyItemAdmission",admission); begin.Invoke(scene,new object[] {batcher,false});
            Assert.True(Get<bool>(scene,"_legacyItemsOn"));
        }
        try
        {
            LegacyChunkItems.OverrideForTests=true; LegacyInstancedSprites.OverrideForTests=true;
            DepthModel.OverrideForTests=false; profile.UseCircleOfTransparency=false;
            Frame(); int generation=Get<int>(scene,"_legacyGeneration");
            Settings.GlobalSettings.RenderMetadata=!initial; Frame(); Assert.Equal(generation+1,Get<int>(scene,"_legacyGeneration"));
            Frame(); Assert.Equal(generation+1,Get<int>(scene,"_legacyGeneration"));
        }
        finally { LegacyChunkItems.OverrideForTests=oldChunk; LegacyInstancedSprites.OverrideForTests=oldInstances;
            DepthModel.OverrideForTests=oldDepth; profile.UseCircleOfTransparency=oldCot; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Drawn_variant_field_rows_apply_to_nonanimated_original_and_light_geometry(bool enabled)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        var facts=new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,0x0E76)]) };
        fixture.Metadata(new RenderMetadata([new(0x0E75,facts)],
            [new(0x0E76,RenderContext.World,new() { Fields=StaticVisualFields.FieldReplacement,FieldReplacement=new(0x0A15,0) })],[]));
        var (arts,_)=DynamicSpriteTests.ArtFixture(); fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(arts.PackSpriteEntries);
        var world=new World(); var item=world.Writer.UpsertWorldItem(0x40000001,0x0E75,0,2,1,1,0,0,0,0,0,out _,out _);
        var profile=ProfileManager.CurrentProfile; int old=profile.FieldsType;
        try
        {
            profile.FieldsType=2; ItemSpriteInput.BeginFrame(); ItemSpriteInput.Gather(item,out var input);
            Assert.Equal(enabled,input.ReplaceFields);
            Assert.Equal(enabled?(ushort)0x0A15:(ushort)0x0E75,StaticRenderFacts.DrawnFrame(item));
        }
        finally { profile.FieldsType=old; ItemSpriteInput.BeginFrame(); }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Unaffected_field_replacement_keeps_raw_graphic_fallback_for_multis(bool enabled)
    {
        var r=new RenderFactResolver(RenderMetadata.Empty,enabled);
        var input=new ItemSpriteExtract.HueInput { RawGraphic=42,Graphic=0x398C,OnGround=true,ReplaceFields=true,Multi=true };
        ItemSpriteExtract.ChooseHue(input,r,out ushort graphic,out _,out _);
        Assert.Equal((ushort)0x398C,graphic);
        input.RawGraphic=0x398C; input.Graphic=42;
        ItemSpriteExtract.ChooseHue(input,r,out graphic,out ushort hue,out _);
        Assert.Equal((ushort)0x1826,graphic); Assert.Equal((ushort)0x20,hue);
    }

    [Theory]
    [InlineData(false,-300)] [InlineData(true,-300)] [InlineData(false,300)] [InlineData(true,300)]
    public void Already_reached_margin_object_with_visible_copy_is_not_rejected(bool enabled,int offset)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([new(0x0E75,new ItemVisualFacts(ItemVisualFields.StackOffset,0,0,0) { StackOffset=new((short)offset,0) })]));
        var (arts,_)=DynamicSpriteTests.ArtFixture(); fixture.Seam.Game.UO.FileManager.Arts.SetTablesForTests(arts.PackSpriteEntries);
        var world=new World(); var item=world.Writer.UpsertWorldItem(0x40000001,0x0E75,0,2,1,1,0,0,0,0,0,out _,out _);
        item.AlphaHue=255; var scene=new GameScene(world);
        Set(scene,"_viewMinPixel",new Vector2(0,0)); Set(scene,"_viewMaxPixel",new Vector2(100,100));
        bool skipped=(bool)typeof(GameScene).GetMethod("RingSkipsAt",Private).Invoke(scene,new object[] {item,-offset,50});
        Assert.Equal(!enabled,skipped);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Selected_animation_marks_real_walk_for_next_visual_deadline(bool enabled)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        fixture.Metadata(new RenderMetadata([new(1,new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(0,77)]) })]));
        var tiles=fixture.Seam.Game.UO.FileManager.TileData.StaticData; tiles[77]=new StaticTiles { Flags=TileFlag.Animation };
        var world=WorldWithPlayer(); var chunk=new Chunk(world); var item=LegacyChunkItemEligibilityTests.Ground(world,chunk);
        item.AlphaHue=0; item.AlphaSnap=false; item.RealScreenPosition=Point.Zero;
        var scene=new GameScene(world); Set(scene,"_minPixel",new Vector2(-100,-100)); Set(scene,"_maxPixel",new Vector2(100,100));
        Set(scene,"_maxZ",(sbyte)0); Set(scene,"_maxGroundZ",(sbyte)100);
        typeof(GameScene).GetMethod("AddTileToRenderListCore",Private).MakeGenericMethod(typeof(NormalTraversal)).Invoke(scene,
            new object[] {item,false,150,chunk,false,false,true,false});
        Assert.Equal(enabled,Get<bool>(scene,"_animatedArtInView"));
    }

    [Fact]
    public void Per_row_variant_cap_is_checked_before_allocating_untrusted_list()
    {
        var row=new byte[28]; BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(2),(ushort)ItemVisualFields.AmountVariants);
        BinaryPrimitives.WriteUInt32LittleEndian(row.AsSpan(16),65537);
        var table=new RenderMetadataTable(RenderMetadataFamily.Items,2,28,new string('a',64),row,[],new byte[65537*4]);
        void Read()
        {
            try { RenderMetadataFile.ReadItems(table); Assert.Fail("invalid row admitted"); }
            catch (System.IO.InvalidDataException) { }
        }
        AllocationAssert.AtMost(4096,Read);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Final_field_art_contributes_static_facts_after_original_item_selection(bool enabled)
    {
        using var fixture=new RenderStaticIntegrationTests.Session(enabled);
        var amount=new ItemVisualFacts(ItemVisualFields.AmountVariants,0,0,0) { AmountVariants=new([new(2,77)]) };
        fixture.Metadata(new RenderMetadata([new(42,amount)], [
            new(77,RenderContext.World,new() { Fields=StaticVisualFields.FieldReplacement,FieldReplacement=new(99,0) }),
            new(99,RenderContext.World,new() { Fields=StaticVisualFields.LightShape,LightShape=123 })],[]));
        var item=new World().Writer.UpsertWorldItem(0x40000001,42,0,2,1,1,0,0,0,0,0,out _,out _);
        var profile=ProfileManager.CurrentProfile; int old=profile.FieldsType;
        try { profile.FieldsType=2; Assert.Equal(enabled?(byte)123:(byte)0,StaticRenderFacts.For(item).LightShape); }
        finally { profile.FieldsType=old; }
    }
}
