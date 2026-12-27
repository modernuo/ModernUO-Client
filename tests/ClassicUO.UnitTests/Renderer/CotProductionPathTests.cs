#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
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
    [InlineData(false, 25)] [InlineData(true, 25)]
    [InlineData(false, 100)] [InlineData(true, 100)]
    [InlineData(false, 125)] [InlineData(true, 125)]
    public void FoliageFadeInAtZoomChangeKeepsZeroAlphaQueueRejection(bool gradient, int step)
    {
        using var f = new Fixture(gradient, 0, false);
        f.FoliageAtZoomChange(0, step, false);
        f.Collect();
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        var context = Get<Array>(f.Checker, "_contexts").GetValue(0)!;
        Assert.Equal((byte)0, Get<byte>(context, "PrequeueAlpha"));
        Assert.False(Get<bool>(context, "PrequeueEligible"));
        Assert.Equal((byte)step, Get<byte>(context, "Opacity"));
        Assert.Contains("prequeue_alpha=0", f.Detail());
        Assert.Contains($"after_fill_opacity={step}", f.Detail());
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Extra);
        Assert.Equal(0, f.Counts.Missing);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AdmittedFoliageStillReportsDroppedSubmission(bool gradient)
    {
        using var f = new Fixture(gradient, 25, false);
        f.FoliageAtZoomChange(25, 25, false);
        Set(f.RenderWorld, "_cotSubmittedInstances", 0);
        Set(f.RenderWorld, "_transCount", 0);
        f.Collect();
        Assert.Equal(2, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(1, f.Counts.Pass);
    }

    [Fact]
    public void ShaderEligibleZeroAlphaFoliageRetainsQueueException()
    {
        using var f = new Fixture(true, 0, false);
        f.FoliageAtZoomChange(0, 25, true);
        f.Collect();
        Assert.Equal(3, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        var context = Get<Array>(f.Checker, "_contexts").GetValue(0)!;
        Assert.Equal((byte)0, Get<byte>(context, "PrequeueAlpha"));
        Assert.True(Get<bool>(context, "PrequeueEligible"));
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreadyBakeDoesNotReportMissing(bool gradient)
    {
        using var f = new Fixture(gradient, 255, true);
        f.Baked(false);
        f.Collect();
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UploadAfterFramePreparationCannotChangeExpectedSubmission(bool gradient)
    {
        using var f = new Fixture(gradient, 255, true);
        f.Baked(false);
        f.PrepareAvailability();
        f.Upload(); // Renderer.StageUploads runs after BuildFrame, before the submitted callback.
        f.Collect(false);
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
        // Next frame the same ready object is required. Removing its actual submission must fail.
        f.Collect();
        Assert.Equal(gradient ? 3 : 1, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(1, f.Counts.Pass);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadyBakeMissingExpectedObjectStillReportsMismatch(bool gradient)
    {
        using var f = new Fixture(gradient, 255, true);
        f.Baked(true, false);
        f.Collect();
        Assert.Equal(gradient ? 3 : 1, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(1, f.Counts.Pass);
        Assert.Equal(gradient ? 1 : 0, f.Counts.Missing);
    }

    [Fact]
    public void DelayedProbeKeepsBothSidesOfGeneration538WhileFillAdvancesFrom585()
    {
        using var f = new Fixture(true, 255, true);
        Set(f.Checker, "_generation", 537L);
        Set(f.RenderWorld, "Frame", 585L);
        // Advance the fill and capture independent history before collection.
        Set(f.Scene, "_drawFrame", 585u);
        f.Capture();
        f.Collect();
        f.Transport.Ready = false;
        Set(f.RenderWorld, "Frame", 600L);
        Set(f.Scene, "_drawFrame", 600u);
        Set(f.Scene, "_offset", new Point(10000, 10000));
        f.ActualAlpha(0);
        f.Collect();
        Assert.Equal(585L, Get<long>(f.Checker, "_emittedGeneration"));
        Assert.Equal(585u, Get<uint>(f.Checker, "_fillGeneration"));
        f.Transport.Ready = true;
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
        Assert.Equal(0, f.Counts.Extra);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveStaticKeepsFadeHistoryAfterMoreThan600CulledFills(bool gradient)
    {
        using var f = new Fixture(gradient, 255, false, 1);
        f.Walk(false);
        Set(f.Scene, "_drawFrame", 611u);
        CheckType.GetMethod("BeginFill")!.Invoke(f.Checker, [f.Scene]);
        f.Capture();
        f.Walk(false);
        f.Collect();
        Assert.Equal(gradient ? 3 : 1, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MeshRebuildCannotChangeTheAlreadyChosenWalkBands(bool gradient)
    {
        using var f = new Fixture(gradient, 255, false, 1);
        f.RebuildShrinkingBands();
        f.Walk(false); // old conservative band includes this tile; object Y culling rejects it
        f.ActualAlpha(0); // the hidden pass hides the undrawn baked static
        f.Collect();
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void CulledOrMarginTileDoesNotRequireStaticWalk(bool gradient, bool margin)
    {
        using var f = new Fixture(gradient, 255, false, 1);
        f.Cull(margin);
        f.ActualAlpha(0);
        f.Collect();
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void NonresidentReferenceArtIsNotAnExpectedSubmission(bool gradient)
    {
        using var f = new Fixture(gradient, 255, true);
        Get<int[]>(f.RenderWorld.Pages, "_layerOf")[0] = -1;
        f.Collect();
        Assert.Equal(0, Get<byte[]>(f.Checker, "_expectedMask")[0]);
        f.Read();
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, f.Counts.Missing);
    }

    [Fact]
    public void StableReferenceCaptureAndReadbackDoNotAllocate()
    {
        using var f = new Fixture(true, 255, true);
        var run = CheckType.GetMethod("Run")!.CreateDelegate<Action<GameScene, GpuWorldRenderer, Matrix, WorldCamera, bool>>(f.Checker);
        var begin = CheckType.GetMethod("BeginFill")!.CreateDelegate<Action<GameScene>>(f.Checker);
        var capture = CheckType.GetMethod("CaptureChunk")!.CreateDelegate<Action<GameScene, Chunk>>(f.Checker);
        var end = CheckType.GetMethod("EndFill")!.CreateDelegate<Action<GameScene>>(f.Checker);
        var chunk = Get<Chunk>(f, "_chunk");
        var camera = Get<WorldCamera>(f, "_camera");
        var matrix = Matrix.CreateTranslation(100, 100, 0);
        void Frame()
        {
            begin(f.Scene); capture(f.Scene, chunk); end(f.Scene);
            f.RenderWorld.CotCheckCaptureAvailability();
            run(f.Scene, f.Gpu, matrix, camera, false);
        }
        for (int n = 0; n < 32; n++) Frame();
        AllocationAssert.AtMost(0, () =>
        {
            for (int n = 0; n < 1000; n++) Frame();
        });
        Assert.Equal(0, f.Counts.Pass);
        Assert.Equal(0, Get<int>(f.Checker, "_overflow"));
    }

    [Theory]
    [InlineData("none", 3, 3, 0)]
    [InlineData("intrinsic", 1, 3, 1)]
    [InlineData("ring", 3, 1, 1)]
    [InlineData("whole", 3, 0, 1)]
    [InlineData("snap-none", 3, 3, 0)]
    [InlineData("snap-ring", 3, 1, 1)]
    [InlineData("snap-whole", 3, 0, 1)]
    public void ProductionObservationAndRunRejectMutationsBeforeSnapshot(string mutation, byte intrinsic, byte submitted, int failures)
    {
        bool rasterBoundary = mutation.StartsWith("snap-");
        if (rasterBoundary) mutation = mutation.Substring(5);
        using var f = new Fixture(true, 255, true, rasterBoundary: rasterBoundary);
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
        if (rasterBoundary)
        {
            var context = Get<Array>(f.Checker, "_contexts").GetValue(0)!;
            var bounds = Get<CotSelectionCheck.ReferenceBounds>(context, "Bounds");
            Assert.InRange(bounds.Left, 1279.50006, 1279.50007);
            Assert.InRange(bounds.Top, 201.33197, 201.33198);
        }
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
        public bool Ready = true;
        public bool Pending { get; private set; }
        public byte[] Bytes = [];
        private long _generation;
        public bool Submit(ReadOnlySpan<CotProbeInput> inputs, FrameUniforms u, long generation)
        {
            if (Bytes.Length != inputs.Length * 4) Bytes = new byte[inputs.Length * 4];
            else Array.Clear(Bytes);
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
            if (!Pending || !Ready) return false;
            Bytes.CopyTo(rgba);
            Pending = false;
            return true;
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly PackSet _previousPack = BakeJob.Pack;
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
        private WorldCamera _camera = new() { Zoom = 1, ViewportWidth = 200, ViewportHeight = 200 };
        private Matrix _matrix = Matrix.CreateTranslation(100, 100, 0);

        public Fixture(bool gradient, byte alpha, bool settled, int phase = 0, bool rasterBoundary = false)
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
            sprites[0x4001] = rasterBoundary
                ? new SpriteEntry { OrigW = 198, OrigH = 144, W = 198, H = 133 }
                : new SpriteEntry { OrigW = 44, OrigH = 80, W = 44, H = 80 };
            _seam.Game.UO.FileManager.Arts.SetTablesForTests(sprites);
            _obj = Static.Create(world, 1, 0, 0);
            if (rasterBoundary)
            {
                // These tile/pack inputs independently produce the review rectangle (-3333,68500,198,133).
                _obj.X = 1486; _obj.Y = 1633; _obj.Z = -1;
                var camera = new Camera(.5f, 2.5f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = 1.2f };
                camera.SetWorldOffset(-4740, 68330);
                var center = camera.GpuCenter(1280, 720);
                _camera = new WorldCamera { CenterX = center.X, CenterY = center.Y, Zoom = center.Scale, ViewportWidth = 1280, ViewportHeight = 720 };
                _matrix = Matrix.CreateScale(center.Scale) * Matrix.CreateTranslation(
                    (float)(640 + (-4740 - center.X) * center.Scale), (float)(360 + (68330 - center.Y) * center.Scale), 0);
            }
            _chunk = Chunk.Create(world, _obj.X >> 3, _obj.Y >> 3);
            var tiles = Chunk.StaticTileData;
            try { Chunk.StaticTileData = _seam.Game.UO.FileManager.TileData.StaticData; _chunk.AddGameObject(_obj, _obj.X & 7, _obj.Y & 7); }
            finally { Chunk.StaticTileData = tiles; }
            _obj.InChunkMesh = true;
            _chunk.GpuSeenFrame = phase == 3 ? 6u : 9u;
            _chunk.GpuFreshSteps = !settled && phase == 2 ? 12 : 0;
            Scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            Gpu = (GpuWorldRenderer)Activator.CreateInstance(typeof(GpuWorldRenderer), Fields, null, [new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null], null)!;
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
            if (rasterBoundary)
            {
                Set(Scene, "_offset", new Point(-4740, 68330));
                Set(Scene, "_minPixel", new Vector2(-10000, -10000)); Set(Scene, "_maxPixel", new Vector2(10000, 10000));
                Set(Scene, "_cotPlayerScreenPos", Vector2.Transform(new Vector2(1270, 300), Matrix.Invert(_matrix)));
                Set(Scene, "_cotRadiusSq", (80 / _camera.Zoom) * (80 / _camera.Zoom));
                instance.X = -3333; instance.Y = 68500; instance.Whf = SpriteInstance.PackWhf(198, 133, 0);
            }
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
            Set(RenderWorld, "<CotCheckUniforms>k__BackingField", new FrameUniforms { CotGradient = gradient ? 1u : 0u,
                CotCenterX = rasterBoundary ? 1270 : 100, CotCenterY = rasterBoundary ? 300 : 100, CotRadius = 80 });
            CheckType.GetMethod("BeginFill")!.Invoke(Checker, [Scene]);
            Set(Checker, "_historyRefresh", false);
            var ht = CheckType.GetNestedType("History", BindingFlags.NonPublic)!;
            var h = Activator.CreateInstance(ht)!;
            ht.GetField("Incarnation")!.SetValue(h, _obj.Incarnation);
            ht.GetField("Opacity")!.SetValue(h, new CotSelectionCheck.OpacityHistory { FadeAlpha = alpha, Opacity = alpha });
            Get<IDictionary>(Checker, "_old")[_obj] = h;
            CheckType.GetMethod("CaptureChunk")!.Invoke(Checker, [Scene, _chunk]);
            RenderWorld.CotCheckSubmitted = _ => { };
            Baked(true, true, true);
        }
        public void Walk(bool skip) => CheckType.GetMethod("WalkTile")!.Invoke(Checker, [Scene, _obj, 150, _chunk, skip, false, false]);
        public string Detail() => (string)CheckType.GetMethod("Detail", Fields)!.Invoke(Checker, [0, 1L])!;
        public void FoliageAtZoomChange(byte initial, int step, bool eligible)
        {
            var stepField = typeof(GameScene).GetField("_alphaStepSize", BindingFlags.Static | BindingFlags.NonPublic)!;
            var snapField = typeof(GameScene).GetField("_snapAlphas", BindingFlags.Static | BindingFlags.NonPublic)!;
            object previousStep = stepField.GetValue(null)!, previousSnap = snapField.GetValue(null)!;
            try
            {
                stepField.SetValue(null, step); snapField.SetValue(null, false);
                _obj.InChunkMesh = false;
                _obj.AlphaHue = initial;
                _seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles
                    { Height = eligible ? (byte)10 : (byte)1, Flags = TileFlag.Foliage | TileFlag.Animation };
                Set(Scene, "_drawFrame", 11u); Set(Scene, "_alphaChanged", true);
                Set(Scene, "_renderLists", new RenderLists());
                Set(Scene, "_gpuFoliage", new List<Static>());
                Set(Scene, "<GpuGradientActive>k__BackingField", Settings.GlobalSettings.CotGradientShader);
                typeof(GameScene).GetProperty("FoliageIndex")!.SetValue(Scene, (sbyte)1);
                _camera = new WorldCamera { Zoom = .4f, ViewportWidth = 200, ViewportHeight = 200 };
                _matrix = Matrix.CreateScale(.4f) * Matrix.CreateTranslation(100, 100, 0);
                var uniforms = RenderWorld.CotCheckUniforms;
                uniforms.CotRadius = 32;
                Set(RenderWorld, "<CotCheckUniforms>k__BackingField", uniforms);
                CheckType.GetMethod("BeginFill")!.Invoke(Checker, [Scene]);
                Capture(); Walk(false);
                // Exercise the real queue gate before the same final foliage fade as FillGameObjectList.
                typeof(GameScene).GetMethod("PushToRenderQueue", Fields)!.Invoke(Scene, [_obj, false, false]);
                bool queued = _obj.DrawnFrame == 11;
                Assert.Equal(initial != 0 || eligible && Settings.GlobalSettings.CotGradientShader, queued);
                GameScene.CalculateAlpha(ref _obj.AlphaHue, 255);
                CheckType.GetMethod("EndFill")!.Invoke(Checker, [Scene]);
                Assert.Equal(Math.Min(255, initial + step), _obj.AlphaHue);
                var instance = Get<SpriteInstance[]>(Gpu, "_dynamic")[0];
                instance.Light = eligible && Settings.GlobalSettings.CotGradientShader ? SpriteInstance.LightCot : 0;
                instance.Alpha = eligible && Settings.GlobalSettings.CotGradientShader ? (byte)255 : _obj.AlphaHue;
                Get<SpriteInstance[]>(Gpu, "_dynamic")[0] = instance;
                Get<SpriteInstance[]>(RenderWorld, "_dynamic")[0] = instance;
                Set(RenderWorld, "_cotSubmittedInstances", queued ? 1 : 0);
                Set(RenderWorld, "_transCount", queued ? 1 : 0);
            }
            finally { stepField.SetValue(null, previousStep); snapField.SetValue(null, previousSnap); }
        }
        public void Capture() => CheckType.GetMethod("CaptureChunk")!.Invoke(Checker, [Scene, _chunk]);
        public void RebuildShrinkingBands()
        {
            Set(Scene, "_drawFrame", 11u);
            Set(Scene, "_minPixel", new Vector2(-100, 500)); Set(Scene, "_maxPixel", new Vector2(600, 600));
            _chunk.WalkZLo = -128; _chunk.WalkZHi = 127;
            Set(Scene, "_fillSeq", 11u);
            var bands = FillDiamond.ComputeBands(0, 0, new Vector2(-100, 500), new Vector2(600, 600), true, default, 80);
            typeof(GameScene).GetMethod("ZBandChunkMasks", Fields)!.Invoke(Scene, [_chunk, 0, 0, true, bands, 0UL, false]);
            _chunk.RecomputeWalkZ();
            Capture();
        }
        public void Cull(bool margin)
        {
            Set(Scene, "_drawFrame", 11u);
            if (margin)
            {
                _chunk.ReachCells = 0;
                Set(Scene, "_vmRing", true); Set(Scene, "_vmWalk", true);
                Set(Scene, "_vmViewBounds", new FillDiamond.Bounds { DLo = 100, DHi = 200, SLo = 100, SHi = 200 });
            }
            else Set(Scene, "_minPixel", new Vector2(2000, 2000));
            Capture();
        }
        public void Baked(bool ready, bool match = true, bool dynamic = false)
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            Set(pack, "BlocksX", _chunk.X + 1); Set(pack, "BlocksY", _chunk.Y + 1);
            var chunks = new ChunkStore(pack, null, 32);
            Set(RenderWorld, "Chunks", chunks);
            Set(RenderWorld, "_ovTable", new OverrideEntry[1]);
            var instance = Get<SpriteInstance[]>(Gpu, "_dynamic")[0];
            chunks.InjectDeviceMapChunk([instance], [BakeJob.ObjectKey((_obj.Y & 7) * 8 + (_obj.X & 7), true, _obj.Z, match ? 1 : 2)], 1, _chunk.X, _chunk.Y);
            if (ready) Upload();
            if (!dynamic)
            {
                Gpu.CotCheckDraws.Clear();
                Set(Gpu, "_dynamicCount", 0); Set(RenderWorld, "_dynCount", 0);
            }
            if (!ready) { Set(RenderWorld, "_cotSubmittedInstances", 0); Set(RenderWorld, "_transCount", 0); }
        }
        public unsafe void Upload()
        {
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            Assert.Equal(1, RenderWorld.Chunks.StageUploads(mapped, ref offset, 4096, 64));
        }
        public void PrepareAvailability() => RenderWorld.CotCheckCaptureAvailability();
        public void ActualAlpha(byte alpha)
        {
            var instances = Get<SpriteInstance[]>(Gpu, "_dynamic");
            instances[0].Alpha = alpha;
            Get<SpriteInstance[]>(RenderWorld, "_dynamic")[0] = instances[0];
        }
        public void Collect(bool prepare = true) { if (prepare) PrepareAvailability(); Run(false); }
        public void Read() => Run(true);
        private void Run(bool holding) => CheckType.GetMethod("Run")!.Invoke(Checker, [Scene, Gpu, _matrix, _camera, holding]);
        public void Dispose() { BakeJob.Pack = _previousPack; Settings.GlobalSettings.CotGradientShader = _previousShader; _seam.Dispose(); }
    }
}
#endif
