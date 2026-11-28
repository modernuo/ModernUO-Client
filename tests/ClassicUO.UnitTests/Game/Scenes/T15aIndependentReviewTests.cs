using System;
using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.Ecs;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;
namespace ClassicUO.UnitTests.Game.Scenes;
[Collection("SpanBuffersCollection")]
public class T15aIndependentReviewTests
{
 [Theory]
 [InlineData(false,false)] [InlineData(true,false)] [InlineData(false,true)] [InlineData(true,true)]
 public void No_item_rows_match_actual_base_selector_and_gpu_bytes(bool enabled,bool staticDefaults)
 {
  using var session=new RenderStaticIntegrationTests.Session(enabled);
  session.Metadata(staticDefaults ? new RenderMetadata([],Uo.Converter.RenderStaticSeed.Statics().Rows.ToArray(),[]) : RenderMetadata.Empty);
  var (arts,tables)=DynamicSpriteTests.ArtFixture();
  var old=new FrozenItemSpriteExtract(arts,null); var current=new ItemSpriteExtract(arts,null);
  arts.GetEntry(0x0E75+0x4000).AnimOffset=1;
  foreach(ushort g in new ushort[]{0x0EEA,0x0EED,0x0EF0,0x0E75,0x398C,0x3967,0x3946,0x3914,0x82})
  foreach(ushort amount in new ushort[]{0,1,2,5,6,65535})
  foreach(bool multi in new[]{false,true})
  foreach(bool field in new[]{false,true})
  {
   var input=new ItemSpriteInput { Graphic=g,Amount=amount,Multi=multi,MultiGraphic=0x0E75,
    TileStackable=true,TileAnimated=true,OnGround=true,ReplaceFields=field,PlacementPreview=multi,
    AllowedToDraw=true,AlphaHue=177,Hue=23,Offset=new Vector3(3,4,5),X=100,Y=200,Z=7 };
   object frozen=new FrozenItemSpriteInput();
   foreach(var f in typeof(ItemSpriteInput).GetFields(BindingFlags.Public|BindingFlags.Instance))
    typeof(FrozenItemSpriteInput).GetField(f.Name).SetValue(frozen,f.GetValue(input));
   var baseline=(FrozenItemSpriteInput)frozen;
   Assert.Equal(old.Select(baseline,false,700,300,1),current.Select(input,false,700,300,1));
   Assert.Equal(MemoryMarshal.AsBytes(old.Selected).ToArray(),MemoryMarshal.AsBytes(current.Selected).ToArray());
   old.Emit(baseline,tables,10,20,700,300,1); current.Emit(input,tables,10,20,700,300,1);
   Assert.Equal(MemoryMarshal.AsBytes(old.Instances).ToArray(),MemoryMarshal.AsBytes(current.Instances).ToArray());
   Assert.Equal(old.ArtPickW,current.ArtPickW); Assert.Equal(old.ArtPickH,current.ArtPickH);
   Assert.Equal(old.Light,current.Light); Assert.Equal(old.LightX,current.LightX); Assert.Equal(old.LightY,current.LightY);
  }
 }
 [Theory]
 [InlineData(false)] [InlineData(true)]
 public void No_item_rows_preserve_existing_static_field_override_for_multi(bool enabled)
 {
  using var session=new RenderStaticIntegrationTests.Session(enabled);
  session.Metadata(new RenderMetadata([], [new(42,RenderContext.World,new(){Fields=StaticVisualFields.Field,Field=FieldVisualClass.Fire})], []));
  var (arts,tables)=DynamicSpriteTests.ArtFixture();
  var old=new FrozenItemSpriteExtract(arts,null); var current=new ItemSpriteExtract(arts,null);
  var before=new FrozenItemSpriteInput {Graphic=42,Multi=true,MultiGraphic=0x0E75,OnGround=true,ReplaceFields=true,TileAnimated=true,AllowedToDraw=true,AlphaHue=255};
  var after=new ItemSpriteInput {Graphic=42,Multi=true,MultiGraphic=0x0E75,OnGround=true,ReplaceFields=true,TileAnimated=true,AllowedToDraw=true,AlphaHue=255};
  old.Select(before,false,100,200,1); current.Select(after,false,100,200,1);
  Assert.Equal(enabled ? 0x1826u : 0x0E75u,old.Selected[0].Id);
  var wanted=old.Selected.ToArray(); var actual=current.Selected.ToArray();
  old.Emit(before,tables,0,0,100,200,1); current.Emit(after,tables,0,0,100,200,1);
  Assert.True(wanted[0].Id==actual[0].Id && wanted[0].Hue==actual[0].Hue && old.Instances.SequenceEqual(current.Instances),
   $"base id={wanted[0].Id:X4} hue={wanted[0].Hue}, head id={actual[0].Id:X4} hue={actual[0].Hue}; GPU bytes equal={MemoryMarshal.AsBytes(old.Instances).SequenceEqual(MemoryMarshal.AsBytes(current.Instances))}");
 }
 [Theory]
 [InlineData(false,0)] [InlineData(true,0)]
 [InlineData(false,1)] [InlineData(true,1)]
 [InlineData(false,2)] [InlineData(true,2)]
 [InlineData(false,3)] [InlineData(true,3)]
 [InlineData(false,4)] [InlineData(true,4)]
 public void No_item_presentation_matches_base_with_static_field_policies(bool enabled,int policy)
 {
  using var session=new RenderStaticIntegrationTests.Session(enabled);
  ushort[] graphics=[42,0x0EEA,0x0EED,0x0EF0,0x0E75,0x398C,0x3967,0x3946,0x3914,0x82];
  session.Metadata(new RenderMetadata([],policy==0?[]:(policy==4?new ushort[]{0x0E75}:graphics).Select(g=>new RenderStaticRecord(g,RenderContext.World,
   policy==3?new(){ClearFields=StaticVisualFields.Field}:new(){Fields=StaticVisualFields.Field,
    Field=policy is 1 or 4?FieldVisualClass.Fire:FieldVisualClass.None})),[]));
  var (arts,tables)=DynamicSpriteTests.ArtFixture();
  arts.GetEntry(0x0E75+0x4000).AnimOffset=1;
  var old=new FrozenItemSpriteExtract(arts,null); var current=new ItemSpriteExtract(arts,null);
  foreach(ushort graphic in graphics)
  foreach(ushort amount in new ushort[]{0,1,2,5,6,65535})
  foreach(bool multi in new[]{false,true})
  foreach(bool fields in new[]{false,true})
  foreach(bool animated in new[]{false,true})
  {
   var input=new ItemSpriteInput { Graphic=graphic,Amount=amount,Multi=multi,MultiGraphic=0x0E75,
    TileStackable=true,TileAnimated=animated,OnGround=true,ReplaceFields=fields&&animated,PlacementPreview=multi,
    AllowedToDraw=true,AlphaHue=177,Hue=23,Offset=new Vector3(3,4,5),X=100,Y=200,Z=7 };
   object frozen=new FrozenItemSpriteInput();
   foreach(var f in typeof(ItemSpriteInput).GetFields(BindingFlags.Public|BindingFlags.Instance))
    typeof(FrozenItemSpriteInput).GetField(f.Name).SetValue(frozen,f.GetValue(input));
   var baseline=(FrozenItemSpriteInput)frozen;
   Assert.Equal(old.Select(baseline,false,700,300,1),current.Select(input,false,700,300,1));
   Assert.Equal(MemoryMarshal.AsBytes(old.Selected).ToArray(),MemoryMarshal.AsBytes(current.Selected).ToArray());
   old.Emit(baseline,tables,10,20,700,300,1); current.Emit(input,tables,10,20,700,300,1);
   Assert.Equal(MemoryMarshal.AsBytes(old.Instances).ToArray(),MemoryMarshal.AsBytes(current.Instances).ToArray());
   Assert.Equal(old.ArtPickW,current.ArtPickW); Assert.Equal(old.ArtPickH,current.ArtPickH);
   Assert.Equal(old.Light,current.Light); Assert.Equal(old.LightX,current.LightX); Assert.Equal(old.LightY,current.LightY);
  }
 }
 [Fact]
 public void Schema2_rejects_independently_mutated_payloads_and_schema1_bytes_stay_frozen()
 {
  var facts=new ItemVisualFacts(ItemVisualFields.AmountVariants|ItemVisualFields.StackOffset,0,0,0){AmountVariants=new([new(2,900),new(6,77)]),StackOffset=new(-5,9)};
  var valid=RenderMetadataFile.Encode(RenderMetadataFile.ItemsTable(new RenderMetadata([new(42,facts)]),new string('a',64)));
  void Reject(Action<byte[]> mutate) {var b=(byte[])valid.Clone(); mutate(b); Assert.Throws<InvalidDataException>(()=>RenderMetadataFile.ReadItems(RenderMetadataFile.DecodeItems(b)));}
  Reject(b=>b[98]=0x80); // unknown field
  Reject(b=>b[100]=255); // mount enum
  Reject(b=>b[98]=4); // absent stack bit with nonzero payload, below
  Reject(b=>b[117]=1); // reserved
  Reject(b=>b[116]=255); // field enum
  Reject(b=>b[118]=1); // absent replacement with payload
  Reject(b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(108),1)); // hole
  Reject(b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(112),65537));
  Reject(b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(112),1)); // trailing array
  Reject(b=>BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(128),2)); // duplicate minimum
  var old=new RenderMetadata([new(42,new ItemVisualFacts(ItemVisualFields.MountBody|ItemVisualFields.RiderOffsetY,MountBodyMode.Explicit,400,-3))]);
  var table=RenderMetadataFile.ItemsTable(old,new string('a',64));
  Assert.Equal((ushort)1,table.Schema); Assert.Equal(8u,table.Stride); Assert.Empty(table.Arrays.ToArray());
  Assert.Equal(new byte[]{42,0,3,0,1,253,144,1},table.Rows.ToArray());
 }
}
