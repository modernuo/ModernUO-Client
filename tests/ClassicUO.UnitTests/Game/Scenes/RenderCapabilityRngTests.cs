using System;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed partial class RenderMetadataFallbackTests
{
    [Theory]
    [InlineData(VisualBodyKind.Human, false)] [InlineData(VisualBodyKind.Other, false)]
    [InlineData(VisualBodyKind.Human, true)] [InlineData(VisualBodyKind.Other, true)]
    public void RemovingGargoyleLayersPreservesCanonicalRng(VisualBodyKind kind, bool authoredChair)
    {
        using var seam = new GameSeam();
        using var f = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(f.Root);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var poses = new RenderPoses(new[] { new RenderPoseRecord(666, PoseKind.Live, null, null, null, 0, null,
            new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: kind)) }, RenderProfiles.Empty);
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(), poses));
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        fixture.PackBodies[666] = fixture.PackBodies[400];
        fixture.PackBodies[500] = fixture.PackBodies[200];
        fixture.PackBodies[500].Flags = (uint)AnimationFlags.CalculateOffsetLowGroupExtended;
        fm.Animations.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
        fm.TileData.StaticData[42] = new StaticTiles(0,0,0,0,500,0,0,0,"");
        var savedChunkData = ClassicUO.Game.Map.Chunk.StaticTileData;
        ClassicUO.Game.Map.Chunk.StaticTileData = fm.TileData.StaticData;
        ClassicUO.Game.Map.Chunk chunk = null;
        Mobile placed = null;
        if (authoredChair)
        {
            // Static facts live in the one admitted RenderMetadata (unified admission); compose the chair row with the poses.
            var chairs = new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] { new RenderStaticRecord(123, RenderContext.World,
                new StaticVisualFacts { Fields = StaticVisualFields.Chair, Chair = new ChairVisual(0, -1, 4, -1, 2, 2, false) }) },
                Array.Empty<RenderSeasonRecord>());
            typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(chairs, poses));
            typeof(PackAssets).GetField("<RenderStaticsPresent>k__BackingField", fields).SetValue(pack, true);
        }
        var saved = Settings.GlobalSettings;
        var random = RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out var mobile);
            world.Writer.SetMobileBody(mobile, 666, 0, ClassicUO.Game.Data.Flags.None, true, true, Direction.South);
            world.Writer.Equip(0x40001234, 42, Layer.Shirt, mobile.Serial, 0, out _, out _);
            if (authoredChair)
            {
                placed = mobile;
                chunk = new ClassicUO.Game.Map.Chunk(world);
                chunk.AddGameObject(new Static(world) { Graphic = 123, X = mobile.X, Y = mobile.Y, Z = mobile.Z }, mobile.X & 7, mobile.Y & 7);
                chunk.AddGameObject(mobile, mobile.X & 7, mobile.Y & 7);
                // The chair exists only as an admitted authored row: found with metadata enabled, absent canonically.
                Assert.True(mobile.FindChair(RenderFactResolver.FromPack(pack, true), out _));
                Assert.False(mobile.FindChair(RenderFactResolver.FromPack(pack, false), out _));
            }
            world.Writer.AnimateMobile(mobile, 6, fromServer: true);
            Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial, out var e));
            world.Ecs.Animation.Update(world, mobile, e);
            Assert.Equal(1, Records.GetCold<EquipmentSlots>(e).Count);
            RandomHelper.Restore(random);
            mobile.FrameCache.SelectValid = false;
            uint rolls = AnimationGroupRules.RandomRolls;
            world.Ecs.Animation.Update(world, mobile, e);
            uint expectedRolls = AnimationGroupRules.RandomRolls - rolls;
            var expected = RandomHelper.Save();
            Assert.Equal(1u, expectedRolls);
            Assert.False(mobile.FrameCache.SelectValid);
            Assert.NotEqual(random, expected);

            RandomHelper.Restore(random);
            Settings.GlobalSettings.RenderMetadata = true;
            rolls = AnimationGroupRules.RandomRolls;
            world.Ecs.Animation.Update(world, mobile, e);
            var actual = RandomHelper.Save();
            Assert.Equal(expectedRolls, AnimationGroupRules.RandomRolls - rolls);
            Assert.Equal(expected, actual);
            RandomHelper.Restore(expected);
            long expectedIdle = Mobile.NextIdleDue();
            RandomHelper.Restore(actual);
            Assert.Equal(expectedIdle, Mobile.NextIdleDue());
            Assert.False(mobile.FrameCache.SelectValid);
            var equipment = Records.GetCold<EquipmentSlots>(e);
            Assert.Equal(1, equipment.CanonicalCount);
            Assert.Equal(500, equipment.CanonicalBodies[0]);
            Assert.Equal(0x40001234u, equipment.Worn.Serials[(int)Layer.Shirt - 1]);
            Assert.Equal(kind == VisualBodyKind.Human ? 1 : 0, equipment.Count);
            foreach (bool enabled in new[] { false, true })
            {
                Settings.GlobalSettings.RenderMetadata = enabled;
                world.Ecs.Animation.Update(world, mobile, e);
                ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
                {
                    for (int i = 0; i < 1000; i++) world.Ecs.Animation.Update(world, mobile, e);
                }, operationsPerBatch: 1000);
            }
        }
        finally
        {
            placed?.RemoveFromTile();
            chunk?.Destroy();
            ClassicUO.Game.Map.Chunk.StaticTileData = savedChunkData;
            Settings.GlobalSettings = saved;
            RandomHelper.Restore(random);
        }
    }

    [Theory]
    [InlineData(VisualBodyKind.Other)]
    [InlineData(VisualBodyKind.Human)]
    [InlineData(VisualBodyKind.Gargoyle)]
    public void EveryBodyRemapKeepsCanonicalEquipmentRollCounts(VisualBodyKind kind)
    {
        using var seam = new GameSeam();
        using var f = new RenderMountMetadataTests.PackFixture(RenderMetadata.Empty);
        using var pack = PackAssets.OpenForTests(f.Root);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var fm = seam.Game.UO.FileManager;
        typeof(UOFileManager).GetField("<Pack>k__BackingField", fields).SetValue(fm, pack);
        var (fixture, _) = DynamicSpriteTests.AnimFixture(5);
        ushort[] bodies = { 400,401,402,403,183,184,185,186,605,606,607,608,666,667,694,695,987,991,994,744,745,1253,0,200,999 };
        var entries = new AnimBodyEntry[2048];
        Array.Copy(fixture.PackBodies, entries, fixture.PackBodies.Length);
        foreach (ushort body in bodies) entries[body] = fixture.PackBodies[body == 200 ? 200 : 400];
        entries[200].Flags = (uint)AnimationFlags.CalculateOffsetLowGroupExtended;
        entries[500] = entries[200];
        entries[0x1D5] = entries[400];
        entries[0x156] = entries[200]; // canonical gargoyle equip remap rolls; visual Human equipment does not
        fm.Animations.SetTablesForTests(entries, fixture.PackDirs, fixture.PackFrames);
        fm.TileData.StaticData[42] = new StaticTiles(0,0,0,0,500,0,0,0,"");
        fm.TileData.StaticData[43] = new StaticTiles(0,0,0,0,0x1D5,0,0,0,"");
        var saved = Settings.GlobalSettings; var random = RandomHelper.Save();
        Settings.GlobalSettings = new Settings();
        try
        {
            var world = WorldWriterMobileTests.BuildPlayer(out var mobile);
            world.Writer.Equip(0x40001234,42,Layer.Shirt,mobile.Serial,0,out _,out _);
            world.Writer.Equip(0x40001235,43,Layer.OneHanded,mobile.Serial,0,out _,out _);
            foreach (ushort body in bodies)
            foreach (ushort target in new ushort[] { 400, 200, 666 })
            foreach (bool mounted in new[] { false, true })
            foreach (byte action in new byte[] { 6, 5, 255 })
            {
                var poses = new RenderPoses(new[] { new RenderPoseRecord(body,PoseKind.Live,null,null,null,0,null,
                    new(PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget,0,VisualBodyKind:kind,GhostTarget:target)) }, RenderProfiles.Empty);
                typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", fields).SetValue(pack, new RenderMetadata(Array.Empty<RenderItemRecord>(),poses));
                world.Writer.SetMobileBody(mobile,body,0,ClassicUO.Game.Data.Flags.None,true,true,Direction.South);
                world.Writer.Equip(0x40001236,mounted ? (ushort)42 : (ushort)0x3E96,Layer.Mount,mobile.Serial,0,out _,out _);
                world.Writer.AnimateMobile(mobile,action,fromServer:action!=255);
                Assert.True(world.Ecs.Mirror.TryGetEntity(mobile.Serial,out var e));
                Settings.GlobalSettings.RenderMetadata = false;
                mobile.FrameCache ??= MobileFrameCache.Rent();
                mobile.FrameCache.SelectValid = false;
                RandomHelper.Restore(random);
                uint rolls = AnimationGroupRules.RandomRolls;
                world.Ecs.Animation.Update(world,mobile,e);
                uint expectedRolls = AnimationGroupRules.RandomRolls - rolls;
                var expected = RandomHelper.Save();
                var canonical = Records.GetCold<EquipmentSlots>(e);
                bool cacheValid = mobile.FrameCache.SelectValid;
                Settings.GlobalSettings.RenderMetadata = true;
                RandomHelper.Restore(random);
                rolls = AnimationGroupRules.RandomRolls;
                world.Ecs.Animation.Update(world,mobile,e);
                Assert.True(expected.Equals(RandomHelper.Save()), $"RNG body={body} kind={kind} target={target} mount={mounted} action={action}");
                Assert.Equal(expectedRolls, AnimationGroupRules.RandomRolls - rolls);
                if (!cacheValid) Assert.False(mobile.FrameCache.SelectValid);
                var visual = Records.GetCold<EquipmentSlots>(e);
                Assert.Equal(canonical.Hand1.AnimId, visual.Hand1.AnimId);
                Assert.Equal(canonical.Mounted, visual.Mounted);
                Assert.Equal(canonical.Worn.Serials[(int)Layer.Shirt - 1], visual.Worn.Serials[(int)Layer.Shirt - 1]);
            }
        }
        finally { Settings.GlobalSettings = saved; RandomHelper.Restore(random); }
    }

}
