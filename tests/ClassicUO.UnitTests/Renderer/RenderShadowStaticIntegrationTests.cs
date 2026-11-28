using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed partial class GpuLegacyDepthParityTests
{
    [Theory]
    [InlineData(false, StaticShadowCaster.Never, true)]
    [InlineData(true, StaticShadowCaster.Never, true)]
    [InlineData(false, StaticShadowCaster.ClassicSilhouette, false)]
    [InlineData(true, StaticShadowCaster.ClassicSilhouette, false)]
    public void RenderShadowFactsStaticDrawPreservesClassicPassStateOrderAndLandAnchor(bool enabled, StaticShadowCaster policy, bool canonical)
    {
        using var seam = EffectSeam(profile: true);
        var settings = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled };
            ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
            var pack = (PackAssets)RuntimeHelpers.GetUninitializedObject(typeof(PackAssets));
            var facts = new StaticVisualFacts { Fields = StaticVisualFields.ShadowCaster | StaticVisualFields.ShadowOrigin,
                ShadowCaster = policy, ShadowOrigin = new(2, 4) };
            typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pack,
                new RenderMetadata([], new[] { new RenderStaticRecord(0x0E75, RenderContext.World, facts) }, []));
            typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(seam.Game.UO.FileManager, pack);
            var world = new World(); world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
            seam.Game.UO.FileManager.TileData.StaticData[0x0E75].Flags = canonical ? ClassicUO.Assets.TileFlag.Foliage : 0;
            var st = new Static(world) { Graphic = 0x0E75, X = 100, Y = 100, AlphaHue = 255 };
            var batcher = TestBatcher();
            typeof(UltimaBatcher2D).GetField("_landClip", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(batcher, true);
            var capture = new DepthCapture(batcher) { RecordLand = true }; batcher.Capture = capture;
            RenderLists.DrawWorldEffectsAndTransparency<Uo.Render.LandSubmission>(batcher, new() { TestEffect(world: world) }, new() { st }, sbyte.MaxValue);
            bool expected = enabled ? policy == StaticShadowCaster.ClassicSilhouette : canonical;
            Assert.Equal(expected ? 1 : 0, capture.Modes.Count(m => m == SpriteCaptureMode.Shadow));
            if (expected)
            {
                int index = capture.Modes.IndexOf(SpriteCaptureMode.Shadow);
                // Classic Legacy static shadows use the existing Default state; GPU shadow no-write is separately tested.
                Assert.True(capture.States[index].DepthBufferWriteEnable);
                Assert.Equal(LandSurfaceClip.ShadowCasterAnchor(st), capture.LandAnchors[index]);
                var tile = st.RealScreenPosition;
                Assert.Equal(enabled ? new Vector2(tile.X + 20, tile.Y + 40) : new Vector2(tile.X - 44, tile.Y - 556), capture.Positions[index]);
            }
        }
        finally { Settings.GlobalSettings = settings; }
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void RenderShadowFactsMarkedMeshCasterEmitsOneShadowAndNoLateOpaqueQuad(bool effects)
    {
        using var seam = EffectSeam(profile: true);
        var saved = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = true };
            ProfileManager.CurrentProfile.ShadowsEnabled = ProfileManager.CurrentProfile.ShadowsStatics = true;
            var pack = (PackAssets)RuntimeHelpers.GetUninitializedObject(typeof(PackAssets));
            typeof(PackAssets).GetField("<RenderMetadata>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pack,
                new RenderMetadata([], new[] { new RenderStaticRecord(0x0E75, RenderContext.World,
                    new StaticVisualFacts { Fields = StaticVisualFields.ShadowCaster, ShadowCaster = StaticShadowCaster.ClassicSilhouette }) }, []));
            typeof(UOFileManager).GetField("<Pack>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(seam.Game.UO.FileManager, pack);
            var world = new World(); world.CreatePlayer(0x100, Array.Empty<SkillEntry>());
            var st = new Static(world) { Graphic = 0x0E75, X = 100, Y = 100, AlphaHue = 255, InChunkMesh = true };
            var lists = new RenderLists();
            var mark = typeof(RenderLists).GetMethod("AddMeshShadow", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(mark);
            mark.Invoke(lists, new object[] { st });
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            typeof(GameScene).GetField("_renderLists", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, lists);
            var queue = (System.Collections.Generic.List<GameObject>)typeof(RenderLists).GetField("_transparentObjects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lists)!;
            var batcher = TestBatcher(); var capture = new DepthCapture(batcher); batcher.Capture = capture;
            RenderLists.DrawWorldEffectsAndTransparency(batcher, effects ? new() { TestEffect(world: world) } : new(), queue, sbyte.MaxValue, scene);
            Assert.Equal(1, capture.Modes.Count(m => m == SpriteCaptureMode.Shadow));
            Assert.Equal(effects ? 1 : 0, capture.Modes.Count(m => m == SpriteCaptureMode.Normal));
            var add = (Action<Static>)mark.CreateDelegate(typeof(Action<Static>), lists);
            ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() => { lists.Clear(); add(st); });
            lists.Clear();
            Assert.False((bool)typeof(GameScene).GetMethod("IsMeshShadowOnly", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, new object[] { st }));
        }
        finally { Settings.GlobalSettings = saved; }
    }

}
