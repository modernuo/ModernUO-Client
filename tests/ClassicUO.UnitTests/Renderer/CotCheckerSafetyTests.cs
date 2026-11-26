#if CUO_DEVTOOLS
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotCheckerSafetyTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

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
                PrivateInstance, null, new object[] { IntPtr.Zero, null }, null);
            var obj = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static));
            gpu.CotCheckDraws[obj] = (100, 101);
            gpu.BeginFrame();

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
        Assert.Null(Record.Exception(() => callback(world)));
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
        Assert.Equal(Uo.Render.Renderer.CotProbeCapacity, (int)type.GetField("_count", PrivateInstance).GetValue(checker));
        Assert.Equal(1, (int)type.GetField("_overflow", PrivateInstance).GetValue(checker));
    }
}
#endif
