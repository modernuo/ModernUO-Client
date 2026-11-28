using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderFoliageGroupTests : IDisposable
{
    private readonly ClassicUO.Configuration.Settings _savedSettings = ClassicUO.Configuration.Settings.GlobalSettings;

    public RenderFoliageGroupTests()
        => ClassicUO.Configuration.Settings.GlobalSettings = new() { RenderMetadata = true, RenderGroupMetadata = true };

    public void Dispose() => ClassicUO.Configuration.Settings.GlobalSettings = _savedSettings;

    private static (ClassicUO.Game.Scenes.GameScene Scene, RenderGroupConsumerFixture Fixture) SceneFixture(bool enabled)
    {
        using var seam=new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var world=new ClassicUO.Game.World(); var map=new ClassicUO.Game.Map.Map(world,0,8,8);
        typeof(ClassicUO.Game.World).GetProperty("Map").SetValue(world,map);
        var f=new RenderGroupConsumerFixture(enabled,new(256,0,0,0,RenderGroupRole.Foliage,0),
            new(300,5,-3,0,RenderGroupRole.Foliage,0));
        f.BindObjects(key => new ClassicUO.Game.GameObjects.Static(world) { Graphic=key.OriginalGraphic,X=key.X,Y=key.Y,Z=key.Z });
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        typeof(ClassicUO.Game.Map.Map).GetProperty("RenderGroups",flags).SetValue(map,f.Index);
        var scene=(GameScene)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        typeof(GameScene).GetField("_world",flags).SetValue(scene,world);
        typeof(GameScene).GetField("_maxZ",flags).SetValue(scene,50);
        typeof(GameScene).GetProperty("FoliageIndex").SetValue(scene,(sbyte)7);
        return (scene,f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneFadesExplicitMembersEvenWhenDrawnTileHasNoFoliageFlag(bool enabled)
    {
        var (scene,f)=SceneFixture(enabled);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var obj=(ClassicUO.Game.GameObjects.Static)f.Objects[0]; obj.FoliageIndex=7;
        sbyte previousStamp=((ClassicUO.Game.GameObjects.Static)f.Objects[1]).FoliageIndex;
        var array=typeof(GameScene).GetField("_foliages",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        object old=array.GetValue(null);
        try
        {
            array.SetValue(null,new ClassicUO.Game.GameObjects.GameObject[100]);
            typeof(GameScene).GetMethod("CheckIfBehindATree",flags).Invoke(scene,[obj,new ClassicUO.Assets.StaticTiles()]);
            Assert.Equal(enabled?1:0,(int)typeof(GameScene).GetField("_foliageCount",flags).GetValue(scene));
            Assert.Equal(enabled,(bool)typeof(GameScene).GetMethod("ApplyRenderFoliageGroup",flags).Invoke(scene,[obj]));
            var apply=typeof(GameScene).GetMethod("ApplyRenderFoliageGroup",flags).CreateDelegate<System.Func<ClassicUO.Game.GameObjects.GameObject,bool>>(scene);
            bool applied=false;
            ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() => { for(int i=0;i<10000;i++) applied=apply(obj); });
            Assert.Equal(enabled,applied);
            Assert.Equal(enabled?(sbyte)7:previousStamp,((ClassicUO.Game.GameObjects.Static)f.Objects[1]).FoliageIndex);
        }
        finally { array.SetValue(null,old); }
    }

#if CUO_DEVTOOLS
    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void ReferenceGroupHistoryDoesNotAdoptProductionStampsOrPromotePrequeueAdmission(bool metadata, bool groups)
    {
        ClassicUO.Configuration.Settings.GlobalSettings.RenderMetadata = metadata;
        var (scene,f)=SceneFixture(groups);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var type=typeof(GameScene).GetNestedType("CotShadowCheck",System.Reflection.BindingFlags.NonPublic);
        var checker=System.Activator.CreateInstance(type,true);
        var admitted=(System.Collections.IList)type.GetField("_referenceFoliage",flags).GetValue(checker);
        admitted.Add(f.Objects[0]);
        var first=(ClassicUO.Game.GameObjects.Static)f.Objects[0];
        var second=(ClassicUO.Game.GameObjects.Static)f.Objects[1];
        first.FoliageIndex=second.FoliageIndex=99;
        bool expected = metadata && groups;
        Assert.Equal(expected,(bool)type.GetMethod("IsReferenceGroupFoliage",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,[scene,first]));
        Assert.Equal(expected,(bool)type.GetMethod("CollectReferenceGroupFoliage",flags).Invoke(checker,[scene,first]));
        Assert.Single(admitted.Cast<object>());
        var histories=(System.Collections.IDictionary)type.GetField("_old",flags).GetValue(checker);
        Assert.Equal(expected?2:0,histories.Count);
        if (!expected) return;
        object history=histories[second];
        Assert.Equal((sbyte)7,(sbyte)history.GetType().GetField("FoliageStamp",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).GetValue(history));
        Assert.Equal((sbyte)99,second.FoliageIndex);
    }
#endif

    private struct Visitor : IRenderFoliageVisitor
    {
        internal object[] All;
        internal ulong Seen;
        public void Visit(object member)
        {
            int i=System.Array.IndexOf(All,member);
            if(i>=0) Seen|=1UL<<i;
        }
    }

    [Theory]
    [InlineData(0x0d45,0x0d4c)]
    [InlineData(0x0d5c,0x0d62)]
    [InlineData(0x0d73,0x0d79)]
    [InlineData(0x0d87,0x0d8b)]
    [InlineData(0x12be,0x12c7)]
    [InlineData(0x0d4d,0x0d53)]
    [InlineData(0x0d63,0x0d69)]
    [InlineData(0x0d7a,0x0d7f)]
    [InlineData(0x0d8c,0x0d90)]
    public void EachFrozenTreeUnionHasEquivalentExplicitMembershipForEverySeed(int first, int last)
    {
        var members=Enumerable.Range(first,last-first+1).Select(g =>
            new RenderGroupMember((ushort)g,(short)(g-first),(short)(first-g),0,RenderGroupRole.Foliage,0)).ToArray();
        var f=new RenderGroupConsumerFixture(true,members);
        for(int seed=0;seed<members.Length;seed++)
        {
            var visitor=new Visitor { All=f.Objects };
            Assert.True(RenderFoliageGroups.Visit(f.Index,f.Objects[seed],ref visitor));
            Assert.Equal((1UL<<members.Length)-1,visitor.Seen);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmResidentGroupVisitAllocatesNothingAndUnknownObjectCannotJoin(bool enabled)
    {
        var f=new RenderGroupConsumerFixture(enabled,new(256,0,0,0,RenderGroupRole.Foliage,0),
            new(300,5,-3,0,RenderGroupRole.Foliage,0));
        var visitor=new Visitor { All=f.Objects };
        Assert.False(RenderFoliageGroups.Visit(f.Index,new object(),ref visitor));
        ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
        {
            for(int i=0;i<10000;i++) RenderFoliageGroups.Visit(f.Index,f.Objects[0],ref visitor);
        });
        Assert.Equal(enabled?3UL:0UL,visitor.Seen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResidentMembersSkipUnloadedAndRevokedBlocksWithoutJoiningNeighbours(bool enabled)
    {
        var f = new RenderGroupConsumerFixture(enabled,
            new(256,0,0,0,RenderGroupRole.Foliage,0),new(300,8,-3,0,RenderGroupRole.Foliage,0));
        Assert.Equal(enabled,f.Index.TryGetObject(f.Keys[1],out var member));
        if(enabled) Assert.Same(f.Objects[1],member);
        Assert.Equal(enabled,RenderFoliageGroups.TrySeed(f.Index,f.Objects[0],out _));
        f.Index.UnloadBlock(f.Keys[1].Block);
        Assert.False(f.Index.TryGetObject(f.Keys[1],out _));
        Assert.Equal(enabled,RenderFoliageGroups.TrySeed(f.Index,f.Objects[0],out _));
        f.Index.ReplaceBlock(f.Keys[1].Block);
        Assert.False(RenderFoliageGroups.TrySeed(f.Index,f.Objects[0],out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NonlinearOffsetsAndSeasonalArtDoNotChangeExplicitMembership(bool enabled)
    {
        var a=RenderEnclosureTests.Binding(1,RenderGroupRole.Foliage,0);
        var b=RenderEnclosureTests.Binding(1,RenderGroupRole.Foliage,0,5,-3);
        Assert.Equal(enabled,RenderGroupRelations.Foliage(enabled,a,b));
        Assert.Equal(enabled,RenderGroupRelations.Foliage(enabled,a,b with { Facts = b.Facts with { Graphic = 999 } }));
        Assert.False(RenderGroupRelations.Foliage(enabled,a,b with { Group = new(false,0,2) }));
        Assert.False(RenderGroupRelations.Foliage(enabled,a,b with { Facts = b.Facts with { Role = RenderGroupRole.Component } }));
    }
}
