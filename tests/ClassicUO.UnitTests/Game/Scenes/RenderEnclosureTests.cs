using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderEnclosureTests : IDisposable
{
    private readonly ClassicUO.Configuration.Settings _savedSettings = ClassicUO.Configuration.Settings.GlobalSettings;

    public RenderEnclosureTests()
        => ClassicUO.Configuration.Settings.GlobalSettings = new() { RenderMetadata = true, RenderGroupMetadata = true };

    public void Dispose() => ClassicUO.Configuration.Settings.GlobalSettings = _savedSettings;

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void BothEnclosureEntryPointsRequireMasterAndAdmittedSource(bool metadata, bool groups)
    {
        ClassicUO.Configuration.Settings.GlobalSettings.RenderMetadata = metadata;
        var f = new RenderGroupConsumerFixture(groups,new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,0,0,RenderGroupRole.Enclosure,3));
        var profiles = new RenderProfiles([RenderProfile.CreateEnclosure(1,Profile)]);
        Assert.Null(f.Index.AdmitEnclosures(profiles));
        var geometry = new Anchors { Fixture = f };
        var content = new RenderGroupAnchor(new(21*256,21*256),5,5500);
        Assert.Equal(metadata && groups,RenderEnclosureOrder.Resolve(true,f.Index,profiles,f.Objects[0],content,ref geometry).HasFront);
        Assert.Equal(metadata && groups,SingleCandidate(true,f.Index,content,ref geometry).HasFront);
        Assert.False(RenderEnclosureOrder.Resolve(true,f.Index,profiles,new object(),content,ref geometry).HasFront);
        Assert.False(RenderEnclosureOrder.Resolve(false,f.Index,profiles,f.Objects[0],content,ref geometry).HasFront);
        Assert.False(SingleCandidate(false,f.Index,content,ref geometry).HasFront);
        AllocationAssert.Zero(() =>
        {
            System.Span<RenderEnclosureRelation> output = stackalloc RenderEnclosureRelation[64];
            for (int i=0;i<10000;i++)
            {
                RenderEnclosureOrder.Resolve(true,f.Index,profiles,f.Objects[0],content,ref geometry);
                RenderEnclosureOrder.CollectCandidateRelations(true,f.Index,content,ref geometry,output);
            }
        });
        f.Index.ReplaceBlock(f.Keys[1].Block);
        Assert.False(RenderEnclosureOrder.Resolve(true,f.Index,profiles,f.Objects[0],content,ref geometry).HasFront);
        Assert.False(SingleCandidate(true,f.Index,content,ref geometry).HasFront);
    }

    [Fact]
    public void TwoOverlappingCasesKeepTheirExplicitContentsAndFaceConstraintsSeparate()
    {
        var a=new RenderGroupTemplate(7,[new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,0,0,0,RenderGroupRole.Enclosure,2),new(301,0,-1,0,RenderGroupRole.Enclosure,3)]);
        var b=new RenderGroupTemplate(8,[new(356,1,1,0,RenderGroupRole.Enclosure,1),
            new(400,0,0,0,RenderGroupRole.Enclosure,2),new(401,0,-1,0,RenderGroupRole.Enclosure,3)]);
        var catalog=new RenderGroupCatalog([a,b]);
        var rows=new System.Collections.Generic.List<RenderPlacementRecord>();
        var sources=new System.Collections.Generic.Dictionary<(RenderMapBlockKey,int),PlacementKey>();
        var objects=new object[6]; var anchors=new System.Collections.Generic.Dictionary<object,RenderGroupAnchor>();
        foreach(var template in new[] { a,b })
        for(int member=0;member<3;member++)
        {
            var fact=template.Members[member];
            var key=new PlacementKey(0,(ushort)(20+fact.X),(ushort)(20+fact.Y),0,fact.Graphic,0);
            int i=rows.Count; objects[i]=new();
            rows.Add(new(key,template.Id,template.Id,(ushort)member,RenderGroupConsumerFixture.Hash));
            sources.Add((key.Block,i),key);
            anchors.Add(objects[i],new(new(key.X*256,key.Y*256),0,100*(key.X+key.Y)+127+(template.Id==8?10:0)));
        }
        var index=new RenderGroupIndex(catalog,new(0,catalog,rows),true,_ => RenderGroupConsumerFixture.Hash,sourceKeys:sources);
        for(int i=0;i<rows.Count;i++)
        {
            index.LoadBlock(rows[i].Key.Block,RenderGroupConsumerFixture.Hash);
            index.BindSourceObject(objects[i],rows[i].Key.Block,i);
        }
        var second=new RenderEnclosureProfile(8,1,2,3,Profile.Content,Profile.Front,Profile.Rear);
        var profiles=new RenderProfiles([RenderProfile.CreateEnclosure(1,Profile),RenderProfile.CreateEnclosure(2,second)]);
        Assert.Null(index.AdmitEnclosures(profiles));
        var geometry=new Anchors { Values=anchors };
        var content=new RenderGroupAnchor(new(21*256,21*256),5,4327);
        Assert.Equal(4127,RenderEnclosureOrder.Resolve(true,index,profiles,objects[0],content,ref geometry).Front100);
        Assert.Equal(4137,RenderEnclosureOrder.Resolve(true,index,profiles,objects[3],content,ref geometry).Front100);
        System.Span<RenderEnclosureRelation> output=stackalloc RenderEnclosureRelation[2];
        Assert.Equal(2,RenderEnclosureOrder.CollectCandidateRelations(true,index,content,ref geometry,output));
        Assert.Equal(new uint[] {7,8},output.ToArray().Select(r => r.Group.Id).Order().ToArray());
        Assert.Equal(-1,RenderEnclosureOrder.CollectCandidateRelations(true,index,content,ref geometry,output[..1]));
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void EnclosurePreparationPreservesLiveFloorOrderingInBothSettings(bool metadata, bool groups)
    {
        var saved=ClassicUO.Configuration.Settings.GlobalSettings;
        var savedTiles=ClassicUO.Game.Map.Chunk.StaticTileData;
        try
        {
            ClassicUO.Game.Map.Chunk.StaticTileData=new ClassicUO.Assets.StaticTiles[65536];
            ClassicUO.Game.Map.Chunk.StaticTileData[44].Flags=ClassicUO.Assets.TileFlag.Surface;
            ClassicUO.Configuration.Settings.GlobalSettings=new() { RenderMetadata=metadata,RenderGroupMetadata=groups };
            var world=new ClassicUO.Game.World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8);
            map.LoadEmptyChunkForTest(2,2);
            typeof(ClassicUO.Game.World).GetProperty("Map").SetValue(world,map);
            var f=new RenderGroupConsumerFixture(groups,new(256,1,1,0,RenderGroupRole.Enclosure,1),
                new(300,0,0,0,RenderGroupRole.Enclosure,2),new(301,0,-1,0,RenderGroupRole.Enclosure,3));
            f.BindObjects(key => new ClassicUO.Game.GameObjects.Static(world) { Graphic=key.OriginalGraphic,X=key.X,Y=key.Y,Z=key.Z });
            Assert.Null(f.Index.AdmitEnclosures(new([RenderProfile.CreateEnclosure(1,Profile)])));
            typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(map,f.Index);
            var floor=new ClassicUO.Game.GameObjects.Static(world) { Graphic=44,X=21,Y=21,Z=0 };
            map.GetChunk(21,21,false).AddGameObject(floor,5,5);
            var item=world.Writer.UpsertWorldItem(0x40000100,0x0e75,0,1,21,21,5,ClassicUO.Game.Data.Direction.North,0,
                ClassicUO.Game.Data.Flags.None,0,out _,out var placement);
            world.Writer.PlaceWorldItem(placement);
            float canonical=item.X+item.Y+(127+item.PriorityZ)*.01f;
            var values=new System.Collections.Generic.Dictionary<object,RenderGroupAnchor>();
            foreach(ClassicUO.Game.GameObjects.Static obj in f.Objects)
                values.Add(obj,new(new(obj.X*256,obj.Y*256),obj.Z,100*(obj.X+obj.Y)+127+obj.PriorityZ));
            var geometry=new Anchors { Values=values };
            var anchor=new RenderGroupAnchor(new(item.X*256,item.Y*256),item.Z,(int)System.MathF.Round(canonical*100));
            var relation=SingleCandidate(metadata,f.Index,anchor,ref geometry);
            Assert.Equal(metadata && groups,relation.HasFront);
            Assert.Equal(canonical,item.CalculateDepthZ());
            Assert.True(item.CalculateDepthZ()>floor.CalculateDepthZ());
            if(relation.HasFront) Assert.True(relation.Front100<(int)System.MathF.Round(floor.CalculateDepthZ()*100));
            uint version=f.Index.EnclosureVersion;
            f.Index.UnloadBlock(f.Keys[1].Block);
            Assert.NotEqual(version,f.Index.EnclosureVersion);
            Assert.False(SingleCandidate(metadata,f.Index,anchor,ref geometry).HasFront);
            Assert.Equal(canonical,item.CalculateDepthZ());
        }
        finally { ClassicUO.Configuration.Settings.GlobalSettings=saved; ClassicUO.Game.Map.Chunk.StaticTileData=savedTiles; }
    }

    [Fact]
    public void HalfOpenRegionsExcludeTheirFarEdgesAndProjectionExtrema()
    {
        Assert.True(ClassicUO.Renderer.RenderProfileGeometry.EnclosureContains(Profile.Content,0,0,0));
        Assert.False(ClassicUO.Renderer.RenderProfileGeometry.EnclosureContains(Profile.Content,512,0,0));
        Assert.False(ClassicUO.Renderer.RenderProfileGeometry.EnclosureFaceOverlaps(Profile.Front,0,512,0));
        Assert.True(ClassicUO.Renderer.RenderProfileGeometry.EnclosureFaceOverlaps(Profile.Front,0,511,0));
    }

