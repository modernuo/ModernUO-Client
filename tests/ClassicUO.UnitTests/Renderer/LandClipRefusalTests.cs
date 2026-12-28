using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(DepthModelSwitchCollection))]
public class LandClipRefusalTests
{
    [Fact]
    public void LegacyModeTransitionsInvalidateEvenNonvisibleLoadedMeshesOnlyOnce()
    {
        using var seam = new GameSeam();
        var world = new ClassicUO.Game.World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 4, 4);
        typeof(ClassicUO.Game.World).GetProperty("Map")!.SetValue(world, map);
        var first = map.LoadEmptyChunkForTest(0, 0);
        var outsideView = map.LoadEmptyChunkForTest(3, 3);
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        typeof(GameScene).GetField("_world", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, world);
        var select = typeof(GameScene).GetMethod("SetLegacyLandClipActive", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(select);
        foreach (bool active in new[] { true, false })
        {
            first.Mesh.IsDirty = outsideView.Mesh.IsDirty = false;
            select.Invoke(scene, new object[] { active });
            Assert.True(first.Mesh.IsDirty);
            Assert.True(outsideView.Mesh.IsDirty);
            first.Mesh.IsDirty = outsideView.Mesh.IsDirty = false;
            for (int i = 0; i < 32; i++) select.Invoke(scene, new object[] { active });
            Assert.False(first.Mesh.IsDirty);
            Assert.False(outsideView.Mesh.IsDirty);
        }
    }

    [Theory]
    [InlineData("Depth-stencil renderbuffer creation failed! Error Code: 8007000E", true)]
    [InlineData("Depth-stencil renderbuffer RT view creation failed! Error Code: 8007000E", true)]
    [InlineData("Texture2D render target creation failed! Error Code: 8007000E", true)]
    [InlineData("Texture2D creation failed! Error Code: 887A0005", false)]
    [InlineData("Depth-stencil renderbuffer creation failed! Error Code: 887A0006", false)]
    public void LegacyAllocationErrorsAreRecoverableExceptDeviceLoss(string message, bool capture)
        => Assert.Equal(capture, FnaResourceAllocation.CanCapture(message, ""));

    [Theory]
    [InlineData("D3D11")]
    [InlineData("OpenGL")]
    [InlineData("OpenGL ES 3.2")]
    [InlineData(null)]
    public void UnvalidatedLegacyBackendIsRefusedBeforeNativeAllocation(string backend)
    {
        Assert.NotNull(LandSurfaceClip.LegacyBackendReason(backend));
        Assert.Null(LandSurfaceClip.LegacyBackendReason("SDLGPU"));
        Assert.Null(LandSurfaceClip.LegacyBackendReason("SDL_GPU direct3d12")); // our own
    }

