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
public class T15aRereviewExpandedTests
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
  foreach(ushort g in new ushort[]{0x0EEA,0x0EED,0x0EF0,0x0E75,0x398C,0x3967,0x3946,0x3914,0x82,0x3E02,0x3E0B})
  foreach(ushort amount in new ushort[]{0,1,2,5,6,65535})
  foreach(bool multi in new[]{false,true})
  foreach(bool field in new[]{false,true})
  foreach(bool stack in new[]{false,true})
  foreach(bool preview in new[]{false,true})
  foreach(bool boatOffset in new[]{false,true})
  foreach(bool animated in new[]{false,true})
  {
   var input=new ItemSpriteInput { Graphic=g,Amount=amount,Multi=multi,MultiGraphic=0x0E75,
    TileStackable=stack,TileAnimated=animated,OnGround=true,ReplaceFields=field&&animated,PlacementPreview=multi&&preview,
    AllowedToDraw=true,AlphaHue=177,Hue=23,Offset=boatOffset?new Vector3(3,4,5):default,X=100,Y=200,Z=7 };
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

}
