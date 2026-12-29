using System;
using System.IO;
using System.Reflection;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;
using static SDL3.SDL;
using static SDL3.SdlNative;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(GpuDeviceCollection))]
[Trait("Category", "GpuDevice")]
public sealed unsafe class PageStepsDeviceTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Size = 8, Mips = 4;
    static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Fields)!.SetValue(owner, value);
    static T Get<T>(object owner, string field) => (T)owner.GetType().GetField(field, Fields)!.GetValue(owner)!;

    [SdlGpuDriverFact("vulkan")] public void VulkanCopiesEveryUsedMipAndSerializesReplacements() => Copies("vulkan");
    [SdlGpuDriverFact("direct3d12")] public void D3D12CopiesEveryUsedMipAndSerializesReplacements() => Copies("direct3d12");
    [SdlGpuDriverFact("vulkan")] public void VulkanAllowanceClampsStartAndAdmitsOnlyAffordableBatches() => Allowance("vulkan");
    [SdlGpuDriverFact("direct3d12")] public void D3D12AllowanceClampsStartAndAdmitsOnlyAffordableBatches() => Allowance("direct3d12");

    [SdlGpuDriverFact("vulkan")] public void VulkanUntrackedGrowthDoesNotWait() => Untracked("vulkan");
    [SdlGpuDriverFact("direct3d12")] public void D3D12UntrackedGrowthDoesNotWait() => Untracked("direct3d12");

    static void Untracked(string driver) => GpuDevice.OnWindowThread(() =>
    {
        using var context = new SdlGpuContext(driver, 64, 32, false);
        foreach (int step in new[] { 4, 32 })
        {
            var pages = new PageResidency(context.Native, new string[160], PixelFormat.Rgba8, Size, Mips, null,
                step == 4 ? 16 : 32, 4, 1, maxLayers: step == 4 ? 32 : 160, layerStep: step);
            IntPtr commands = SDL_AcquireGPUCommandBuffer(context.Native);
            IntPtr copy = SDL_BeginGPUCopyPass(commands);
            try
            {
                int start = pages.Layers;
                pages.ResidentCount = start - 2;
                pages.Upload(copy, 1);
                Assert.Equal(start + step, pages.Layers);
                Assert.Equal(0, pages.RetiringBytes);
                pages.ResidentCount = pages.Layers - 2;
                pages.Upload(copy, 2);
                Assert.Equal(start + 2 * step, pages.Layers);
                Assert.Equal(2, pages.Growth.Count);
            }
            finally
            {
                SDL_EndGPUCopyPass(copy);
                Assert.True(SDL_SubmitGPUCommandBuffer(commands));
                SDL_WaitForGPUIdle(context.Native);
                pages.Dispose();
            }
        }
        Assert.Empty(context.Messages);
    });

    [SdlGpuDriverFact("vulkan")] public void VulkanFailuresSuppressHeadroomAndBoundNeededRetries() => FailedSteps("vulkan");
    [SdlGpuDriverFact("direct3d12")] public void D3D12FailuresSuppressHeadroomAndBoundNeededRetries() => FailedSteps("direct3d12");

    static void FailedSteps(string driver) => GpuDevice.OnWindowThread(() =>
    {
        using var context = new SdlGpuContext(driver, 64, 32, driver == "vulkan");
        var pages = new PageResidency(context.Native, new string[64], PixelFormat.Rgba8, Size, Mips, null,
            16, 4, 1, maxLayers: 24, layerStep: 4);
        var ci = Get<SDL_GPUTextureCreateInfo>(pages, "_ci");
        var bad = ci;
        if (driver == "vulkan") bad.width = 0;
        else bad.format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_INVALID;
        Set(pages, "_ci", bad);
        TextWriter previous = Console.Error;
        using var log = new StringWriter();
        IntPtr commands = SDL_AcquireGPUCommandBuffer(context.Native);
        IntPtr copy = SDL_BeginGPUCopyPass(commands);
        try
        {
            Console.SetError(log);
            pages.ResidentCount = 14;
            pages.Upload(copy, 1);
            string failure = log.ToString();
            Assert.Contains("16 -> 20", failure);
            context.Messages.Clear();
            Assert.True(Get<GrowthPolicy>(pages, "_growth").CanRetry(2)); // a needed growth does not wait for it
            for (int f = 2; f <= 500; f++) pages.Upload(copy, f);
            Assert.Empty(context.Messages); // optional headroom is never retried, even after the pause
            Assert.Equal(failure, log.ToString());
            Assert.True(Get<GrowthPolicy>(pages, "_growth").CanRetry(501));
            var logical = Get<int[]>(pages, "_logicalOf");
            var used = Get<long[]>(pages, "_layerUsed");
            for (int i = 0; i < 16; i++) { logical[i] = i; used[i] = 501; pages.Demand.Touch(i); }
            pages.ResidentCount = 16;
            pages.Demand.Touch(16);
            Stage(pages, 16, 501, 0xAB);
            pages.Upload(copy, 501);
            Assert.Equal(driver == "vulkan" ? 2 : 0, context.Messages.Count); // step target then smallest fit (17)
            Assert.False(Get<GrowthPolicy>(pages, "_growth").CanRetry(620));
            Assert.True(Get<GrowthPolicy>(pages, "_growth").CanRetry(621));
            Assert.Equal(uint.MaxValue, pages.Table[16]);
            Assert.Equal(1, pages.LoadedNotPlaced);
            Assert.Equal(0, pages.Evictions);
            context.Messages.Clear();
            for (int f = 502; f < 621; f++)
            {
                Array.Fill(used, (long)f);
                pages.Upload(copy, f);
            }
            Assert.Empty(context.Messages);
            Array.Fill(used, 621L);
            pages.Upload(copy, 621);
            Assert.Equal(driver == "vulkan" ? 2 : 0, context.Messages.Count);
            Assert.False(Get<GrowthPolicy>(pages, "_growth").CanRetry(740));
            Assert.True(Get<GrowthPolicy>(pages, "_growth").CanRetry(741));
            Assert.Equal(failure, log.ToString()); // needed failures also log once until success
            context.Messages.Clear();
            Set(pages, "_ci", ci);
            Array.Fill(used, 741L);
            pages.Upload(copy, 741);
            Assert.Equal(20, pages.Layers);
            Assert.True(pages.IsResident(16));
            Assert.Equal(16u, pages.Table[16]);
            Assert.False(pages.GrowFailed);
            Assert.Equal(1, pages.Growth.Count);
            Assert.Equal(0, pages.Evictions);
        }
        finally
        {
            Console.SetError(previous);
            if (Get<byte[]>(pages, "_slotState")[0] == 2)
                SDL_UnmapGPUTransferBuffer(context.Native, Get<IntPtr[]>(pages, "_staging")[0]);
            SDL_EndGPUCopyPass(copy);
            Assert.True(SDL_SubmitGPUCommandBuffer(commands));
            SDL_WaitForGPUIdle(context.Native);
            pages.Dispose();
        }
        Assert.Empty(context.Messages);
    });

    static void Stage(PageResidency pages, int page, long frame, byte value)
    {
        var transfer = Get<IntPtr[]>(pages, "_staging")[0];
        new Span<byte>((void*)SDL_MapGPUTransferBuffer(Get<IntPtr>(pages, "_device"), transfer, false), (int)pages.ChainBytes).Fill(value);
        var job = Get<PageJob[]>(pages, "_jobs")[0];
        job.Page = page; job.Size = Size; job.Mips = Mips; job.Ok = true;
        Get<byte[]>(pages, "_slotState")[0] = 2;
        Get<long[]>(pages, "_requested")[page] = frame;
    }

    static void Allowance(string driver) => GpuDevice.OnWindowThread(() =>
    {
        using var context = new SdlGpuContext(driver, 64, 32, false);
        long chain = PageFormats.ChainBytes(Size, Mips, PixelFormat.Rgba8);
        foreach (int ceiling in new[] { 12, 15, 24, 30, 48 })
        foreach (int reserve in new[] { 0, 24 })
        {
            var pages = new PageResidency(context.Native, new string[64], PixelFormat.Rgba8, Size, Mips, null,
                24, 4, 1, maxLayers: 256, layerStep: 4, artSteadyBytes: ceiling * chain, artReserveBytes: reserve * chain);
            using var retirement = new CopyRetirement(_ => false, _ => { });
            pages.Retire = retirement;
            try
            {
                Assert.Equal(Math.Min(24, ceiling), pages.Layers);
                Assert.Equal(ceiling, pages.MaxLayers);
                int required = ceiling <= 24 ? ceiling : ceiling == 48 ? 40 : 25;
                for (int i = 0; i < required; i++) pages.Demand.Touch(i);
                IntPtr commands = SDL_AcquireGPUCommandBuffer(context.Native);
                IntPtr copy = SDL_BeginGPUCopyPass(commands);
                pages.Upload(copy, 1);
                bool refused = ceiling > 24 && reserve == 0;
                Assert.Equal(refused ? 24 : ceiling, pages.Layers);
                Assert.Equal(refused ? ArtFallbackReason.PeakAllowanceExceeded : ArtFallbackReason.None, pages.ArtOutcome.Reason);
                Assert.Equal(refused || ceiling <= 24 ? 0 : 1, pages.Growth.Count);
                SDL_EndGPUCopyPass(copy);
                Assert.True(SDL_SubmitGPUCommandBuffer(commands));
                Assert.True(SDL_WaitForGPUIdle(context.Native));
            }
            finally { pages.Dispose(); }
        }
        Assert.Empty(context.Messages);
    });

    [SdlGpuDriverFact("vulkan")] public void VulkanFailureKeepsOldArrayAndRetriesSmallerOrEqualAfterPause() => Failure("vulkan");
    [SdlGpuDriverFact("direct3d12")] public void D3D12FailureKeepsOldArrayAndRetriesSmallerOrEqualAfterPause() => Failure("direct3d12");

    static void Failure(string driver) => GpuDevice.OnWindowThread(() =>
    {
        using var context = new SdlGpuContext(driver, 64, 32, driver == "vulkan");
        foreach (int step in new[] { 0, 4 })
        foreach (int retryTarget in new[] { 20, 24 })
        {
            var pages = new PageResidency(context.Native, new string[64], PixelFormat.Rgba8, Size, Mips, null,
                16, 4, 1, maxLayers: 24, layerStep: step);
            using var retirement = new CopyRetirement(_ => false, _ => { });
            pages.Retire = retirement;
            TextWriter previous = Console.Error;
            using var log = new StringWriter();
            try
            {
                pages.ResidentCount = 14;
                for (int i = 0; i < 21; i++) pages.Demand.Touch(i);
                var ci = Get<SDL_GPUTextureCreateInfo>(pages, "_ci");
                var bad = ci;
                if (driver == "vulkan") bad.width = 0;
                else bad.format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_INVALID;
                Set(pages, "_ci", bad);
                var old = pages.Texture;
                IntPtr commands = SDL_AcquireGPUCommandBuffer(context.Native);
                IntPtr copy = SDL_BeginGPUCopyPass(commands);
                Console.SetError(log);
                pages.Upload(copy, 20, true);
                Assert.True(pages.GrowFailed);
                Assert.Equal(old, pages.Texture);
                Assert.Equal(16, pages.Layers);
                Assert.Equal(0, pages.RetiringBytes);
                Assert.Equal(0, pages.Growth.Count);
                context.Messages.Clear();
                string failure = log.ToString();
                Assert.Contains("growth 16 -> 24 layers failed", failure);
                Set(pages, "_ci", ci);
                if (retryTarget == 20)
                {
                    pages.Demand.BeginFrame();
                    for (int i = 0; i < 17; i++) pages.Demand.Touch(i);
                }
                for (int f = 21; f < 140; f++) pages.Upload(copy, f, true);
                Assert.Equal(failure, log.ToString());
                Assert.Equal(old, pages.Texture);
                pages.Upload(copy, 140, true);
                Assert.Equal(step == 0 ? 16 : retryTarget, pages.Layers);
                Assert.Equal(step == 0 ? 0 : 1, pages.Growth.Count);
                Assert.Equal(step == 0, pages.GrowFailed);
                SDL_EndGPUCopyPass(copy);
                Assert.True(SDL_SubmitGPUCommandBuffer(commands));
                Assert.True(SDL_WaitForGPUIdle(context.Native));
                Assert.Empty(context.Messages);
            }
            finally
            {
                Console.SetError(previous);
                SDL_WaitForGPUIdle(context.Native);
                pages.Dispose();
            }
        }
        Assert.Empty(context.Messages);
    });

    static void Copies(string driver) => GpuDevice.OnWindowThread(() =>
    {
        using var context = new SdlGpuContext(driver, 64, 32, false);
        long chain = PageFormats.ChainBytes(Size, Mips, PixelFormat.Rgba8);
        var pages = new PageResidency(context.Native, new string[64], PixelFormat.Rgba8, Size, Mips, null,
            16, 4, 1, maxLayers: 24, layerStep: 4);
        bool retired = false;
        using var retirement = new CopyRetirement(_ => retired, _ => { });
        pages.Retire = retirement;
        IntPtr upload = SDL_CreateGPUTransferBuffer(context.Native, new SDL_GPUTransferBufferCreateInfo
        {
            usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD, size = 15 * 4 * Size * Size * 4
        });
        IntPtr download = IntPtr.Zero;
        try
        {
            var expected = new byte[15 * 4 * Size * Size * 4];
            var logicalOf = Get<int[]>(pages, "_logicalOf");
            var layerOf = Get<int[]>(pages, "_layerOf");
            for (int i = 0; i < 14; i++)
            {
                int layer = i == 13 ? 15 : i;
                int page = 30 - i;
                logicalOf[layer] = page;
                layerOf[page] = layer;
                pages.Table[page] = (uint)layer;
                for (int m = 0; m < Mips; m++)
                    expected.AsSpan((i * Mips + m) * 256, (Size >> m) * (Size >> m) * 4).Fill((byte)(1 + i * Mips + m));
            }
            pages.ResidentCount = 14;
            pages.TableDirty = false;
            uint[] table = (uint[])pages.Table.Clone();
            expected.CopyTo(new Span<byte>((void*)SDL_MapGPUTransferBuffer(context.Native, upload, false), expected.Length));
            SDL_UnmapGPUTransferBuffer(context.Native, upload);
            IntPtr commands = SDL_AcquireGPUCommandBuffer(context.Native);
            IntPtr copy = SDL_BeginGPUCopyPass(commands);
            for (int i = 0; i < 14; i++)
                for (int m = 0; m < Mips; m++)
                {
                    uint dim = (uint)(Size >> m);
                    var src = new SDL_GPUTextureTransferInfo { transfer_buffer = upload, offset = (uint)((i * Mips + m) * 256) };
                    var dst = new SDL_GPUTextureRegion { texture = pages.Texture, layer = (uint)(i == 13 ? 15 : i), mip_level = (uint)m, w = dim, h = dim, d = 1 };
                    SDL_UploadToGPUTexture(copy, in src, in dst, false);
                }
            Stage(pages, 31, 1, 0xAB);
            for (int m = 0; m < Mips; m++) expected.AsSpan((14 * Mips + m) * 256, (Size >> m) * (Size >> m) * 4).Fill(0xAB);
            pages.Upload(copy, 1);
            Assert.True(pages.IsResident(31));
            Assert.Equal(13u, pages.Table[31]);
            Assert.Equal(1, pages.TotalUploads);
            table[31] = 13;
            Assert.Equal(20, pages.Layers);
            Assert.Equal(16 * pages.ChainBytes, pages.RetiringBytes);
            Assert.True(retirement.Staged);
            for (int i = 0; i < 21; i++) pages.Demand.Touch(i);
            pages.Upload(copy, 1);
            Assert.Equal(20, pages.Layers);
            Assert.Equal(1, pages.Growth.Count);
            SDL_EndGPUCopyPass(copy);
            Assert.True(SDL_SubmitGPUCommandBuffer(commands));
            long serial = retirement.Submit();
            retirement.Track(serial, (IntPtr)1);
            Assert.True(SDL_WaitForGPUIdle(context.Native));
            retired = true;

            commands = SDL_AcquireGPUCommandBuffer(context.Native);
            copy = SDL_BeginGPUCopyPass(commands);
            pages.Upload(copy, 2);
            Assert.Equal(24, pages.Layers);
            Assert.Equal(20 * pages.ChainBytes, pages.RetiringBytes);
            Assert.Equal(2, pages.Growth.Count);
            Assert.Equal(20, pages.Growth.LastFrom);
            Assert.Equal(24, pages.Growth.LastTo);
            Assert.InRange(pages.Growth.LastMs, 0, pages.Growth.TotalMs);
            Assert.Equal(table, pages.Table);
            Assert.True(pages.TableDirty);
            Assert.Equal(0, pages.Evictions);
            download = SDL_CreateGPUTransferBuffer(context.Native, new SDL_GPUTransferBufferCreateInfo
            {
                usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD, size = (uint)expected.Length
            });
            for (int i = 0; i < 15; i++)
                for (int m = 0; m < Mips; m++)
                {
                    uint dim = (uint)(Size >> m);
                    var src = new SDL_GPUTextureRegion { texture = pages.Texture, layer = (uint)(i == 13 ? 15 : i == 14 ? 13 : i), mip_level = (uint)m, w = dim, h = dim, d = 1 };
                    var dst = new SDL_GPUTextureTransferInfo { transfer_buffer = download, offset = (uint)((i * Mips + m) * 256) };
                    SDL_DownloadFromGPUTexture(copy, in src, in dst);
                }
            SDL_EndGPUCopyPass(copy);
            Assert.True(SDL_SubmitGPUCommandBuffer(commands));
            Assert.True(SDL_WaitForGPUIdle(context.Native));
            byte* read = (byte*)SDL_MapGPUTransferBuffer(context.Native, download, false);
            for (int i = 0; i < 15; i++)
                for (int m = 0; m < Mips; m++)
                {
                    int offset = (i * Mips + m) * 256, bytes = (Size >> m) * (Size >> m) * 4;
                    Assert.True(expected.AsSpan(offset, bytes).SequenceEqual(new ReadOnlySpan<byte>(read + offset, bytes)));
                }
            SDL_UnmapGPUTransferBuffer(context.Native, download);
            long second = retirement.Submit();
            retirement.Track(second, (IntPtr)2);
            pages.Upload(IntPtr.Zero, 3);
            Assert.Equal(0, pages.RetiringBytes);
            Assert.Equal(2, pages.Growth.Count);
            long frame = 4;
            AllocationAssert.Zero(() =>
            {
                pages.BeginFrame();
                pages.Upload(IntPtr.Zero, frame++);
            }, operationsPerBatch: 100);
        }
        finally
        {
            SDL_WaitForGPUIdle(context.Native);
            if (download != IntPtr.Zero) SDL_ReleaseGPUTransferBuffer(context.Native, download);
            SDL_ReleaseGPUTransferBuffer(context.Native, upload);
            pages.Dispose();
        }
        Assert.Empty(context.Messages);
    });
}
