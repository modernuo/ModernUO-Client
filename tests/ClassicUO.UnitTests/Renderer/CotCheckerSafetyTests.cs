#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Game.Data;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotCheckerSafetyTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(false, "x", 25, 50, 2)]
    [InlineData(true, "x", 25, 50, 2)]
    [InlineData(false, "tile", 25, 50, 2)]
    [InlineData(true, "tile", 25, 50, 2)]
    [InlineData(false, "internal", 25, 50, 2)]
    [InlineData(true, "internal", 25, 50, 2)]
    [InlineData(false, "y", 255, 255, 1)]
    [InlineData(true, "y", 255, 255, 1)]
    [InlineData(false, "vegetation", 255, 255, 1)]
    [InlineData(true, "vegetation", 255, 255, 1)]
    [InlineData(false, "foliage-y", 25, 50, 2)]
    [InlineData(true, "foliage-y", 25, 50, 2)]
    [InlineData(false, "mesh-y", 25, 50, 2)]
    [InlineData(true, "mesh-y", 25, 50, 2)]
    [InlineData(false, "foliage-single", 25, 50, 2)]
    [InlineData(true, "foliage-single", 25, 50, 2)]
    [InlineData(false, "scalar-y", 255, 31, 2)]
    [InlineData(true, "scalar-y", 255, 255, 3)]
    public void FadeFollowsPreparationAcrossCulls(bool shader, string cull, byte culledAlpha, byte reentryAlpha, byte pass)
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        var profile = ProfileManager.CurrentProfile;
        profile.UseObjectsFading = true;
        profile.UseCircleOfTransparency = true;
        profile.CircleOfTransparencyType = 1;
        profile.CircleOfTransparencyRadius = 100;
        bool scalarCase = cull == "scalar-y", single = cull == "foliage-single";
        seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = scalarCase ? (byte)10 : (byte)1, Flags = TileFlag.Animation };
        GameObject obj = single
            ? world.Writer.UpsertWorldItem(0x40000001, 1, 0, 1, 0, 0, 0, Direction.North, 0, Flags.None, 0, out _, out _)
            : Static.Create(world, 1, 0, 0);
        var chunk = Chunk.Create(world, 0, 0);
        var previousTiles = Chunk.StaticTileData;
        try
        {
            Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
            chunk.AddGameObject(obj, 0, 0);
        }
        finally { Chunk.StaticTileData = previousTiles; }
        Assert.Equal(scalarCase, obj.TransparentTest(5));
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        Set("_world", world);
        Set("_visibleChunks", new List<Chunk> { chunk });
        Set("_renderLists", new RenderLists());
        Set("_minPixel", new Vector2(-100, -100));
        Set("_maxPixel", new Vector2(100, 100));
        Set("_maxZ", 100);
        Set("_maxGroundZ", (sbyte)-1); // no picking in this device-free fixture
        Set("_alphaChanged", true);
        Set("_cotGradientMode", true);
        Set("<GpuGradientActive>k__BackingField", shader);
        Set("_cotPlayerScreenPos", new Vector2(-72, -66));
        Set("_cotRadiusSq", 10000f);
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;
        var checker = Activator.CreateInstance(type, true)!;
        var gpu = RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        bool previous = Settings.GlobalSettings.CotGradientShader;
        var snapField = typeof(GameScene).GetField("_snapAlphas", BindingFlags.Static | BindingFlags.NonPublic)!;
        var stepField = typeof(GameScene).GetField("_alphaStepSize", BindingFlags.Static | BindingFlags.NonPublic)!;
        object previousSnap = snapField.GetValue(null), previousStep = stepField.GetValue(null);
        try
        {
            snapField.SetValue(null, false);
            stepField.SetValue(null, 25);
            Settings.GlobalSettings.CotGradientShader = shader;
            Set("_gpuWorld", gpu);
            type.GetMethod("BeginFill")!.Invoke(checker, [scene]); // transition before this object enters view
            Frame(1, false);
            Assert.Equal(scalarCase && !shader ? 31 : 25, obj.AlphaHue);
            Assert.Equal(scalarCase ? shader ? 255 : 31 : 25, Opacity());
            for (uint frame = 2; frame <= 12; frame++) Frame(frame, true);
            Assert.Equal(culledAlpha, obj.AlphaHue);
            Assert.Equal(culledAlpha, Opacity());
            Frame(13, false);
            Assert.Equal(reentryAlpha, obj.AlphaHue);
            Assert.Equal(reentryAlpha, Opacity());
            Assert.Equal(pass, CotSelectionCheck.ReferencePassMask(true, scalarCase && shader, scalarCase, Opacity(), false, false));
        }
        finally
        {
            Settings.GlobalSettings.CotGradientShader = previous;
            snapField.SetValue(null, previousSnap);
            stepField.SetValue(null, previousStep);
        }

        void Set(string name, object value) => typeof(GameScene).GetField(name, PrivateInstance)!.SetValue(scene, value);
        byte Opacity()
        {
            var histories = (IDictionary)type.GetField("_old", PrivateInstance)!.GetValue(checker)!;
            object history = histories[obj]!;
            return ((CotSelectionCheck.OpacityHistory)history.GetType().GetField("Opacity")!.GetValue(history)!).Opacity;
        }
        void Frame(uint frame, bool culled)
        {
            int offsetX = culled && cull == "x" ? 500 : 0;
            int offsetY = culled ? cull is "y" or "foliage-y" or "mesh-y" or "foliage-single" or "scalar-y" ? 80 : cull == "tile" ? 1000 : 0 : 0;
            ref var data = ref seam.Game.UO.FileManager.TileData.StaticData[1];
            data.Flags = TileFlag.Animation | (culled && cull == "internal" ? TileFlag.Internal : 0);
            if (cull is "foliage-y" or "foliage-single") data.Flags |= TileFlag.Foliage;
            if (obj is Static st) st.IsVegetation = culled && cull == "vegetation";
            obj.InChunkMesh = culled && cull == "mesh-y";
            profile.HideVegetation = true;
            Set("_drawFrame", frame);
            Set("_foliageCount", 0);
            typeof(GameScene).GetProperty("FoliageIndex")!.SetValue(scene, (sbyte)(frame % 99 + 1));
            Set("_offset", new Point(offsetX, offsetY));
            Set("_gpuWorld", gpu);
            type.GetMethod("BeginFill")!.Invoke(checker, [scene]);
            type.GetMethod("CaptureChunk")!.Invoke(checker, [scene, chunk]);
            if (!(culled && cull == "tile"))
                type.GetMethod("WalkTile")!.Invoke(checker, [scene, obj, 150, chunk, false, single, false]);
            Set("_gpuWorld", null);
            obj.UpdateRealScreenPosition(offsetX, offsetY);
            // The far-Y tile is outside FillGameObjectList's walk bands, although its chunk is retained.
            if (!(culled && cull == "tile"))
                typeof(GameScene).GetMethod("AddTileToRenderListCore", PrivateInstance)!.MakeGenericMethod(typeof(NormalTraversal)).Invoke(scene,
                    [obj, false, 150, chunk, false, false, single, false]);
            int count = (int)typeof(GameScene).GetField("_foliageCount", PrivateInstance)!.GetValue(scene)!;
            var foliage = (GameObject[])typeof(GameScene).GetField("_foliages", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            for (int i = 0; i < count; i++)
                GameScene.CalculateAlpha(ref foliage[i].AlphaHue, foliage[i].FoliageIndex == scene.FoliageIndex ? 76 : 255);
            Set("_gpuWorld", gpu);
            type.GetMethod("EndFill")!.Invoke(checker, [scene]);
        }
    }

    [Theory]
    [InlineData(false, 25, false, false, 25)]
    [InlineData(true, 25, false, false, 25)]
    [InlineData(false, 0, false, false, 0)]
    [InlineData(true, 0, false, false, 0)]
    [InlineData(false, 0, true, false, 25)]
    [InlineData(true, 0, true, false, 25)]
    [InlineData(false, 0, false, true, 0)]
    [InlineData(true, 0, false, true, 0)]
    public void HiddenLandStopsOnlyTheFullWalkAfterItsFadeHasAlreadyReachedZero(
        bool shader, byte landAlpha, bool skipBaked, bool zForce, byte multiAlpha)
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        var profile = ProfileManager.CurrentProfile;
        profile.UseObjectsFading = true;
        profile.UseCircleOfTransparency = true;
        profile.CircleOfTransparencyType = 1;
        seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = 1 };
        var multi = Multi.Create(world, 1);
        var land = (Land)Activator.CreateInstance(typeof(Land), PrivateInstance | BindingFlags.Public,
            null, [world], null)!;
        land.InChunkMesh = true;
        land.AlphaHue = landAlpha;
        var chunk = new Chunk(world);
        var previousTiles = Chunk.StaticTileData;
        try
        {
            Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
            chunk.AddGameObject(land, 0, 0);
            chunk.AddGameObject(multi, 0, 0);
        }
        finally { Chunk.StaticTileData = previousTiles; }
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        Set("_world", world);
        Set("_visibleChunks", new List<Chunk> { chunk });
        Set("_renderLists", new RenderLists());
        Set("_minPixel", new Vector2(-100, -100));
        Set("_maxPixel", new Vector2(100, 100));
        Set("_maxZ", 100);
        Set("_maxGroundZ", (sbyte)-1);
        Set("_alphaChanged", true);
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;
        var checker = Activator.CreateInstance(type, true)!;
        var gpu = RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        bool previous = Settings.GlobalSettings.CotGradientShader;
        var snap = typeof(GameScene).GetField("_snapAlphas", BindingFlags.Static | BindingFlags.NonPublic)!;
        var step = typeof(GameScene).GetField("_alphaStepSize", BindingFlags.Static | BindingFlags.NonPublic)!;
        object previousSnap = snap.GetValue(null), previousStep = step.GetValue(null);
        try
        {
            snap.SetValue(null, false);
            step.SetValue(null, 25);
            Settings.GlobalSettings.CotGradientShader = shader;
            Set("_gpuWorld", gpu);
            type.GetMethod("BeginFill")!.Invoke(checker, [scene]);
            // Establish a declared initial history without walking or reading observed alpha.
            type.GetMethod("CaptureChunk")!.Invoke(checker, [scene, chunk]);
            var histories = (IDictionary)type.GetField("_old", PrivateInstance)!.GetValue(checker)!;
            object history = histories[land]!;
            history.GetType().GetField("Opacity")!.SetValue(history,
                new CotSelectionCheck.OpacityHistory { OldAlpha = landAlpha, FadeAlpha = landAlpha, Opacity = landAlpha });
            histories[land] = history;
            Set("_drawFrame", 1u);
            type.GetMethod("BeginFill")!.Invoke(checker, [scene]);
            type.GetMethod("CaptureChunk")!.Invoke(checker, [scene, chunk]);
            type.GetMethod("WalkTile")!.Invoke(checker,
                [scene, land, 150, chunk, skipBaked, false, false]);
            Set("_gpuWorld", null);
            land.UpdateRealScreenPosition(0, 0);
            multi.UpdateRealScreenPosition(0, 0);
            typeof(GameScene).GetMethod("AddFillTileToRenderList", PrivateInstance)!.MakeGenericMethod(typeof(NormalTraversal)).Invoke(scene,
                [land, false, chunk, !skipBaked, zForce, false]);
            Set("_gpuWorld", gpu);
            type.GetMethod("EndFill")!.Invoke(checker, [scene]);
            Assert.Equal(multiAlpha, multi.AlphaHue);
            object multiHistory = histories[multi]!;
            var opacity = (CotSelectionCheck.OpacityHistory)multiHistory.GetType().GetField("Opacity")!.GetValue(multiHistory)!;
            Assert.Equal(multiAlpha, opacity.Opacity);
            Assert.Equal(multiAlpha != 0, (uint)multiHistory.GetType().GetField("Admitted")!.GetValue(multiHistory)! == 1);
        }
        finally
        {
            Settings.GlobalSettings.CotGradientShader = previous;
            snap.SetValue(null, previousSnap);
            step.SetValue(null, previousStep);
        }
        void Set(string name, object value) => typeof(GameScene).GetField(name, PrivateInstance)!.SetValue(scene, value);
    }

    [Fact]
    public void OracleRefreshTracksLegacyIntervalsBetweenGpuFills()
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var profile = ClassicUO.Configuration.ProfileManager.CurrentProfile;
        profile.UseCircleOfTransparency = true;
        profile.CircleOfTransparencyType = 1;
        var settings = ClassicUO.Configuration.Settings.GlobalSettings;
        bool priorSwitch = settings.CotGradientShader;
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;
        var checker = Activator.CreateInstance(type, true)!;
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var gpu = RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer));
        try
        {
            settings.CotGradientShader = true;
            Fill(gpu, true);
            Fill(gpu, false);
            Fill(null, true);
            Fill(gpu, true);
            Fill(gpu, false);
        }
        finally { settings.CotGradientShader = priorSwitch; }

        void Fill(object renderer, bool refresh)
        {
            typeof(GameScene).GetField("_gpuWorld", PrivateInstance)!.SetValue(scene, renderer);
            type.GetMethod("BeginFill")!.Invoke(checker, [scene]);
            Assert.Equal(refresh, type.GetField("_historyRefresh", PrivateInstance)!.GetValue(checker));
        }
    }

    [Fact]
    public void ProbeDetailsKeepGenerationCameraAndUniformSnapshotAfterSettingsChange()
    {
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;
        var checker = Activator.CreateInstance(type, true)!;
        type.GetField("_probeActive", PrivateInstance)!.SetValue(checker, true);
        type.GetField("_emittedGeneration", PrivateInstance)!.SetValue(checker, 71L);
        type.GetField("_fillGeneration", PrivateInstance)!.SetValue(checker, 68u);
        type.GetField("_probeUniforms", PrivateInstance)!.SetValue(checker,
            new FrameUniforms { CotCenterX = 111, CotCenterY = 222, CotRadius = 37, CotZ = 5, MaxZ = 80 });
        type.GetField("_probeCamera", PrivateInstance)!.SetValue(checker,
            new WorldCamera { CenterX = 10.5, CenterY = 20.5, Zoom = 2, ViewportWidth = 801, ViewportHeight = 601 });
        var details = type.GetMethod("Detail", PrivateInstance)!;
        string before = (string)details.Invoke(checker, [0, 99L])!;
        var settings = ClassicUO.Configuration.Settings.GlobalSettings;
        bool previous = settings.CotGradientShader;
        try
        {
            settings.CotGradientShader = !previous;
            Assert.Equal(before, details.Invoke(checker, [0, 99L]));
            Assert.Contains("emitted_generation=71 fill_generation=68", before);
            Assert.Contains("cot:111,222,37,5,0", before);
            Assert.Contains("viewport=0,0,801,601", before);
        }
        finally { settings.CotGradientShader = previous; }
    }

    [Fact]
    public void NewFrameCannotReuseAnOldDynamicRangeAfterTeleport()
    {
        var previousGame = Client.Game;
        Client.UseForTests(GameController.CreateForTests(null));
        try
        {
            var gpu = (GpuWorldRenderer)Activator.CreateInstance(typeof(GpuWorldRenderer),
                PrivateInstance, null, new object[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null);
            var obj = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static));
            gpu.CotCheckDraws[obj] = (100, 101);
            gpu.BeginFrame<Uo.Render.OrdinarySubmission>();

            // This is the checker's range walk on a frame where the object was not emitted again.
            // Before the fix, dynamic[100] indexes this frame's empty span.
            if (gpu.CotCheckDraws.TryGetValue(obj, out var range))
                for (int n = range.Start; n < range.End; n++)
                    _ = gpu.DynamicInstances[n];
            Assert.Empty(gpu.CotCheckDraws);
        }
        finally
        {
            Client.UseForTests(previousGame);
        }
    }

    [Fact]
    public void CheckerCallbackContainsFaultsInsteadOfCrashingTheClient()
    {
        using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var callback = (Action<WorldRenderer>)typeof(GameScene).GetMethod("OnCotGradientSubmitted", PrivateInstance)
            .CreateDelegate(typeof(Action<WorldRenderer>), scene);
        Assert.Null(Xunit.Record.Exception(() => callback(world)));
        var checker = typeof(GameScene).GetField("_cotShadow", PrivateInstance).GetValue(scene);
        Assert.Equal(1, (int)checker.GetType().GetField("_overflow", PrivateInstance).GetValue(checker));
    }

    [Fact]
    public void CheckerFaultRetainsOutstandingReadbackSoItCanRetire()
    {
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic);
        var checker = Activator.CreateInstance(type, true);
        type.GetField("_pending", PrivateInstance).SetValue(checker, true);
        type.GetMethod("RecordFault").Invoke(checker, new object[] { new InvalidOperationException("test fault") });
        Assert.True((bool)type.GetField("_pending", PrivateInstance).GetValue(checker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckerFaultTracksWhetherRendererStillOwnsReadback(bool outstanding)
    {
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic);
        var checker = Activator.CreateInstance(type, true);
        var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
        typeof(Uo.Render.Renderer).GetField("_cotProbeFence", PrivateInstance)
            .SetValue(renderer, outstanding ? new IntPtr(42) : IntPtr.Zero);
        type.GetField("_renderer", PrivateInstance).SetValue(checker, renderer);
        type.GetField("_pending", PrivateInstance).SetValue(checker, true);
        type.GetField("_count", PrivateInstance).SetValue(checker, 7);

        type.GetMethod("RecordFault").Invoke(checker, new object[] { new InvalidOperationException("readback fault") });

        Assert.Equal(outstanding, (bool)type.GetField("_pending", PrivateInstance).GetValue(checker));
        Assert.Equal(7, (int)type.GetField("_count", PrivateInstance).GetValue(checker));
    }

    [Fact]
    public void FragmentControlsCountCapacityOverflowWithoutWritingPastTheProbe()
    {
        var type = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic);
        var checker = Activator.CreateInstance(type, true);
        type.GetField("_count", PrivateInstance).SetValue(checker, Uo.Render.Renderer.CotProbeCapacity - 1);
        type.GetMethod("AddFragmentControls", PrivateInstance).Invoke(checker,
            new object[] { new FrameUniforms { CotRadius = 100 } });
        Assert.Equal(Uo.Render.Renderer.CotProbeCapacity - 1, (int)type.GetField("_count", PrivateInstance).GetValue(checker));
        Assert.Equal(1, (int)type.GetField("_overflow", PrivateInstance).GetValue(checker));
    }
}
#endif