    [Fact]
    public void NeverEnabledPreparationHasNoStateWritesOrAllocations()
    {
        using var seam = new GameSeam();
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var prepare = typeof(GameScene).GetMethod("PrepareLandClip", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // A disabled boundary must not dereference a target or device.
        LandSurfaceClip.OverrideForTests = false;
        var call = prepare.CreateDelegate<Prepare>(scene);
        try
        {
            LandSurfaceClip.OverrideForTests = true;
            call(null!, null!, false, false, true, null!);
            AllocationAssert.AtMost(0, () =>
            {
                for (int i = 0; i < 1024; i++) call(null!, null!, false, false, true, null!);
            });
        }
        finally { LandSurfaceClip.OverrideForTests = null; }
        foreach (string field in new[] { "_landWorld", "_landSurface", "_landClipInactiveReason", "_landAllocationFailure" })
            Assert.Null(typeof(GameScene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
        foreach (string field in new[] { "_landClipPrepared", "_landClipActive", "_gpuLandClipActive" })
            Assert.Equal(false, typeof(GameScene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
    }

    // What lies over the GPU renderer's world is clipped by the batcher's program, which our device builds beforehand.
    [Fact]
    public void WithTheGpuRenderer_APipelineThatCannotBeBuilt_RefusesTheClip()
    {
        using var seam = new GameSeam();
        const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var previousDepth = DepthModel.OverrideForTests;
        DepthModel.OverrideForTests = false;
        try
        {
            foreach (bool refuse in new[] { false, true })
            {
                var gpu = new ClassicUO.UnitTests.Graphics.FakeSdlGpu();
                using var device = new ClassicUO.Graphics.SdlGpu.SdlGpuGfxDevice(gpu, 1, 8, 8);
                if (refuse) gpu.NoPipelineFor = p => p.Pixel.Entry == "LandClipPixel";
                var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
                var targets = new RenderTargets();
                typeof(RenderTargets).GetField("_worldRenderTarget", Fields)!.SetValue(targets, device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true));
                typeof(GameScene).GetMethod("PrepareLandClip", Fields)!.CreateDelegate<Prepare>(scene)(targets, new UltimaBatcher2D(device), true, true, true, null!);
                Assert.Equal(!refuse, typeof(GameScene).GetField("_gpuLandClipActive", Fields)!.GetValue(scene));
                var reason = (string)typeof(GameScene).GetField("_landClipInactiveReason", Fields)!.GetValue(scene)!;
                if (refuse) Assert.Contains("LandClip", reason);
                else Assert.Null(reason);
            }
        }
        finally { DepthModel.OverrideForTests = previousDepth; }
    }
    private delegate void Prepare(RenderTargets targets, UltimaBatcher2D batcher, bool requested, bool gpu, bool supported, string reason);

    [Fact]
    public void LatchedLegacyRefusalReusesReasonAndAllocatesNothingOnLaterFrames()
    {
        using var seam = new GameSeam();
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        var targets = new RenderTargets();
        var world = new FnaGfxDevice(new Graphics.FakeFnaDevice(), false).CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
        typeof(RenderTargets).GetField("_worldRenderTarget", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(targets, world);
        const string refusal = "target format/allocation: refused";
        var batcher = new UltimaBatcher2D(new Graphics.RecordingGfxDevice { Record = false });
        typeof(GameScene).GetField("_landAllocationFailure", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, refusal);
        var prepare = typeof(GameScene).GetMethod("PrepareLandClip", BindingFlags.NonPublic | BindingFlags.Instance)!.CreateDelegate<Prepare>(scene);
        var previous = LandSurfaceClip.OverrideForTests;
        var previousDepth = DepthModel.OverrideForTests;
        try
        {
            LandSurfaceClip.OverrideForTests = true; DepthModel.OverrideForTests = false;
            prepare(targets, batcher, true, false, true, null!);
            // The preference can change after selection; later stages use the captured frame value.
            LandSurfaceClip.OverrideForTests = false;
            AllocationAssert.AtMost(0, () =>
            {
                for (int i = 0; i < 1024; i++) prepare(targets, batcher, true, false, true, null!);
            });
            Assert.Same(refusal, typeof(GameScene).GetField("_landClipInactiveReason", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(scene));
            Assert.False(scene.LandClipActive);
            Assert.False(LandSurfaceClip.Requested);
        }
        finally { LandSurfaceClip.OverrideForTests = previous; DepthModel.OverrideForTests = previousDepth; }
    }

    [Theory]
    [InlineData("Depth-stencil renderbuffer creation failed! Error Code: 0x8007000E")]
    [InlineData("Depth-stencil renderbuffer RT view creation failed! Error Code: 0x8007000E")]
    public unsafe void LegacyOutOfMemoryCallbackReturnsWithoutUnmanagedUnwind(string text)
    {
        SDL3.SDL.SDL_ClearError();
        var callback = (delegate* unmanaged[Cdecl]<IntPtr, void>)typeof(FnaResourceAllocation)
            .GetMethod("CaptureError", BindingFlags.NonPublic | BindingFlags.Static)!.MethodHandle.GetFunctionPointer();
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        using (FnaResourceAllocation.Begin())
        {
            fixed (byte* message = bytes) callback((IntPtr)message);
            Assert.Equal(text, FnaResourceAllocation.Error);
        }
    }

    [Fact]
    public void ActiveAnchorStorageIsPooledAndReusedWithoutFrameAllocations()
    {
        var gpu = (GpuWorldRenderer)Activator.CreateInstance(typeof(GpuWorldRenderer), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null)!;
        void Set(string name, object value) => typeof(GpuWorldRenderer).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, value);
        Set("_dynamic", new Uo.Render.SpriteInstance[16]);
        gpu.StampLandAnchors(0, 2, 12);
        var field = typeof(GpuWorldRenderer).GetField("_landAnchors", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var buffer = (float[])field.GetValue(gpu)!;
        AllocationAssert.AtMost(0, () =>
        {
            for (int i = 0; i < 1024; i++) gpu.StampLandAnchors(0, 2, 12);
        });
        Assert.Equal(12, buffer[0]); Assert.Equal(12, buffer[1]);
        gpu.Dispose();
        Assert.Null(field.GetValue(gpu));
        var returned = Uo.Buffers.BufferPool.Rent<float>(16);
        try { Assert.Same(buffer, returned); }
        finally { Uo.Buffers.BufferPool.Return(returned); }
    }

    private delegate void PrepareGpu(in Uo.Render.Renderer.FrameInput frame);

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("format")]
    [InlineData("depth")]
    [InlineData("samples")]
    [InlineData("disable")]
    public void NativeFailureSurvivesStableRequestsAndClearsOnRealInvalidation(string change)
    {
        var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
        var failure = typeof(Uo.Render.Renderer).GetField("_landFailure", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var format = renderer.ColorFormat;
        renderer.UpdateLandClipRequest(true, 800, 600, format, false, 0);
        const string reason = "persistent allocation refusal";
        failure.SetValue(renderer, reason);
        AllocationAssert.AtMost(0, () =>
        {
            for (int i = 0; i < 1024; i++) renderer.UpdateLandClipRequest(true, 800, 600, format, false, 0);
        });
        Assert.Same(reason, renderer.LandClipFailureReason);
        renderer.UpdateLandClipRequest(change != "disable", change == "width" ? 801u : 800u,
            change == "height" ? 601u : 600u, change == "format" ? format + 1 : format,
            change == "depth", change == "samples" ? 2 : 0);
        Assert.Null(renderer.LandClipFailureReason);
    }

    [Fact]
    public void RefusedGpuPreparationIsCachedAndCanTransitionOffWithoutNativeWork()
    {
        var renderer = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
        var prepare = typeof(Uo.Render.Renderer).GetMethod("PrepareLandClip", BindingFlags.NonPublic | BindingFlags.Instance)!.CreateDelegate<PrepareGpu>(renderer);
        var frame = new Uo.Render.Renderer.FrameInput { LandClip = true, Uniforms = new Uo.Render.FrameUniforms { DepthModel = 1 } };
        prepare(in frame);
        Assert.Equal("depth_model", renderer.LandClipInactiveReason);
        AllocationAssert.AtMost(0, () =>
        {
            for (int i = 0; i < 1024; i++) prepare(in frame);
        });
        Assert.False(renderer.LandClipActive);
        frame.LandClip = false;
        prepare(in frame);
        Assert.Equal("disabled", renderer.LandClipInactiveReason);
        Assert.False(renderer.LandClipActive);
    }

    [Fact]
    public void AnchorGrowthPreservesEarlierObjectsFromTheSameCapture()
    {
        var gpu = (GpuWorldRenderer)Activator.CreateInstance(typeof(GpuWorldRenderer), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { new ClassicUO.Graphics.Fna.FnaHost(new ClassicUO.UnitTests.Graphics.FakeFnaHostDevice(), false, false), null }, null)!;
        void Set(string name, object value) => typeof(GpuWorldRenderer).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(gpu, value);
        Set("_dynamic", new Uo.Render.SpriteInstance[16]);
        var spare = Uo.Buffers.BufferPool.Rent<float>(32);
        spare.AsSpan().Fill(-999);
        Uo.Buffers.BufferPool.Return(spare);
        try
        {
            gpu.StampLandAnchors(0, 2, 91.25f);
            Set("_dynamic", new Uo.Render.SpriteInstance[32]);
            gpu.StampLandAnchors(2, 1, 17);
            var anchors = (float[])typeof(GpuWorldRenderer).GetField("_landAnchors", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(gpu)!;
            Assert.Equal(91.25f, anchors[0]);
            Assert.Equal(91.25f, anchors[1]);
            Assert.Equal(17, anchors[2]);
        }
        finally { gpu.Dispose(); }
    }

}
