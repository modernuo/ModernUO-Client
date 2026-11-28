using System;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderShadowTraversalTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AuthoredCasterNeedsBothLegacyViewAndSettledGpuWalk(bool enabled)
    {
        using var seam = new GameSeam(); var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
            ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
            Install(seam, new() { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = StaticShadowCaster.ClassicSilhouette });
            var st = Static.Create(new World(), 42, 0, 0, false);
            st.AllowedToDraw = true; st.InChunkMesh = true; st.MeshSpriteIndex = 0; st.AlphaHue = 255;
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            var view = typeof(GameScene).GetMethod("UseAuthoredShadowView", Flags);
            Assert.NotNull(view);
            Assert.Equal(enabled, (bool)view.Invoke(scene, new object[] { st }));
            var reason = (int)typeof(GameScene).GetMethod("GpuWalkReason", Flags)!.Invoke(null, new object[] { st });
            Assert.Equal(enabled, reason != 0);
            var shadows = new List<Static>(); var shadowOnly = new List<bool>();
            typeof(GameScene).GetField("_gpuStatics", Flags)!.SetValue(scene, shadows);
            typeof(GameScene).GetField("_gpuStaticsShadowOnly", Flags)!.SetValue(scene, shadowOnly);
            typeof(GameScene).GetField("_gpuStaticShadows", Flags)!.SetValue(scene, true);
            typeof(GameScene).GetField("_maxZ", Flags)!.SetValue(scene, 127);
            typeof(GameScene).GetMethod("GpuOnDrawnSlowCore", Flags)!.Invoke(scene, new object[] { st });
            Assert.Equal(enabled ? 1 : 0, shadows.Count);
            if (enabled) { Assert.Same(st, shadows[0]); Assert.True(shadowOnly[0]); }

        }
        finally { Settings.GlobalSettings = saved; }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void ShiftedSilhouetteSurvivesActualRingAdmissionAndOwnerSwitch(bool enabled, bool origin)
    {
        using var seam = new GameSeam(); var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
            Install(seam, origin ? new() { Fields = StaticVisualFields.ShadowOrigin, ShadowOrigin = new(700, 200) } :
                new() { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = StaticShadowCaster.ClassicSilhouette });
            ushort height = (ushort)(origin ? 11 : 200);
            var art = new SpriteEntry[0x10000]; art[42 + 0x4000] = new() { OrigW = 9, OrigH = height, W = 9, H = height };
            seam.Game.UO.FileManager.Arts.SetTablesForTests(art);
            var st = new Static(new World()) { Graphic = 42 };
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            typeof(GameScene).GetField("_viewMinPixel", Flags)!.SetValue(scene, origin ? Vector2.Zero : new Vector2(-44, -44));
            typeof(GameScene).GetField("_viewMaxPixel", Flags)!.SetValue(scene, new Vector2(800, 600));
            bool skips = (bool)typeof(GameScene).GetMethod("RingSkipsAt", Flags)!.Invoke(scene, new object[] { st, origin ? 1200 : -72, origin ? 400 : 100 });
            Assert.Equal(!enabled, skips);
        }
        finally { Settings.GlobalSettings = saved; }
    }

    [Fact]
    public void MarginUsesImmutableOwnerAndBothSwitchStatesWithoutWarmAllocation()
    {
        using var seam = new GameSeam(); var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = true };
            var art = new SpriteEntry[0x10000]; art[42 + 0x4000] = new() { OrigW = 9, OrigH = 11, W = 9, H = 11 };
            seam.Game.UO.FileManager.Arts.SetTablesForTests(art);
            Install(seam, new() { Fields = StaticVisualFields.ShadowOrigin, ShadowOrigin = new(short.MinValue, 0) });
            var r = RenderFactResolver.Current;
            Assert.Equal(32854, StaticShadowCulling.Margin(in r, seam.Game.UO.FileManager.Arts));
            AllocationAssert.Zero(() => StaticShadowCulling.Margin(in r, seam.Game.UO.FileManager.Arts));
            Settings.GlobalSettings.RenderMetadata = false;
            Assert.Equal(0, StaticShadowCulling.Margin(RenderFactResolver.Current, seam.Game.UO.FileManager.Arts));
            Settings.GlobalSettings.RenderMetadata = true;
            Install(seam, new() { Fields = StaticVisualFields.ShadowCaster });
            Assert.Equal(0, StaticShadowCulling.Margin(RenderFactResolver.Current, seam.Game.UO.FileManager.Arts));
            Install(seam, new() { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = StaticShadowCaster.ClassicSilhouette });
            Assert.True(StaticShadowCulling.Margin(RenderFactResolver.Current, seam.Game.UO.FileManager.Arts) > 0);
        }
        finally { Settings.GlobalSettings = saved; }
    }

    [Fact]
    public void LegacyMeshTailKeepsOpaqueMeshOrderAndQueuesOnlyShadow()
    {
        using var seam = new GameSeam(); var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = true };
            ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
            Install(seam, new() { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = StaticShadowCaster.ClassicSilhouette });
            var world = new World(); world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
            var st = Static.Create(world, 42, 0, 0, false);
            st.AllowedToDraw = true; st.InChunkMesh = true; st.MeshSpriteIndex = 0; st.AlphaHue = 255;
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            typeof(GameScene).GetField("_world", Flags)!.SetValue(scene, world);
            typeof(GameScene).GetField("_meshHueEpoch", Flags)!.SetValue(scene, new MeshHueEpoch());
            var mesh = new ChunkMesh(); mesh.Statics.Count = 2;
            var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D)); GC.SuppressFinalize(texture);
            mesh.Statics.Textures[0] = mesh.Statics.Textures[1] = texture;
            mesh.Statics.SetVisible(1, 255);
            var lists = new RenderLists();
            typeof(GameScene).GetField("_renderLists", Flags)!.SetValue(scene, lists);
            typeof(GameScene).GetField("_minPixel", Flags)!.SetValue(scene, new Vector2(-10000, -10000));
            typeof(GameScene).GetField("_maxPixel", Flags)!.SetValue(scene, new Vector2(10000, 10000));
            typeof(GameScene).GetField("_maxZ", Flags)!.SetValue(scene, 127);
            var method = typeof(GameScene).GetMethod("ProcessStaticLikeTail", Flags)!.MakeGenericMethod(typeof(NormalTraversal));
            object[] args = { st, new StaticTiles(), false, 400, 0, 150, false, mesh };
            Assert.Equal(0, method.Invoke(scene, args));
            var queued = (List<GameObject>)typeof(RenderLists).GetField("_transparentObjects", Flags)!.GetValue(lists)!;
            Assert.Same(st, Assert.Single(queued));
            Assert.True(st.InChunkMesh);
            Assert.True(mesh.Statics.BuildVisibleIndices());
            Assert.Equal(2, mesh.Statics.VisibleSpriteCount);
            // Both equal-depth opaque siblings keep their original index/submission order.
            Assert.Equal((short)0, mesh.Statics.VisibleIndices[0]);
            Assert.Equal((short)4, mesh.Statics.VisibleIndices[6]);
        }
        finally { Settings.GlobalSettings = saved; }
    }

    [Theory]
    [InlineData(false, false, false)] [InlineData(true, false, false)]
    [InlineData(false, true, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(true, false, true)]
    [InlineData(false, true, true)] [InlineData(true, true, true)]
    public void BodyQueueAndMultiRoutingStayCanonicalWhenOnlyCasterPolicyChanges(bool enabled, bool canonical, bool multi)
    {
        using var seam = new GameSeam(); var saved = Settings.GlobalSettings;
        var foliageField = typeof(GameScene).GetField("_foliages", Flags)!;
        var oldFoliage = foliageField.GetValue(null);
        try
        {
            foliageField.SetValue(null, new GameObject[100]);
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
            ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
            Install(seam, new() { Fields = StaticVisualFields.ShadowCaster,
                ShadowCaster = canonical ? StaticShadowCaster.Never : StaticShadowCaster.ClassicSilhouette });
            seam.Game.UO.FileManager.TileData.StaticData[42].Flags = canonical ? TileFlag.Foliage : 0;
            var world = new World(); world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
            GameObject obj = multi ? new Multi(world) { Graphic = 42, AlphaHue = 255 } : new Static(world) { Graphic = 42, AlphaHue = 255 };
            obj.AllowedToDraw = true;
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene)); var lists = new RenderLists();
            typeof(GameScene).GetField("_renderLists", Flags)!.SetValue(scene, lists);
            typeof(GameScene).GetField("_world", Flags)!.SetValue(scene, world);
            typeof(GameScene).GetField("_minPixel", Flags)!.SetValue(scene, new Vector2(-10000, -10000));
            typeof(GameScene).GetField("_maxPixel", Flags)!.SetValue(scene, new Vector2(10000, 10000));
            typeof(GameScene).GetField("_maxZ", Flags)!.SetValue(scene, 127);
            var method = typeof(GameScene).GetMethod("ProcessStaticLikeTail", Flags)!.MakeGenericMethod(typeof(NormalTraversal));
            object[] args = { obj, seam.Game.UO.FileManager.TileData.StaticData[42], false, 400, 0, 150, false, null };
            Assert.Equal(0, method.Invoke(scene, args));
            var queue = (List<GameObject>)typeof(RenderLists).GetField("_transparentObjects", Flags)!.GetValue(lists)!;
            Assert.Equal(canonical ? 1 : 0, queue.Count);
            Assert.Equal(canonical ? 0 : 1, lists.StaticsCount);
        }
        finally
        {
            Settings.GlobalSettings = saved; foliageField.SetValue(null, oldFoliage);
        }
    }

    internal static void Install(GameSeam seam, StaticVisualFacts facts)
    {
        var pack = (PackAssets)RuntimeHelpers.GetUninitializedObject(typeof(PackAssets));
        typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", Flags)!.SetValue(pack,
            new RenderMetadata([], new[] { new RenderStaticRecord(42, RenderContext.World, facts) }, []));
        typeof(UOFileManager).GetField("<Pack>k__BackingField", Flags)!.SetValue(seam.Game.UO.FileManager, pack);
    }
}
