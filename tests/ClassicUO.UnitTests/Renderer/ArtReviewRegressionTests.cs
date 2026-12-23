using ClassicUO.Graphics.Fna;
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class ArtReviewRegressionTests
{
    sealed class BlockedJob(ManualResetEventSlim entered, ManualResetEventSlim release) : Job
    {
        public override void Run() { entered.Set(); release.Wait(); }
    }

    [Fact]
    public async Task WorkerTeardownWaitsForMappedMemoryWriterToExit()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var workers = new WorkerPool(1);
        workers.Enqueue(new BlockedJob(entered, release), true);
        Assert.True(entered.Wait(5000));
        var dispose = Task.Run(workers.Dispose);
        try { Assert.NotSame(dispose, await Task.WhenAny(dispose, Task.Delay(1200))); }
        finally { release.Set(); await dispose; }
    }

    [Theory]
    [InlineData(1, 0, 0, DepthFormat.None, 0, true)]
    [InlineData(0, 1, 1, DepthFormat.Depth24Stencil8, 4, false)]
    [InlineData(1, 0, 1, DepthFormat.Depth24Stencil8, 4, false)]
    [InlineData(1, 1, 0, DepthFormat.Depth24Stencil8, 4, false)]
    [InlineData(1, 1, 1, DepthFormat.Depth24Stencil8, 4, true)]
    public void NativeCandidateMustHaveEveryRequestedAttachment(int color, int depth, int msaa, DepthFormat format, int samples, bool valid)
        => Assert.Equal(valid, GpuInterop.RenderTargetAllocationValid((IntPtr)color, (IntPtr)depth, (IntPtr)msaa, format, samples));

    [Fact]
    public void NativeAllocationCallbackOnlyCapturesResourceErrorsAndNeverDeviceLoss()
    {
        Assert.True(FnaResourceAllocation.CanCapture("Failed to create texture!", "out of memory"));
        Assert.True(FnaResourceAllocation.CanCapture("Failed to recreate color buffer texture!", ""));
        Assert.False(FnaResourceAllocation.CanCapture("Failed to create texture!", "VK_ERROR_DEVICE_LOST"));
        Assert.False(FnaResourceAllocation.CanCapture("shader compiler failure", ""));
    }

    [Fact]
    public unsafe void ScopedNativeCallbackReturnsAllocationFailureWithoutUnwinding()
    {
        Assembly.Load("SDL3.Core").GetType("SDL3.SDL")!.GetMethod("SDL_ClearError")!.Invoke(null, null);
        var callback = (delegate* unmanaged[Cdecl]<IntPtr, void>)typeof(FnaResourceAllocation)
            .GetMethod("CaptureError", BindingFlags.NonPublic | BindingFlags.Static)!.MethodHandle.GetFunctionPointer();
        using (FnaResourceAllocation.Begin())
        {
            fixed (byte* message = "Failed to create texture!\0"u8) callback((IntPtr)message);
            Assert.Equal("Failed to create texture!", FnaResourceAllocation.Error);
        }
        using (FnaResourceAllocation.Begin()) Assert.Null(FnaResourceAllocation.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void ThirtyThreePageChunkRecordsAllRequiredPagesIncludingCachedReuse(bool safety)
    {
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        var previous = BakeJob.Pack;
        try
        {
            var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
            void Set(string field, object value) => typeof(PageResidency).GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(pages, value);
            Set("LogicalCount", 40); Set("_layerOf", new int[40]); Set("_layerUsed", new long[40]);
            Set("<Demand>k__BackingField", new ArtDemand(40));
            if (safety) Set("<Allowance>k__BackingField", new ArtAllowance(400, 400, 10, 40));
            var chunks = new ChunkStore(pack, null, 128);
            var sprites = new SpriteInstance[33];
            for (int i = 0; i < sprites.Length; i++) sprites[i] = new SpriteInstance { PageHue = (uint)i, Whf = 1 | 1 << 12 };
            chunks.InjectDebugChunk(sprites, sprites.Length);
            byte* mapped = stackalloc byte[4096];
            uint offset = 0;
            Assert.Equal(1, chunks.StageUploads(mapped, ref offset, 4096, 1));
            pages.BeginFrame();
            Assert.Equal(1, chunks.BuildDrawList(new RectI(-1, -1, 2, 2), new ChunkDraw[2], pages, 1, out _));
            Assert.Equal(33, pages.Demand.Count);
            pages.BeginFrame(); chunks.TouchVisiblePages(pages, 2);
            Assert.Equal(33, pages.Demand.Count);
        }
        finally { BakeJob.Pack = previous; }
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, false)]
    public void FirstSightAndDroppedSpritesCannotCommitARecoveryFrame(int firstSight, int dropped, bool complete)
        => Assert.Equal(complete, WorldFrameReadiness.CompleteCurrentFrame(true, 0, 0, 0, 0, firstSight, dropped));
}
