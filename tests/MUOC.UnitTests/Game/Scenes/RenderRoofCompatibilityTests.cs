// Differential and group probes ported from the T12 review.
using System;
using System.IO;
using System.Reflection;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using MUOC.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace MUOC.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderRoofCompatibilityTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    delegate bool Alpha(GameObject obj, in StaticTiles data, out bool selection);
    static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    static void Season(World world, Season season) => typeof(World).GetProperty(nameof(World.Season)).SetValue(world, season);
    static TileFlag Flags(int mask)
    {
        TileFlag[] choices = [TileFlag.Roof, TileFlag.Surface, TileFlag.Background, TileFlag.Wall,
            TileFlag.Foliage, TileFlag.Translucent, TileFlag.Impassable];
        TileFlag result = 0;
        for (int i = 0; i < choices.Length; i++) if ((mask & (1 << i)) != 0) result |= choices[i];
        return result;
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public void CanonicalDifferential(bool enabled, bool groups)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        session.Metadata(RenderMetadata.Empty);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        using var bytes = new MemoryStream();
        using var output = new BinaryWriter(bytes);
        var world = new World(); world.CreatePlayer(1, []);
        var scene = new GameScene(world);
        var alpha = typeof(GameScene).GetMethod("ProcessAlpha", Private).CreateDelegate<Alpha>(scene);
        var needsView = typeof(GameScene).GetMethod("GpuNeedsStaticView", BindingFlags.Static | BindingFlags.NonPublic);
        byte[] heights = [0,1,5,6,20,255];
        int[] zs = [-128,-20,0,15,20,126], players = [-127,-1,5,15,20,127,132];
        ushort[] graphics = [42,0x0C95,0x0CCE];
        for (int mask=0; mask<128; mask++)
        foreach (byte height in heights)
        foreach (ushort graphic in graphics)
        for (int season=0; season<5; season++)
        {
            Season(world,(Season)season);
            ushort drawn = SeasonManager.GetSeasonGraphic(new((Season)season),graphic);
            data[graphic].Flags = Flags(mask); data[graphic].Height=height;
            data[drawn].Flags = Flags(mask); data[drawn].Height=height;
            for (int type=0; type<3; type++)
            {
                GameObject obj;
                if (type==0) obj=Static.Create(world,graphic,0,0);
                else { var m=Multi.Create(world,drawn); /* not swapped; the hash is from when it was */ m.IsCustom=type==2; obj=m; }
                output.Write(obj.Graphic); output.Write(obj.AllowedToDraw);
                foreach (int z in zs)
                {
                    obj.Z=(sbyte)z;
                    foreach (int player in players) output.Write(obj.TransparentTest(player));
                }
                obj.Z=0;
                Set(scene,"_maxZ",127); Set(scene,"_noDrawRoofs",true); Set(scene,"_alphaChanged",true);
                obj.AlphaHue=255;
                for(int step=0;step<12;step++) { output.Write(alpha(obj,in data[drawn],out bool select)); output.Write(select); output.Write(obj.AlphaHue); }
                Set(scene,"_noDrawRoofs",false);
                for(int step=0;step<12;step++) { output.Write(alpha(obj,in data[drawn],out bool select)); output.Write(select); output.Write(obj.AlphaHue); }
                if (obj is Static s)
                {
                    s.InChunkMesh=true;
                    output.Write((bool)needsView.Invoke(null,[s]));
                }
                obj.Destroy();
            }
        }
        var pack = (PackSet)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        var savedPack=BakeJob.Pack;
        try
        {
            pack.StaticFacts=StaticBakeInputs.Build(new(MUOC.Game.Managers.Season.Summer),data); BakeJob.Pack=pack;
            var baked=new StaticTileData[65536];
            for(int mask=0;mask<128;mask++) foreach(byte height in heights)
            {
                baked[42].Flags=(ulong)Flags(mask); baked[42].Height=height;
                foreach(int z in zs)
                {
                    uint info=BakeJob.ZInfo(42,z,baked,0,false,42);
                    const uint floor=Uo.Render.SpriteInstance.ZFloor<<16;
                    Assert.Equal(Uo.Render.CotGradient.IsFloor(baked[42].Flags,height),(info&floor)!=0);
                    output.Write(info&~floor); // the hash is from before the floor's bit
                }
            }
        }
        finally { BakeJob.Pack=savedPack; }
        // Real chunk cap data and MaxDrawZ decisions across house/static, multi and custom multi pieces.
        var saved=Chunk.StaticTileData; Chunk.StaticTileData=data;
        try
        {
            for(int type=0;type<3;type++)
            for(int arrangement=0;arrangement<4;arrangement++)
            {
                var map=new MUOC.Game.Map.Map(world,0,4,4);
                typeof(World).GetProperty(nameof(World.Map)).SetValue(world,map);
                var chunk=map.LoadEmptyChunkForTest(0,0);
                try
                {
                    data[42].Flags=TileFlag.Roof;data[42].Height=5;
                    data[43].Flags=TileFlag.Surface;data[43].Height=4;
                    for(int x=2;x<6;x++) for(int y=2;y<6;y++)
                    {
                        GameObject piece=type==0?Static.Create(world,42,0,0):Multi.Create(world,42);
                        if(piece is Multi m)m.IsCustom=type==2;
                        piece.SetInWorldTile((ushort)x,(ushort)y,(sbyte)(20+(arrangement==1?x-2:arrangement==2?y-2:0)));
                    }
                    if(arrangement==3)for(int x=2;x<6;x++)
                    { var stair=Static.Create(world,43,0,0);stair.SetInWorldTile((ushort)x,2,(sbyte)((x-2)*4)); }
                    for(int x=0;x<8;x++)for(int y=0;y<8;y++)foreach(int z in new[]{-5,0,4,10,14,15,16,20,30})foreach(bool roofs in new[]{false,true})
                    {
                        var state=new MaxDrawZState();state.Update(map,data,x,y,z,roofs,true);
                        output.Write(state.MaxZ);output.Write(state.MaxGroundZ);output.Write(state.NoDrawRoofs);output.Write(state.Missing);
                    }
                    foreach(var v in chunk.CapTop)output.Write(v);
                    foreach(var v in chunk.CapZ)output.Write(v);
                    foreach(var v in chunk.CapFlatZ)output.Write(v);
                }
                finally{chunk.Destroy();}
            }
        }
        finally{Chunk.StaticTileData=saved;}
        var plain=Static.Create(world,42,0,0);
        AllocationAssert.Zero(()=> {for(int i=0;i<100;i++)plain.TransparentTest(5);});
        output.Flush();
        // Frozen from the pre-T12 base (51ef6ba7d), independently replayed by the reviewer.
        Assert.Equal(4214784, bytes.Length);
        Assert.Equal("E4404B2827D4C9F63CA9E62A29618197A84CAD4ABCD532C7B0D47B4336D553D1",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length))));
        if (Environment.GetEnvironmentVariable("VMETA_T12_OUTPUT") is { } path)
            File.WriteAllBytes(path + "." + enabled + "." + groups + ".bin", bytes.ToArray());
    }

    public static IEnumerable<object[]> GroupAdmissions()
    {
        foreach (bool enabled in new[] { false, true })
        foreach (bool groups in new[] { false, true })
        // Valid roof bindings, other role, absent bindings, refused source, revoked source.
        for (int admission = 0; admission < 5; admission++)
            yield return new object[] { enabled, groups, admission };
    }

    [Theory]
    [MemberData(nameof(GroupAdmissions))]
    public void IndependentGroupSwitch(bool enabled, bool groups, int admission)
    {
        using var session=new RenderStaticIntegrationTests.Session(enabled);session.Metadata(RenderMetadata.Empty);
        Settings.GlobalSettings.RenderGroupMetadata=groups;
        var data=session.Seam.Game.UO.FileManager.TileData.StaticData; data[42].Flags=TileFlag.Roof;
        var saved=Chunk.StaticTileData;Chunk.StaticTileData=data;
        var world=new World();var map=new MUOC.Game.Map.Map(world,0,4,4);
        typeof(World).GetProperty(nameof(World.Map)).SetValue(world,map);
        var chunk=map.LoadEmptyChunkForTest(0,0);
        try
        {
            var a=Static.Create(world,42,0,0);a.SetInWorldTile(2,2,20);
            var b=Static.Create(world,42,0,1);b.SetInWorldTile(3,2,15);
            const string hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var catalog=new RenderGroupCatalog([new(7,[new(42,0,0,0,admission == 1 ? RenderGroupRole.Foliage : RenderGroupRole.Roof,0)])]);
            var ka=new PlacementKey(0,2,2,20,42,0);var kb=new PlacementKey(0,3,2,15,42,0);
            var set=new RenderPlacementSet(0,catalog,admission == 2 ? [] : [new(ka,12,7,0,hash),new(kb,13,7,0,hash)]);
            var keys=new System.Collections.Generic.Dictionary<(RenderMapBlockKey,int),PlacementKey>{[(ka.Block,0)]=ka,[(kb.Block,1)]=kb};
            var index=new RenderGroupIndex(catalog,set,groups,_=> admission == 3 ? new string('b', 64) : hash,sourceKeys:keys);
            index.LoadBlock(ka.Block,hash);index.BindSourceObject(a,ka.Block,0);index.BindSourceObject(b,kb.Block,1);
            typeof(MUOC.Game.Map.Map).GetField("<RenderGroups>k__BackingField",Private).SetValue(map,index);
            if (admission == 4) index.ReplaceBlock(ka.Block);
            var state=new MaxDrawZState();state.Update(map,data,1,1,0,true,false);
            Assert.Equal(enabled && groups && admission == 0 ? 20 : 16, state.MaxZ);
            Assert.True(state.NoDrawRoofs);
            AllocationAssert.Zero(() => RenderRoofFacts.Connected(index, a, b));
        }
        finally{chunk.Destroy();Chunk.StaticTileData=saved;}
    }
}
