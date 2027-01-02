using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using MUOC.Graphics;
using MUOC.Graphics.SdlGpu;
using MUOC.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using SDL3;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;
using static SDL3.SDL;

namespace MUOC.UnitTests.Graphics
{
    /// <summary>Skipped where SDL_GPU lacks one of these drivers.</summary>
    internal sealed class SdlGpuDriverFactAttribute : FactAttribute
    {
        private static readonly ConcurrentDictionary<string, Lazy<string>> _reasons = new();

        public SdlGpuDriverFactAttribute(params string[] drivers) => Skip = drivers.Select(driver => _reasons.GetOrAdd(driver, d => new Lazy<string>(() => Reason(d))).Value).FirstOrDefault(r => r != null);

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

            bool has = SDL_GPUSupportsShaderFormats(SdlGpuContext.Formats, driver);
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);

            return has ? null : $"no {driver} device for SDL_GPU";
        }
    }

    /// <summary>Vulkan on a window before every Direct3D 12 device in debug mode. After such a device, NVIDIA's driver ends the
    /// process with an exception (0x87D) when a Vulkan device that had a window is destroyed, with SDL's calls alone too. The
    /// likely reason: it uses DXGI for the window, and the debug mode stays on for the process.</summary>
    internal sealed class VulkanWindowFirst : ITestCaseOrderer
    {
        public IEnumerable<T> OrderTestCases<T>(IEnumerable<T> tests) where T : ITestCase =>
            tests.OrderBy(t => t.TestMethod.Method.Name is not (nameof(SdlGpuDriverTests.Vulkan_TheHost_PresentsResizesAndEnds) or nameof(SdlGpuDriverTests.Vulkan_BothWays_GiveTheSamePicture)));
    }

    /// <summary><see cref="SdlGpuGfxDevice"/> on a real device, without a window: what the driver itself makes of the uploads and
    /// the draws. In SDL's debug mode, with the validation layers if they are installed; any message of theirs fails the test.</summary>
    [Collection(nameof(GpuDeviceCollection))]
    [TestCaseOrderer("MUOC.UnitTests.Graphics." + nameof(VulkanWindowFirst), "MUOC.UnitTests")]
    [Trait("Category", "GpuDevice")]
    public sealed unsafe class SdlGpuDriverTests
    {
        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_KeepsWhatEachDrawReads() => With("vulkan", KeepsWhatEachDrawReads);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_KeepsWhatEachDrawReads() => With("direct3d12", KeepsWhatEachDrawReads);

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_SmallMeshesKeepTheirPicture() => With("vulkan", SmallMeshesKeepTheirPicture);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_SmallMeshesKeepTheirPicture() => With("direct3d12", SmallMeshesKeepTheirPicture);

        private static void SmallMeshesKeepTheirPicture(SdlGpuGfxDevice device, IntPtr native)
        {
            var a = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
            var b = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
            Assert.Equal(a.Handle, b.Handle);
            var drawers = Enumerable.Range(0, 4).Select(_ => new Drawer(device, [0xFFFFFFFFu], 1)).ToArray();
            var dedicated = Enumerable.Range(0, 4).Select(_ => new Drawer(device, [0xFFFFFFFFu], 1, 262176)).ToArray();
            var target = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            byte[] pixels = Picture(drawers);
            Assert.Equal(Picture(dedicated), pixels);
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 64; x++)
                    Assert.Equal(x % 16 < 8 && y % 8 < 4 ? new byte[] { 255, 255, 255, 255 } : new byte[4], pixels.AsSpan((y * 64 + x) * 4, 4).ToArray());

            byte[] Picture(Drawer[] meshes)
            {
                device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(Vector4.Zero));
                for (int row = 0; row < 4; row++)
                {
                    for (int column = 0; column < 4; column++)
                    {
                        meshes[column].State(64, 32, GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0, 0);
                        int x = column * 16, y = row * 8;
                        meshes[column].Quad([new(x, y), new(x + 8, y), new(x, y + 4), new(x + 8, y + 4)], 0, new(0, 0, 1));
                    }
                }
                return Read(device, target, target.Bounds);
            }
        }

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_ReadsBackWhatWasWritten() => With("vulkan", ReadsBackWhatWasWritten);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_ReadsBackWhatWasWritten() => With("direct3d12", ReadsBackWhatWasWritten);

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_AllocatesNothing_InSteadyFrames() => With("vulkan", AllocatesNothing);

        private static void With(string driver, Action<SdlGpuGfxDevice, IntPtr> test, SDL_GPUShaderFormat formats = SdlGpuContext.Formats) => GpuDevice.OnWindowThread(() =>
        {
            var context = new SdlGpuContext(driver, 64, 32, true, formats: formats);

            using (context)
            {
                test(context.Device, context.Native);
                Assert.False(context.Device.IsLost);
            }

            Assert.Empty(context.Messages);
        });

        // ---- drawing ----

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_HoldsTheContract() => HoldsTheContract("vulkan");

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_HoldsTheContract() => HoldsTheContract("direct3d12");

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_GivesTheColoursOfFna() => With("vulkan", GivesTheColoursOfFna);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_GivesTheColoursOfFna() => With("direct3d12", GivesTheColoursOfFna);

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_CounterClockwise_IsNotDrawn_OnTargetsAndBackBuffer() => With("vulkan", CounterClockwise_IsNotDrawn);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_CounterClockwise_IsNotDrawn_OnTargetsAndBackBuffer() => With("direct3d12", CounterClockwise_IsNotDrawn);

        // every contract test that takes a device, on the real one
        private static void HoldsTheContract(string driver) => With(driver, (_, native) =>
        {
            int count = 0;
            var devices = new List<SdlGpuGfxDevice>();
            GfxContractTests.RealSdlGpu = () =>
            {
                devices.Add(new SdlGpuGfxDevice(new SdlGpuApi(), native, 800, 600));

                return devices[^1];
            };

            try
            {
                foreach (MethodInfo test in typeof(GfxContractTests).GetMethods())
                {
                    object[] arguments = test.GetCustomAttribute<MemberDataAttribute>()?.MemberName == nameof(GfxContractTests.Devices) ? new object[] { "sdlgpu" } : null;

                    if (arguments != null)
                    {
                        using var tests = new GfxContractTests();
                        test.Invoke(tests, BindingFlags.DoNotWrapExceptions, null, arguments, null);
                        count++;
                    }
                }
            }
            finally
            {
                GfxContractTests.RealSdlGpu = null;
                devices.ForEach(d => d.Dispose());
            }

            Assert.True(count > 15, $"only {count} tests found");
        });

        // 1/255 is another driver's rounding; a wrong look-up in the hue tables is at least 8
        private static void GivesTheColoursOfFna(SdlGpuGfxDevice device, IntPtr native)
        {
            string[] expected = EsDeviceTests.Expected(), got = HueTable.Lines(device).ToArray();
            Assert.Equal(expected.Length, got.Length);

            for (int i = 0; i < got.Length; i++)
            {
                int at = expected[i].LastIndexOf(' ') + 1;
                Assert.Equal(expected[i].Substring(0, at), got[i].Substring(0, at));
                AssertClose(Convert.FromHexString(expected[i].AsSpan(at)), Convert.FromHexString(got[i].AsSpan(at)), expected[i].Substring(0, at));
            }
        }

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_DrawsTheGradientCircle_AtEveryPixel() => With("vulkan", (device, _) => HueTable.AssertGradient(device));

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_DrawsAFaintFloorInTheFullCircle_AtEveryPixel() => With("vulkan", (device, _) => HueTable.AssertFullFloor(device));

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_DrawsTheGradientCircle_AtEveryPixel() => With("direct3d12", (device, _) => HueTable.AssertGradient(device));

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_DrawsAFaintFloorInTheFullCircle_AtEveryPixel() => With("direct3d12", (device, _) => HueTable.AssertFullFloor(device));

        private static void AssertClose(byte[] expected, byte[] got, string what)
        {
            for (int x = 0; x < expected.Length; x++)
            {
                Assert.True(Math.Abs(expected[x] - got[x]) <= 1, $"{what} pixel {x / 4}, channel {x % 4}: {got[x]}, not {expected[x]}");
            }
        }

        private sealed class Drawer
        {
            private static readonly ushort[] _indices = { 0, 1, 2, 1, 3, 2 };
            private readonly GfxDevice _device;
            private readonly GfxBuffer _vertices, _order, _instances;
            private readonly GfxTexture _art, _hues, _lights;
            private readonly float[] _quad = new float[48];

            public Drawer(GfxDevice device, uint[] art, int size, int vertexBytes = 192)
            {
                _device = device;
                _vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, vertexBytes, true);
                _order = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
                device.Write(_order, 0, MemoryMarshal.AsBytes<ushort>(_indices), GfxWrite.Discard);
                _instances = device.CreateBuffer(GfxBufferKind.SpriteInstances, 88, true);
                _art = Texture(size, size, art);
                _hues = Texture(512, 1024, Enumerable.Range(0, 512 * 1024).Select(i => 0xFF000000u | (uint)i * 2654435761u >> 8).ToArray());
                _lights = Texture(32, 63, Enumerable.Range(0, 32 * 63).Select(i => 0xFF000000u | (uint)i * 2654435761u >> 8).ToArray());
            }

            private GfxTexture Texture(int width, int height, uint[] texels)
            {
                GfxTexture texture = _device.CreateTexture(width, height, GfxFormat.Rgba8);
                _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes<uint>(texels));

                return texture;
            }

            public void State(int width, int height, GfxProgram program, GfxBlend blend, GfxDepth depth, int stencil, float radius)
            {
                _device.SetPipeline(program, blend, depth, stencil);
                _device.SetUniforms(new GfxUniforms
                {
                    MatrixTransform = Matrix.CreateOrthographicOffCenter(0, width, height, 0, 0, -1), WorldMatrix = Matrix.Identity, ViewportSize = new Vector2(width, height),
                    Brightlight = 1.2f, CircleOfTransparencyRadius = radius
                });
                _device.Bind(0, _art, GfxSampler.PointClamp);
                _device.Bind(1, _hues, GfxSampler.PointClamp);
                _device.Bind(2, _lights, GfxSampler.PointClamp);
                _device.Bind(3, null, GfxSampler.PointClamp);
            }

            public void Quad(Vector2[] corners, float z, Vector3 hue)
            {
                for (int i = 0; i < 4; i++)
                {
                    new[] { corners[i].X, corners[i].Y, z, 0, 0.6f, 0.8f, i & 1, i >> 1, 0, hue.X, hue.Y, hue.Z }.CopyTo(_quad, i * 12);
                }

                _device.Write(_vertices, 0, MemoryMarshal.AsBytes<float>(_quad), GfxWrite.Discard);
                _device.DrawIndexed(_vertices, _order, 0, 6);
            }

            // the second of two, so that the first instance counts
            public void Instance(Rectangle place, float z, Vector3 hue)
            {
                var data = new float[22];
                new[] { 0, 0, 1, 1, place.X, place.Y, place.Width, place.Height, z, hue.Z, BitConverter.UInt32BitsToSingle((uint)hue.X | (uint)hue.Y << 16) }.CopyTo(data, 11);
                _device.Write(_instances, 0, MemoryMarshal.AsBytes<float>(data), GfxWrite.Discard);
                _device.DrawInstanced(_instances, 1, 1);
            }
        }

        private static void CounterClockwise_IsNotDrawn(SdlGpuGfxDevice device, IntPtr native)
        {
            var draw = new Drawer(device, new[] { 0xFFFFFFFFu }, 1);
            GfxTarget target = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);

            foreach (GfxTarget on in new[] { target, null })
            {
                device.BeginPass(on, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 0, 1)));
                draw.State(64, 32, GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0, 0);
                draw.Quad(new Vector2[] { new(4, 4), new(12, 4), new(4, 12), new(12, 12) }, 0, new Vector3(0, 0, 1)); // clockwise
                draw.Quad(new Vector2[] { new(28, 4), new(20, 4), new(28, 12), new(20, 12) }, 0, new Vector3(0, 0, 1)); // mirrored
                draw.State(64, 32, GfxProgram.HueInstanced, GfxBlend.Opaque, GfxDepth.Off, 0, 0);
                draw.Instance(new Rectangle(36, 4, 8, 8), 0, new Vector3(0, 0, 1));
                byte[] pixels = Read(device, on, new Rectangle(0, 0, 64, 32));
                Assert.Equal(new[] { 255, 0, 255, 0 }, new[] { (8, 8), (24, 8), (40, 8), (8, 23) }.Select(p => (int)pixels[(p.Item2 * 64 + p.Item1) * 4]));
            }
        }

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_SteadyFrames_AllocateNothing() => With("vulkan", SteadyFrames_AllocateNothing);

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_SteadyFrames_AllocateNothing() => With("direct3d12", SteadyFrames_AllocateNothing);

        private static void SteadyFrames_AllocateNothing(SdlGpuGfxDevice device, IntPtr native)
        {
            GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true), instances = device.CreateBuffer(GfxBufferKind.SpriteInstances, 88, true);
            GfxBuffer indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            device.Write(indices, 0, MemoryMarshal.AsBytes<ushort>(new ushort[] { 0, 1, 2, 1, 3, 2 }), GfxWrite.Discard);
            GfxTexture art = device.CreateTexture(4, 4, GfxFormat.Rgba8);
            var data = new byte[192];

            void Frame(int number)
            {
                device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));

                for (int i = 0; i < 8; i++)
                {
                    device.Write(vertices, 0, data, GfxWrite.Discard);
                    device.Write(instances, 0, data.AsSpan(0, 88), GfxWrite.Discard);
                    device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32), Brightlight = number + i });
                    for (int slot = 0; slot < 3; slot++) device.Bind(slot, i % 2 == 0 ? art : null, GfxSampler.PointClamp);
                    device.SetPipeline(GfxProgram.Hue, (GfxBlend)(i % 2), GfxDepth.ReadWrite, 0);
                    device.DrawIndexed(vertices, indices, 0, 6);
                    device.SetPipeline(GfxProgram.HueInstanced, (GfxBlend)(i % 2), GfxDepth.Read, 0);
                    device.DrawInstanced(instances, 0, 2);
                }

                Assert.True(device.Submit());
            }

            for (int i = 0; i < 50; i++) Frame(i);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++) Frame(i);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // random draws of every program form, blend, depth and stencil mode, clip and viewport, on a target and the back buffer
        private static byte[][] Scenes(SdlGpuGfxDevice device)
        {
            var random = new Random(11);
            var art = new uint[256];
            for (int i = 0; i < art.Length; i++) art[i] = random.Next(5) == 0 ? 0 : (random.Next(2) == 0 ? (uint)random.Next(256) * 0x010101u : (uint)random.Next(1 << 24)) | 0xFF000000u;
            var draw = new Drawer(device, art, 16);
            GfxTarget target = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);

            return Enumerable.Range(0, 60).Select(scene =>
            {
                GfxTarget on = scene % 2 == 0 ? target : null;
                device.BeginPass(on, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0.3f, 0.2f, 0.1f, 1f)));

                for (int i = 0; i < 40; i++)
                {
                    bool instance = random.Next(2) == 0;
                    int width = random.Next(33, 65), height = random.Next(17, 33);
                    device.SetViewport(new Rectangle(random.Next(65 - width), random.Next(33 - height), width, height));
                    device.SetScissor((GfxClip)random.Next(2), new Rectangle(random.Next(20), random.Next(10), random.Next(10, 90), random.Next(10, 60)));
                    draw.State(width, height, instance ? GfxProgram.HueInstanced : GfxProgram.Hue, (GfxBlend)random.Next(13), (GfxDepth)random.Next(5), random.Next(1, 3), random.Next(30));
                    if (random.Next(20) == 0) device.Clear((GfxClearParts)random.Next(2, 8), new GfxClear(new Vector4(0.5f), 0.7f, 1));
                    var place = new Rectangle(random.Next(-5, 50), random.Next(-5, 25), random.Next(4, 30), random.Next(4, 30));
                    var hue = new Vector3(random.Next(1, 60), random.Next(12), random.Next(1, 9) / 4f);
                    float z = random.Next(100) / 100f;

                    if (instance)
                    {
                        draw.Instance(place, z, hue);
                    }
                    else
                    {
                        float Skew() => random.Next(-8, 9);
                        draw.Quad(new Vector2[] { new(place.X + Skew(), place.Y), new(place.Right, place.Y + Skew()), new(place.X, place.Bottom + Skew()), new(place.Right + Skew(), place.Bottom) }, z, hue);
                    }
                }

                return Read(device, on, new Rectangle(0, 0, 64, 32));
            }).ToArray();
        }

        /// <summary>A picture on the back buffer, of draws in every blend mode and depth mode.</summary>
        internal static void Scene(SdlGpuGfxDevice device)
        {
            var random = new Random(23);
            var art = new uint[256];
            for (int i = 0; i < art.Length; i++) art[i] = (uint)random.Next(1 << 24) | 0xFF000000u;
            var draw = new Drawer(device, art, 16);
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0.3f, 0.2f, 0.1f, 1f)));

            for (int i = 0; i < 80; i++)
            {
                bool instance = i % 2 == 0;
                draw.State(64, 32, instance ? GfxProgram.HueInstanced : GfxProgram.Hue, (GfxBlend)(i % 13), (GfxDepth)(i % 5), 1, random.Next(30));
                if (i == 40) device.Clear(GfxClearParts.Depth, new GfxClear(default, 0.7f));
                var place = new Rectangle(random.Next(-5, 50), random.Next(-5, 25), random.Next(4, 30), random.Next(4, 30));
                var hue = new Vector3(random.Next(1, 60), random.Next(12), random.Next(1, 9) / 4f);

                if (instance)
                {
                    draw.Instance(place, 0.5f, hue);
                }
                else
                {
                    draw.Quad(new Vector2[] { new(place.X, place.Y), new(place.Right, place.Y), new(place.X, place.Bottom), new(place.Right, place.Bottom) }, 0.5f, hue);
                }
            }
        }

        /// <summary>The bytes of any texture, as the drawing of this frame left it; sends that.</summary>
        internal static byte[] ReadRaw(SdlGpuGfxDevice device, IntPtr native, IntPtr texture, int width, int height)
        {
            var info = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD, size = (uint)(width * height * 4) };
            IntPtr memory = SdlNative.SDL_CreateGPUTransferBuffer(native, info);
            device.EndPass();
            IntPtr copy = SDL_BeginGPUCopyPass(device.Commands());
            var from = new SDL_GPUTextureRegion { texture = texture, w = (uint)width, h = (uint)height, d = 1 };
            var to = new SDL_GPUTextureTransferInfo { transfer_buffer = memory };
            SDL_DownloadFromGPUTexture(copy, ref from, ref to);
            SDL_EndGPUCopyPass(copy);
            Assert.True(device.Submit(), SDL_GetError());
            Assert.True(SDL_WaitForGPUIdle(native));
            byte[] pixels = new ReadOnlySpan<byte>((void*)SDL_MapGPUTransferBuffer(native, memory, false), width * height * 4).ToArray();
            SDL_UnmapGPUTransferBuffer(native, memory);
            SDL_ReleaseGPUTransferBuffer(native, memory);

            return pixels;
        }

        // what a chip without shader model 6 gets
        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_WithDxbcAlone_DrawsTheSame()
        {
            byte[][] dxil = null, dxbc = null;
            With("direct3d12", (device, _) => dxil = Scenes(device));
            With("direct3d12", (device, native) =>
            {
                GivesTheColoursOfFna(device, native);
                dxbc = Scenes(device);
            }, SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC);
            for (int i = 0; i < dxil.Length; i++) AssertClose(dxil[i], dxbc[i], $"scene {i}");
        }

        // ---- the host, on a hidden window ----

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_TheHost_PresentsResizesAndEnds()
        {
            TheHost_PresentsResizesAndEnds("vulkan", true);
            TheHost_PresentsResizesAndEnds("vulkan", false);
        }

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_TheHost_PresentsResizesAndEnds()
        {
            TheHost_PresentsResizesAndEnds("direct3d12", true);
            TheHost_PresentsResizesAndEnds("direct3d12", false);
        }

        // SDL's Vulkan driver gives no texture of a hidden window, so there this is the way of a minimised one; Direct3D 12 does
        // present.
        private static void TheHost_PresentsResizesAndEnds(string driver, bool copies) => GpuDevice.OnWindowThread(() =>
        {
            var context = new SdlGpuContext(driver, 64, 32, true, true, copies: copies);

            using (context)
            {
                SdlGpuHost host = context.Host;
                Assert.Equal($"SDL_GPU {driver}", host.DriverName);
                Assert.False(string.IsNullOrEmpty(host.AdapterName));
                GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.QuadVertices, 4800, true);
                var data = new byte[4800];

                void Frame()
                {
                    host.Gfx.Write(buffer, 0, data, GfxWrite.Discard);
                    host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 1, 0, 1)));
                    host.Present();
                }

                for (int i = 0; i < 5; i++) Frame();
                IntPtr texture = context.Device.AcquireWindow(out uint width, out uint height);
                Assert.Equal(driver == "direct3d12", texture != IntPtr.Zero);
                if (texture != IntPtr.Zero) Assert.Equal((64u, 32u), (width, height));
                Assert.True(context.Device.Submit());

                foreach ((bool vsync, bool mailbox) in new[] { (false, false), (true, true), (true, false) })
                {
                    host.SetMailbox(mailbox, false);
                    host.SetVSync(!vsync);
                    host.SetVSync(vsync);
                    for (int i = 0; i < 5; i++) Frame();
                }

                // the client follows the window later
                Assert.True(SDL_SetWindowSize(context.Window, 200, 120));
                Frame();
                texture = context.Device.AcquireWindow(out width, out height);
                if (texture != IntPtr.Zero) Assert.Equal((200u, 120u), (width, height));
                Assert.True(context.Device.Submit());

                for (int i = 1; i < 20; i++)
                {
                    host.Resize(200 - i, 120 - i);
                    Frame();
                }

                Assert.Equal((181, 101), (host.BackBufferWidth, host.BackBufferHeight));

                if (copies)
                {
                    byte[] pixels = Read(context.Device, null, new Rectangle(0, 0, 181, 101)); // after Present
                    Assert.All(Enumerable.Range(0, 181 * 101), i => Assert.Equal(0xFF00FF00u, BitConverter.ToUInt32(pixels, i * 4)));
                }

                AllocationAssert.Zero(() =>
                {
                    host.Gfx.Write(buffer, 0, data, GfxWrite.Discard);
                    host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero)); // other values bring messages of Direct3D 12's debug layer
                    host.Present();
                }, operationsPerBatch: 20);

                // frames that are not presented
                for (int i = 0; i < 30; i++)
                {
                    if (i < 15) host.Gfx.Write(buffer, 0, data, GfxWrite.Discard);
                    host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                    Assert.True(context.Device.Submit());
                }

                Frame();
                host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                context.Device.Pass();
                if (copies && driver == "direct3d12") Assert.NotEqual(IntPtr.Zero, context.Device.AcquireWindow(out _, out _)); // and it ends here; straight, the pass has it
                Assert.False(context.Device.IsLost);
            }

            Assert.True(context.Messages.Count == 0, string.Join("\n", context.Messages.Take(6)));
        });

        private const string NoMetal = "SDL_HINT_GPU_DRIVER metal unsupported!"; // SDL's words (SDL_gpu.c)

        // SDL would take the hint, and the variable of that name, before the argument
        [SdlGpuDriverFact("vulkan", "direct3d12")]
        public void TheHint_DoesNotChooseTheDriver() => GpuDevice.OnWindowThread(() =>
        {
            const string Hint = "SDL_GPU_DRIVER";
            string before = SDL_GetHint(Hint);
            SDL_SetHint(Hint, "vulkan");
            string set = SDL_GetHint(Hint);

            try
            {
                using (var context = new SdlGpuContext("direct3d12", 64, 32, false, true))
                {
                    Assert.Equal("direct3d12", SDL_GetGPUDeviceDriver(context.Native));
                    Assert.True(SdlGpuHost.TryProbe("direct3d12", true, out string reason), reason);
                    Assert.False(SdlGpuHost.TryProbe("metal", false, out reason));
                    Assert.Contains(NoMetal, reason);
                    Assert.Equal("", SDL_GetError());
                }

                Assert.Equal(set, SDL_GetHint(Hint));
            }
            finally
            {
                SDL_ResetHint(Hint);
                if (before != null) SDL_SetHint(Hint, before);
            }
        });

        // With the variable SDL refuses to take the old hint back, and says so in place of its reason. The variable is SDL's own
        // and is taken back here.
        [SdlGpuDriverFact("vulkan", "direct3d12")]
        public void TheVariable_DoesNotChooseTheDriver_AndSdlsReasonStays() => GpuDevice.OnWindowThread(() =>
        {
            const string Hint = "SDL_GPU_DRIVER";
            IntPtr environment = FnaNativeSettingsTests.Sdl<FnaNativeSettingsTests.GetEnvironment>("SDL_GetEnvironment")();
            var set = FnaNativeSettingsTests.Sdl<FnaNativeSettingsTests.SetVariable>("SDL_SetEnvironmentVariable");
            var unset = FnaNativeSettingsTests.Sdl<FnaNativeSettingsTests.UnsetVariable>("SDL_UnsetEnvironmentVariable");
            string before = SDL_GetHint(Hint);
            SDL_ResetHint(Hint);
            string variable = SDL_GetHint(Hint); // the user's, which is all that is left

            try
            {
                Assert.True(set(environment, Hint, "vulkan", true));

                using (var context = new SdlGpuContext("direct3d12", 64, 32, false, true))
                {
                    Assert.Equal("direct3d12", SDL_GetGPUDeviceDriver(context.Native));
                    Assert.False(SdlGpuHost.TryProbe("metal", false, out string reason));
                    Assert.Contains(NoMetal, reason);

                    using var host = new SdlGpuHost("metal", true, false, null, (_, _, _, _) => { });
                    var error = Assert.Throws<InvalidOperationException>(() => host.BindWindow(context.Window));
                    Assert.Contains(NoMetal, error.Message);
                }

                Assert.Equal("vulkan", SDL_GetHint(Hint));
            }
            finally
            {
                if (variable != null) set(environment, Hint, variable, true);
                else unset(environment, Hint);

                SDL_ResetHint(Hint);
                if (before != null && before != variable) SDL_SetHint(Hint, before);
                SDL_ClearError();
            }
        });

        [SdlGpuDriverFact("vulkan", "direct3d12")]
        public void NoScene_DiffersBetweenVulkanAndDirect3D12()
        {
            byte[][] vulkan = null, d3d12 = null;
            With("vulkan", (device, _) => vulkan = Scenes(device));
            With("direct3d12", (device, _) => d3d12 = Scenes(device));
            Assert.True(vulkan.Select(Convert.ToBase64String).Distinct().Count() > 50, "the scenes are all the same");
            for (int i = 0; i < vulkan.Length; i++) AssertClose(vulkan[i], d3d12[i], $"scene {i}");
        }

        // ---- the back buffer is the window's texture ----

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_OrdinaryFrames_ClearToTheValuesOfTheTargets() => GpuDevice.OnWindowThread(() =>
        {
            using var context = new SdlGpuContext("direct3d12", 64, 32, true, true, copies: false);
            SdlGpuGfxDevice device = context.Device;
            GfxTarget ui = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);

            for (int i = 0; i < 20; i++)
            {
                device.BeginPass(ui, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
                device.Pass();
                context.Host.Present();
            }

            Assert.Equal(0, context.ClearWarnings);

            // another colour works too, and the debug layer warns of it
            device.BeginPass(ui, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0.5f, 0.5f, 0.5f, 1)));
            var pixel = new byte[4];
            Assert.True(device.ReadPixels(ui, new Rectangle(63, 31, 1, 1), pixel));
            Assert.Equal(128, pixel[0], 1.0);
            Assert.Equal(context.Validates ? 1 : 0, context.ClearWarnings);
            Assert.Empty(context.Messages);
        });

        [SdlGpuDriverFact("vulkan")]
        public void Vulkan_BothWays_GiveTheSamePicture() => BothWays("vulkan");

        [SdlGpuDriverFact("direct3d12")]
        public void Direct3D12_BothWays_GiveTheSamePicture() => BothWays("direct3d12");

        // drawn into the window's texture, and drawn apart and copied by SDL
        private static void BothWays(string driver) => GpuDevice.OnWindowThread(() =>
        {
            foreach (SDL_GPUTextureFormat format in new[] { SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM })
            {
                byte[] straight = Picture(format, false);
                Assert.True(straight.Distinct().Count() > 20, "an empty picture");
                Assert.True(Picture(format, true).AsSpan().SequenceEqual(straight), $"{format}");
            }

            byte[] Picture(SDL_GPUTextureFormat format, bool copies)
            {
                var window = new ReadableWindowApi(format, 64, 32);
                using var context = new SdlGpuContext(driver, 64, 32, false, true, copies: copies, api: window);
                Scene(context.Device);
                Assert.Equal(copies, context.Device.WindowTexture == IntPtr.Zero); // the copy comes in the present
                context.Host.Present();
                Assert.False(context.Host.PresentFailed);
                byte[] pixels = ReadRaw(context.Device, context.Native, window.Texture, 64, 32);
                Assert.False(context.Device.IsLost);
                Assert.Empty(context.Messages);

                return pixels;
            }
        });

        // ---- uploads ----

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
                var from = new SDL_GPUBufferRegion { buffer = buffer.Handle, offset = buffer.Offset, size = (uint)size };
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