#if CUO_DEVTOOLS
    [Fact]
    public void IndependentCheckerDetectsWrongMemberAndOmittedRelation()
    {
        var old=ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.EnabledForTests;
        try
        {
            ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.EnabledForTests=true;
            var c=Binding(1,RenderGroupRole.Enclosure,1); var f=Binding(1,RenderGroupRole.Enclosure,2);
            long before=ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Mismatches;
            ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Observe(true,Profile,c,new(256,256),5,f,default,0,false);
            ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Observe(true,Profile,c with { Group=new(false,0,2) },new(256,256),5,f,default,0,true);
            Assert.Equal(before+2,ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Mismatches);
            ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Observe(true,Profile,c,new(256,256),5,f,default,0,true);
            Assert.Equal(before+2,ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Mismatches);
        }
        finally { ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.EnabledForTests=old; }
    }
#endif

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredVolumeRelatesUnboundItemsWithoutAssigningMembership(bool enabled)
    {
        var f=new RenderGroupConsumerFixture(enabled,new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,0,0,RenderGroupRole.Enclosure,3));
        var profiles=new RenderProfiles([RenderProfile.CreateEnclosure(1,Profile)]);
        Assert.Null(f.Index.AdmitEnclosures(profiles));
        var geometry=new Anchors { Fixture=f };
        var content=new RenderGroupAnchor(new(21*256,21*256),5,5500);
        Assert.Equal(enabled?4926:5500,ProbeDepth(SingleCandidate(true,f.Index,content,ref geometry),content.Depth100));
        var outside=content with { Point256=new(22*256,21*256) };
        Assert.Equal(5500,ProbeDepth(SingleCandidate(true,f.Index,outside,ref geometry),outside.Depth100));
        Assert.False(f.Index.TryResolveObject(new object(),out _));
        AllocationAssert.Zero(() =>
        {
            System.Span<RenderEnclosureRelation> output=stackalloc RenderEnclosureRelation[64];
            for(int i=0;i<10000;i++) RenderEnclosureOrder.CollectCandidateRelations(true,f.Index,content,ref geometry,output);
        });
        uint version=f.Index.EnclosureVersion;
        f.Index.UnloadBlock(f.Keys[1].Block);
        Assert.NotEqual(version,f.Index.EnclosureVersion);
        Assert.Equal(5500,ProbeDepth(SingleCandidate(true,f.Index,content,ref geometry),content.Depth100));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothNeutralBackendsAcceptCompatibleEnclosureProbeWithoutChangingOpacityOrSplits(bool enabled)
    {
        var f=new RenderGroupConsumerFixture(enabled,new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,0,0,RenderGroupRole.Enclosure,3));
        Assert.Null(f.Index.AdmitEnclosures(new([RenderProfile.CreateEnclosure(1,Profile)])));
        var geometry=new Anchors { Fixture=f };
        int depth=ProbeDepth(SingleCandidate(true,f.Index,new(new(21*256,21*256),5,5500),ref geometry),5500);
        var (arts,tables)=ClassicUO.UnitTests.Ecs.DynamicSpriteTests.ArtFixture();
        var (anims,_)=ClassicUO.UnitTests.Ecs.DynamicSpriteTests.AnimFixture(5);
        var input=ClassicUO.UnitTests.Ecs.DynamicSpriteTests.ItemCase("fading");
        var extract=new ClassicUO.Game.ItemSpriteExtract(arts,anims);
        Assert.True(extract.Select(input,true,100,100,depth*.01f));
        Assert.Equal(1,extract.Selected.Length);
        var sprite=extract.Selected[0];
        var atlas=new ClassicUO.UnitTests.Ecs.DynamicSpriteTests.FakeAtlas(anims,tables.Sprites);
        Assert.True(ClassicUO.Game.LegacySpriteResolve.Resolve(atlas,sprite,out var legacy));
        var buffer=new Uo.Render.SpriteInstance[1]; int count=0;
        ClassicUO.Game.GpuSpriteResolve.Resolve(tables,sprite,0,0,ref buffer,ref count);
        Assert.Equal(1,count);
        Assert.Equal(depth*.01f+.5f,legacy.Depth);
        Assert.Equal(Uo.Render.BakeJob.DepthKeyD(depth,sprite.ObjX,sprite.Rank),buffer[0].Depth);
        Assert.Equal(input.AlphaHue/255f,legacy.Hue.Z);
        Assert.Equal(6,sprite.Rank);
        Assert.True(buffer[0].Translucent);
    }

    [Fact]
    public void MissingFrontBindingRefusesEnclosureAdmissionAtomically()
    {
        var f=new RenderGroupConsumerFixture(true,new(256,0,0,0,RenderGroupRole.Enclosure,1),
            new(300,1,0,0,RenderGroupRole.Component,2),new(301,0,1,0,RenderGroupRole.Enclosure,3));
        Assert.NotNull(f.Index.AdmitEnclosures(new([RenderProfile.CreateEnclosure(1,Profile)])));
        Assert.False(f.Index.EnclosureProfiles.HasEnclosures);
        Assert.True(f.Index.EnclosuresAt(new(20*256,20*256)).IsEmpty);
    }

    // Numeric probe only. Production submission must preserve unrelated floor/wall order through the future frame adapter.
    private static int ProbeDepth(RenderEnclosureRelation relation, int depth)
        => !relation.HasFront || relation.Conflicting ? depth : System.Math.Clamp(depth,relation.Rear100.HasValue?relation.Rear100.Value+1:int.MinValue,relation.Front100.Value-1);

    private static RenderEnclosureRelation SingleCandidate(bool enabled, RenderGroupIndex index, RenderGroupAnchor anchor, ref Anchors geometry)
    {
        System.Span<RenderEnclosureRelation> results=stackalloc RenderEnclosureRelation[64];
        int count=RenderEnclosureOrder.CollectCandidateRelations(enabled,index,anchor,ref geometry,results);
        Assert.InRange(count,0,1);
        return count==0?default:results[0];
    }

    private struct Anchors : IRenderGroupGeometry
    {
        internal RenderGroupConsumerFixture Fixture;
        internal System.Collections.Generic.Dictionary<object,RenderGroupAnchor> Values;
        public bool TryGet(object instance, out RenderGroupAnchor anchor)
        {
            if(Values!=null) return Values.TryGetValue(instance,out anchor);
            int i=System.Array.IndexOf(Fixture.Objects,instance);
            if(i<0) { anchor=default; return false; }
            var key=Fixture.Keys[i];
            anchor=new(new(key.X*256,key.Y*256),key.Z,100*(key.X+key.Y)+127);
            return true;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryResolutionKeepsOwnDepthUnlessAnExplicitResidentFrontOverlaps(bool enabled)
    {
        var f=new RenderGroupConsumerFixture(enabled,new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,0,0,RenderGroupRole.Enclosure,3));
        var profiles=new RenderProfiles([RenderProfile.CreateEnclosure(1,Profile)]);
        var geometry=new Anchors { Fixture=f };
        var content=new RenderGroupAnchor(new(21*256,21*256),5,5500);
        Assert.Equal(enabled?4926:5500,ProbeDepth(RenderEnclosureOrder.Resolve(true,f.Index,profiles,f.Objects[0],content,ref geometry),content.Depth100));
        f.Index.UnloadBlock(f.Keys[1].Block);
        Assert.Equal(5500,ProbeDepth(RenderEnclosureOrder.Resolve(true,f.Index,profiles,f.Objects[0],content,ref geometry),content.Depth100));
    }

    private static readonly RenderEnclosureProfile Profile = new(7,1,2,3,new(0,0,512,512,0,20), new(0,480,512,512,0,20), new(0,0,512,32,0,20));
    internal static RenderGroupBinding Binding(uint group, RenderGroupRole role, uint socket, short x = 0, short y = 0)
        => new(new(false, 0, group), 7, 0, new(256,x,y,0,role,socket));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContentRequiresExplicitSameEnclosureAndCurrentRegionAndFaceOverlap(bool enabled)
    {
        var content = Binding(1,RenderGroupRole.Enclosure,1);
        var front = Binding(1,RenderGroupRole.Enclosure,2);
        Assert.Equal(enabled, RenderEnclosureOrder.Relates(enabled, Profile, content, new(256,256), 5, front, default, 0));
        Assert.False(RenderEnclosureOrder.Relates(enabled, Profile, content with { Group = new(false,0,2) }, new(256,256),5,front,default,0));
        Assert.False(RenderEnclosureOrder.Relates(enabled, Profile, content,new(512,256),5,front,default,0));
        Assert.False(RenderEnclosureOrder.Relates(enabled, Profile, content,new(256,256),20,front,default,0));
        Assert.False(RenderEnclosureOrder.Relates(enabled, Profile, content,new(500,0),5,front,default,0));
        Assert.False(RenderEnclosureOrder.Relates(enabled, Profile, content,new(256,256),5,front with { Facts = front.Facts with { Role = RenderGroupRole.Component } },default,0));
    }

    [Fact]
    public void FrontRearAndMissingFaceMutationsAreSensitiveWithoutChangingUnrelatedDepth()
    {
        var f=new RenderGroupConsumerFixture(true,new(256,1,1,0,RenderGroupRole.Enclosure,1),
            new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,0,0,RenderGroupRole.Enclosure,3));
        Assert.Null(f.Index.AdmitEnclosures(new([RenderProfile.CreateEnclosure(1,Profile)])));
        var geometry=new Anchors { Fixture=f }; var anchor=new RenderGroupAnchor(new(21*256,21*256),5,5500);
        Assert.True(SingleCandidate(true,f.Index,anchor,ref geometry).HasFront);
        f.Index.UnloadBlock(f.Keys[1].Block);
        Assert.False(SingleCandidate(true,f.Index,anchor,ref geometry).HasFront);
        Assert.True(new RenderEnclosureRelation(new(false,0,1),90,110).Conflicting);
        Assert.False(default(RenderEnclosureRelation).HasFront);
    }

    [Fact]
    public void WarmGeometryHasNoAllocation()
    {
        var c=Binding(1,RenderGroupRole.Enclosure,1); var f=Binding(1,RenderGroupRole.Enclosure,2);
        AllocationAssert.Zero(() => { for(int i=0;i<10000;i++) RenderEnclosureOrder.Relates(true,Profile,c,new(256,256),5,f,default,0); });
    }
}
