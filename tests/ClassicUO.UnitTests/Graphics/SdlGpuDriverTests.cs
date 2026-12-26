// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Concurrent;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using SDL3;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>Skipped where SDL_GPU has no such driver.</summary>
    internal sealed class SdlGpuDriverFactAttribute : FactAttribute
    {
        private static readonly ConcurrentDictionary<string, Lazy<string>> _reasons = new();

        public SdlGpuDriverFactAttribute(string driver) => Skip = _reasons.GetOrAdd(driver, d => new Lazy<string>(() => Reason(d))).Value;

        private static string Reason(string driver)
        {
            if (OperatingSystem.IsMacOS())
            {
                return "macOS wants SDL's video on the main thread, which the test host keeps";
            }

            try
            {
                // SDL finds the Vulkan driver through its video part, which makes no window
                if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
                {
                    return $"no display: {SDL_GetError()}";
                }
            }
            catch (DllNotFoundException)
            {
                return "SDL3 is not next to the tests";
            }

            bool has = SDL_GPUSupportsShaderFormats(SdlGpuDriverTests.Formats, driver);
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);

            return has ? null : $"no {driver} device for SDL_GPU";
        }
    }

    /// <summary><see cref="SdlGpuGfxDevice"/> on a real device, without a window: what the driver itself makes of the uploads.</summary>
    [Collection(nameof(GpuDeviceCollection))]
    [Trait("Category", "GpuDevice")]
    public sealed unsafe class SdlGpuDriverTests
    {
        internal const SDL_GPUShaderFormat Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_KeepsWhatEachDrawReads() => With("vulkan", KeepsWhatEachDrawReads);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_KeepsWhatEachDrawReads() => With("direct3d12", KeepsWhatEachDrawReads);

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_ReadsBackWhatWasWritten() => With("vulkan", ReadsBackWhatWasWritten);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_ReadsBackWhatWasWritten() => With("direct3d12", ReadsBackWhatWasWritten);

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_AllocatesNothing_InSteadyFrames() => With("vulkan", AllocatesNothing);

        private static void With(string driver, Action<SdlGpuGfxDevice, IntPtr> test) => GpuDevice.OnWindowThread(() =>
        {
            Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
            IntPtr native = IntPtr.Zero;

            try
            {
                native = SDL_CreateGPUDevice(Formats, false, driver);
                Assert.True(native != IntPtr.Zero, SDL_GetError());
                using var device = new SdlGpuGfxDevice(new SdlGpuApi(), native, 64, 32);
                test(device, native);
                Assert.Equal(0, device.FailedSubmits);
            }
            finally
            {
                if (native != IntPtr.Zero) SDL_DestroyGPUDevice(native);
                SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            }
        });

        private static byte[] Bytes(int count, int seed)
        {
            var data = new byte[count];
            new Random(seed).NextBytes(data);

            return data;
        }

        // A copy recorded in the drawing stands for the draw: it uses the buffer that SDL has behind the handle at that moment,
        // and runs after all uploads of the frame.
        private static void KeepsWhatEachDrawReads(SdlGpuGfxDevice device, IntPtr native)
        {
            const int Part = 48 * 64, Copies = 64;
            var buffer = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, Part * 2, true);
            var expected = new byte[Part * 2 * Copies];
            var info = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD, size = (uint)expected.Length };
            IntPtr memory = SdlNative.SDL_CreateGPUTransferBuffer(native, info);
            Assert.True(memory != IntPtr.Zero, SDL_GetError());

            for (int copy = 0; copy < Copies; copy += 2)
            {
                byte[] first = Bytes(Part, copy), second = Bytes(Part, copy + 1);
                device.Write(buffer, 0, first, GfxWrite.Discard);
                Copy(copy, Part);
                device.Write(buffer, Part, second, GfxWrite.Append);
                Copy(copy + 1, Part * 2);
                first.CopyTo(expected, copy * Part * 2);
                first.CopyTo(expected, (copy + 1) * Part * 2);
                second.CopyTo(expected, (copy + 1) * Part * 2 + Part);

                if (copy % 8 == 6) Assert.True(device.Submit(), SDL_GetError()); // eight draws a frame, the GPU behind
            }

            Assert.True(SDL_WaitForGPUIdle(native));
            var read = new ReadOnlySpan<byte>((void*)SDL_MapGPUTransferBuffer(native, memory, false), expected.Length);

            for (int copy = 0; copy < Copies; copy++)
            {
                int size = copy % 2 == 0 ? Part : Part * 2;
                Assert.True(expected.AsSpan(copy * Part * 2, size).SequenceEqual(read.Slice(copy * Part * 2, size)), $"draw {copy}");
            }

            SDL_UnmapGPUTransferBuffer(native, memory);
            SDL_ReleaseGPUTransferBuffer(native, memory);

            void Copy(int number, int size)
            {
                IntPtr pass = SDL_BeginGPUCopyPass(device.Commands());
                var from = new SDL_GPUBufferRegion { buffer = buffer.Handle, size = (uint)size };
                var to = new SDL_GPUTransferBufferLocation { transfer_buffer = memory, offset = (uint)(number * Part * 2) };
                SDL_DownloadFromGPUBuffer(pass, ref from, ref to);
                SDL_EndGPUCopyPass(pass);
            }
        }

        private static void ReadsBackWhatWasWritten(SdlGpuGfxDevice device, IntPtr native)
        {
            // odd sizes: no row fits Direct3D 12's rules by itself
            var target = (SdlGpuTarget)device.CreateTarget(101, 57, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            Assert.True(target != null, device.TargetError);
            byte[] all = Bytes(101 * 57 * 4, 1), part = Bytes(33 * 21 * 4, 2);
            var place = new Rectangle(5, 7, 33, 21);
            device.Update(target, target.Bounds, all);
            device.Update(target, place, part);

            for (int y = 0; y < place.Height; y++) part.AsSpan(y * 33 * 4, 33 * 4).CopyTo(all.AsSpan(((place.Y + y) * 101 + place.X) * 4));

            Assert.Equal(all, Read(device, target, target.Bounds));
            Assert.Equal(part, Read(device, target, place));

            // more than the ring holds
            var big = device.CreateTarget(2048, 1500, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            byte[] data = Bytes(2048 * 1500 * 4, 3);
            device.Update(big, big.Bounds, data);
            Assert.True(data.AsSpan().SequenceEqual(Read(device, big, big.Bounds)));

            // the pass goes on where it was: the clear is not done again
            var colour = new SDL_GPUColorTargetInfo
            {
                texture = target.Handle, clear_color = new SDL_FColor { r = 1, a = 1 }, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
            };
            device.SetPass(target, colour, default);
            Assert.NotEqual(IntPtr.Zero, device.Pass());
            byte[] red = Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 101 * 57).SelectMany(p => p).ToArray();
            Assert.Equal(red, Read(device, target, target.Bounds));
            device.Update(target, place, part);
            Assert.NotEqual(IntPtr.Zero, device.Pass());
            Assert.Equal(part, Read(device, target, place));

            // the back buffer, and every other format
            byte[] back = new byte[64 * 32 * 4];
            device.ReadPixels(null, new Rectangle(0, 0, 64, 32), back);

            foreach (GfxFormat format in new[] { GfxFormat.Bgr565, GfxFormat.Bgra5551, GfxFormat.R32F })
            {
                if (device.Supports(format, false)) device.CreateTexture(33, 9, format).Dispose();
            }

            Assert.NotNull(device.CreateTarget(16, 16, GfxFormat.R32F, GfxDepthBuffer.Depth, true));
        }

        private static byte[] Read(SdlGpuGfxDevice device, GfxTarget target, in Rectangle rect)
        {
            var into = new byte[rect.Width * rect.Height * 4];
            Assert.True(device.ReadPixels(target, rect, into));

            return into;
        }

        private static void AllocatesNothing(SdlGpuGfxDevice device, IntPtr native)
        {
            var vertices = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, 4800, true);
            var indices = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.Indices16, 120, true);
            GfxTexture texture = device.CreateTexture(64, 64, GfxFormat.Rgba8);
            var target = (SdlGpuTarget)device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            var data = new byte[64 * 64 * 4];

            AllocationAssert.Zero(() =>
            {
                device.SetPass(target, new SDL_GPUColorTargetInfo { texture = target.Handle, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE }, default);
                device.Pass();

                for (int i = 0; i < 10; i++)
                {
                    device.Write(vertices, 0, data.AsSpan(0, 480), GfxWrite.Discard);
                    device.Write(vertices, 480, data.AsSpan(0, 480), GfxWrite.Append);
                    device.Write(indices, 0, data.AsSpan(0, 120), GfxWrite.Discard);
                    device.Update(texture, texture.Bounds, data);
                    device.BindVertices(0, vertices);
                    device.BindIndices(indices);
                }

                device.Submit();
            }, operationsPerBatch: 20);
        }
    }
}
