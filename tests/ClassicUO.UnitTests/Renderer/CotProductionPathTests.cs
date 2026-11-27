#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotProductionPathTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type CheckType = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;
    private static void Set(object obj, string field, object value) => obj.GetType().GetField(field, Fields)!.SetValue(obj, value);
    private static T Get<T>(object obj, string field) => (T)obj.GetType().GetField(field, Fields)!.GetValue(obj)!;

    [Theory]
    [InlineData("none", 3, 3, 0)]
    [InlineData("intrinsic", 1, 3, 1)]
    [InlineData("ring", 3, 1, 1)]
    [InlineData("whole", 3, 0, 1)]
    public void ProductionObservationAndRunRejectMutationsBeforeSnapshot(string mutation, byte intrinsic, byte submitted, int failures)
    {
        using var f = new Fixture(true, 255, true);
        f.Walk(true);
        // Defects are injected upstream of CotCheckSubmissionMask and production host pass selection.
        if (mutation == "intrinsic") f.Transport.PassEligibility = false;
        if (mutation == "ring") Set(f.RenderWorld, "_transCount", 0);
        if (mutation == "whole")
        {
            Set(f.RenderWorld, "_cotSubmittedInstances", 0);
            Set(f.RenderWorld, "_transCount", 0);
        }
        f.Collect();
        Assert.Equal(3, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        Assert.True(Get<bool[]>(f.Checker, "_expected")[0]);
        Assert.Equal(submitted, Get<byte[]>(f.Checker, "_submittedPassMask")[0]);
        Assert.Equal(intrinsic, f.Transport.Bytes[2]);
        // Change live observations after collection: readback must consume the saved submission snapshot.
        Set(f.RenderWorld, "_transCount", 1);
        Set(f.RenderWorld, "_cotSubmittedInstances", 1);
        f.Transport.PassEligibility = true;
        f.Read();
        Assert.Equal(failures, f.Counts.Pass);
        Assert.Equal(mutation == "whole" ? 1 : 0, f.Counts.Missing);
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
        Assert.Equal(0, f.Counts.Fragment);
    }

    [Fact]
    public void RunRejectsWrongSkipFlagWithoutChangingIndependentFullWalkExpectation()
    {
        using var f = new Fixture(false, 25, false, 1);
        f.Walk(true);
        f.Collect();
        Assert.Equal(2, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        Assert.Equal(1, Get<int>(f.Checker, "_overflow"));
        f.Read();
        Assert.Equal(1, f.Counts.Pass);
    }

    [Theory]
    [InlineData(false, 25)] [InlineData(false, 0)]
    [InlineData(true, 25)] [InlineData(true, 0)]
    public void RequiredFullWalkKeepsOwnedFadeAndRecordsActualParticipation(bool gradient, byte alpha)
    {
        using var f = new Fixture(gradient, alpha, false, 1);
        f.Walk(false);
        f.ActualAlpha(alpha == 0 ? (byte)0 : gradient ? (byte)255 : alpha);
        f.Collect();
        Assert.Equal(alpha == 0 ? 0 : gradient ? 3 : 2, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
        Assert.Equal(0, f.Counts.Extra);
    }

    [Fact]
    public void UnexpectedFullWalkAlsoDisagreesWithIndependentSettledDelegation()
    {
        using var f = new Fixture(true, 255, true);
        f.Walk(false);
        f.Collect();
        Assert.Equal(1, Get<int>(f.Checker, "_overflow"));
        Assert.Equal(3, Get<byte[]>(f.Checker, "_expectedMask")[0]);
    }

    [Theory]
    [InlineData(false, 25, 0)] [InlineData(false, 0, 0)]
    [InlineData(true, 25, 0)] [InlineData(true, 0, 0)]
    [InlineData(false, 25, 1)] [InlineData(false, 0, 1)]
    [InlineData(true, 25, 1)] [InlineData(true, 0, 1)]
    [InlineData(false, 25, 2)] [InlineData(false, 0, 2)]
    [InlineData(true, 25, 2)] [InlineData(true, 0, 2)]
    [InlineData(false, 25, 3)] [InlineData(false, 0, 3)]
    [InlineData(true, 25, 3)] [InlineData(true, 0, 3)]
    public void RunRejectsMissingRequiredWalkEvenWhenGradientWouldNormalizeAlpha(bool gradient, byte alpha, int phase)
    {
        using var f = new Fixture(gradient, alpha, false, phase);
        // Production defect: required full/fresh walk omitted, leaving the settled bake visible.
        f.Collect();
        Assert.Equal(1, Get<int>(f.Checker, "_overflow")); // real checker-fault, not just a helper assertion
        byte expectedMask = alpha == 0 ? (byte)0 : gradient ? (byte)3 : (byte)2;
        Assert.Equal(expectedMask, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        Assert.Equal(alpha != 0 && gradient, Get<bool[]>(f.Checker, "_expected")[0]);
        f.Read();
        Assert.Equal(alpha == 0 || !gradient ? 1 : 0, f.Counts.Pass);
        Assert.Equal(1, Get<int>(f.Checker, "_overflow")); // report once per fill
    }

    // Raw GPU I/O replacement only. Uses the production host pass contract (CotGradient.PassMask),
    // not ReferencePassMask or checker arrays. This exercises the pass-decision seam without a device;
    // it does not execute/recompile HLSL. PassEligibility corrupts its input before pass observation.
    private sealed class ProbeTransport : ICotProbeTransport
    {
        public bool PassEligibility = true;
        public bool Pending { get; private set; }
        public byte[] Bytes = [];
        private long _generation;
        public bool Submit(ReadOnlySpan<CotProbeInput> inputs, FrameUniforms u, long generation)
        {
            Bytes = new byte[inputs.Length * 4];
            _generation = generation;
            for (int n = 0; n < inputs.Length; n++)
            {
                var p = inputs[n];
                bool cot = u.CotGradient != 0 && (p.Instance.Light & SpriteInstance.LightCot) != 0;
                byte scalar = CotGradient.Alpha(p.AnchorX, p.AnchorY, u.CotCenterX, u.CotCenterY, u.CotRadius, true);
                if (p.PadY >= 2)
                {
                    bool preview = (p.Instance.Light & SpriteInstance.LightCotPreview) != 0;
                    bool custom = (p.Instance.Light & SpriteInstance.LightCotOverride) != 0;
                    float dx = p.AnchorX - u.CotCenterX, dy = p.AnchorY - u.CotCenterY;
                    bool inside = dx * dx + dy * dy < u.CotRadius * u.CotRadius;
                    bool covered = preview || custom ? p.PadY == 3 : p.PadY == 3 ? inside : !inside;
                    byte a = covered ? custom ? (byte)192 : preview ? (byte)((scalar + 1) / 2) : scalar : (byte)0;
                    Bytes.AsSpan(n * 4, 4).Fill(a);
                    continue;
                }
                Bytes[n * 4] = scalar;
                Bytes[n * 4 + 1] = cot ? (byte)255 : (byte)0;
                Bytes[n * 4 + 2] = p.PadY != 0 && p.Instance.Alpha != 0
                    ? (byte)CotGradient.PassMask(p.Instance, cot && PassEligibility) : (byte)0;
            }
            return Pending = true;
        }
        public bool TryRead(Span<byte> rgba, out long generation, out int count)
        {
            generation = _generation;
            count = Bytes.Length / 4;
            if (!Pending) return false;
            Bytes.CopyTo(rgba);
            Pending = false;
            return true;
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Network.Packets.GameSeam _seam = new();
        private readonly bool _previousShader = Settings.GlobalSettings.CotGradientShader;
        public readonly GameScene Scene;
        public readonly GpuWorldRenderer Gpu;
        public readonly WorldRenderer RenderWorld = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        public readonly object Checker = Activator.CreateInstance(CheckType, true)!;
        public readonly ProbeTransport Transport = new();
        private readonly Static _obj;
        private readonly Chunk _chunk;
        public CotSelectionCheck.Counts Counts => Get<CotSelectionCheck.Counts>(Checker, "_failures");
        private readonly WorldCamera _camera = new() { Zoom = 1, ViewportWidth = 200, ViewportHeight = 200 };

        public Fixture(bool gradient, byte alpha, bool settled, int phase = 0)
        {
            Settings.GlobalSettings.CotGradientShader = gradient;
            var profile = ProfileManager.CurrentProfile;
            profile.UseObjectsFading = true;
            profile.UseCircleOfTransparency = gradient;
            profile.CircleOfTransparencyType = 1;
            profile.CircleOfTransparencyRadius = 80;
            var world = new World(); world.CreatePlayer(1);
            _seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles { Height = 10 };
            var sprites = new SpriteEntry[0x4002];
            sprites[0x4001] = new SpriteEntry { OrigW = 44, OrigH = 80, W = 44, H = 80 };
            _seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
            _obj = Static.Create(world, 1, 0, 0);
            _chunk = Chunk.Create(world, 0, 0);
            var tiles = Chunk.StaticTileData;
            try { Chunk.StaticTileData = _seam.Game.UO.FileManager.TileData.StaticData; _chunk.AddGameObject(_obj, 0, 0); }
            finally { Chunk.StaticTileData = tiles; }
            _obj.InChunkMesh = true;
            _chunk.GpuSeenFrame = phase == 3 ? 6u : 9u;
            _chunk.GpuFreshSteps = !settled && phase == 2 ? 12 : 0;
            Scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            Gpu = (GpuWorldRenderer)Activator.CreateInstance(typeof(GpuWorldRenderer), Fields, null, [IntPtr.Zero, null], null)!;
            Set(Gpu, "_world", RenderWorld);
            Set(Scene, "_gpuWorld", Gpu); Set(Scene, "_world", world);
            Set(Scene, "_visibleChunks", new List<Chunk> { _chunk });
            Set(Scene, "_drawFrame", 10u); Set(Scene, "_maxZ", 127);
            Set(Scene, "_minPixel", new Vector2(-100, -100)); Set(Scene, "_maxPixel", new Vector2(600, 480));
            Set(Scene, "_gpuSkipEnabled", settled || phase != 0);
            Set(Scene, "_gpuFullSteps", !settled && phase == 1 ? 12 : 0);
            Set(Scene, "_gpuMouse", new Point(10000, 10000));
            Set(Scene, "_cotRadiusSq", 6400f);
            var instance = new SpriteInstance { X = -22, Y = -58, Whf = SpriteInstance.PackWhf(44, 80, 0), Light = gradient ? SpriteInstance.LightCot : 0 };
            Set(Gpu, "_dynamic", new[] { instance }); Set(Gpu, "_dynamicCount", 1);
            Gpu.CotCheckDraws[_obj] = (0, 1);
            Set(RenderWorld, "_dynamic", new[] { instance }); Set(RenderWorld, "_dynCount", 1);
            Set(RenderWorld, "_trans", new uint[] { 0 }); Set(RenderWorld, "_transCount", 1);
            Set(RenderWorld, "_table", new[] { new ChunkDraw() });
            Set(RenderWorld, "_cotSubmittedChunks", 1); Set(RenderWorld, "_cotSubmittedInstances", 1); Set(RenderWorld, "_cotSubmittedDraw", true);
            var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
            Set(pages, "LogicalCount", 1); Set(pages, "_layerOf", new int[] { 0 }); Set(RenderWorld, "Pages", pages);
            var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
            Set(renderer, "<MaxTranslucent>k__BackingField", 1);
            renderer.CotProbeTransport = Transport; Set(RenderWorld, "Renderer", renderer);
            Set(RenderWorld, "<CotCheckUniforms>k__BackingField", new FrameUniforms { CotGradient = gradient ? 1u : 0u, CotCenterX = 100, CotCenterY = 100, CotRadius = 80 });
            CheckType.GetMethod("BeginFill")!.Invoke(Checker, [Scene]);
            Set(Checker, "_historyRefresh", false);
            var ht = CheckType.GetNestedType("History", BindingFlags.NonPublic)!;
            var h = Activator.CreateInstance(ht)!;
            ht.GetField("Incarnation")!.SetValue(h, _obj.Incarnation);
            ht.GetField("Opacity")!.SetValue(h, new CotSelectionCheck.OpacityHistory { FadeAlpha = alpha, Opacity = alpha });
            Get<IDictionary>(Checker, "_old")[_obj] = h;
            CheckType.GetMethod("CaptureChunk")!.Invoke(Checker, [Scene, _chunk]);
        }
        public void Walk(bool skip) => CheckType.GetMethod("WalkTile")!.Invoke(Checker, [Scene, _obj, 150, _chunk, skip, false, false]);
        public void ActualAlpha(byte alpha)
        {
            var instances = Get<SpriteInstance[]>(Gpu, "_dynamic");
            instances[0].Alpha = alpha;
            Get<SpriteInstance[]>(RenderWorld, "_dynamic")[0] = instances[0];
        }
        public void Collect() => Run(false);
        public void Read() => Run(true);
        private void Run(bool holding) => CheckType.GetMethod("Run")!.Invoke(Checker, [Scene, Gpu, Matrix.CreateTranslation(100, 100, 0), _camera, holding]);
        public void Dispose() { Settings.GlobalSettings.CotGradientShader = _previousShader; _seam.Dispose(); }
    }
}
#endif
