using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MUOC.Graphics;
using MUOC.Graphics.Gles;
using Microsoft.Xna.Framework;
using Xunit;

namespace MUOC.UnitTests.Graphics
{
    /// <summary>Skipped with a reason where the driver gives no OpenGL ES 3.0 context.</summary>
    internal sealed class EsFactAttribute : FactAttribute
    {
        private static readonly Lazy<string> _reason = new(Reason);

        public EsFactAttribute() => Skip = _reason.Value;

        private static string Reason() => Reason(() => new EsContext(64, 64).Dispose());

        /// <summary>Why the tests are skipped, or null. It runs during test discovery, so it throws nothing: anything but a
        /// missing context fails the tests themselves, with its message.</summary>
        internal static string Reason(Action make)
        {
            if (DeviceFactAttribute.SkipReason is { } none)
            {
                return none;
            }

            string reason = null;
            GpuDevice.OnWindowThread(() =>
            {
                try { make(); }
                catch (EsContext.NoContextException e) { reason = e.Message; }
                catch (Exception) { }
            });

            return reason;
        }
    }

    // The backend on the driver's own OpenGL ES 3.0. The random scenes against FNA are the pixel check's, outside the repository.
    [Collection(nameof(GpuDeviceCollection)), Trait("Category", "GpuDevice")]
    public sealed class EsDeviceTests
    {
        private static void OnContext(Action<EsContext> test) => GpuDevice.OnWindowThread(() =>
        {
            using var context = new EsContext(64, 48);
            test(context);
            context.Device.CheckErrors();
            Assert.Empty(context.Errors);
        });

        internal static string[] Expected([CallerFilePath] string here = null) =>
            File.ReadAllLines(Path.Combine(Path.GetDirectoryName(here), "HueTable.expected.txt"));

        [Fact]
        public void OnlyAMissingContext_Skips_AnythingElseIsLeftToTheTest()
        {
            if (DeviceFactAttribute.SkipReason != null)
            {
                return;
            }

            Assert.Null(EsFactAttribute.Reason(() => throw new NotSupportedException("The OpenGL ES context has no glFoo")));
            Assert.Null(EsFactAttribute.Reason(() => throw new InvalidOperationException("no program linked")));
            Assert.Equal("no display", EsFactAttribute.Reason(() => throw new EsContext.NoContextException("no display")));
        }

        /// <summary>1/255 is another driver's rounding; a wrong look-up in the hue tables is at least 8.</summary>
        [EsFact]
        public void EveryHueMode_GivesTheColoursOfFna_ThroughBothVertexPrograms() => OnContext(context =>
        {
            string[] expected = Expected(), got = HueTable.Lines(context.Device).ToArray();
            Assert.Equal(expected.Length, got.Length);

            for (int i = 0; i < got.Length; i++)
            {
                int at = expected[i].LastIndexOf(' ') + 1;
                Assert.Equal(expected[i].Substring(0, at), got[i].Substring(0, at));
                byte[] a = Convert.FromHexString(expected[i].AsSpan(at)), b = Convert.FromHexString(got[i].AsSpan(at));

                for (int x = 0; x < a.Length; x++)
                {
                    Assert.True(Math.Abs(a[x] - b[x]) <= 1, $"{expected[i].Substring(0, at)}pixel {x / 4}, channel {x % 4}: {b[x]}, not {a[x]}");
                }
            }
        });

        [EsFact]
        public void TheGradientCircle_IsTheHostsFormula_AtEveryPixel() => OnContext(context => HueTable.AssertGradient(context.Device));

        [EsFact]
        public void AFloorInTheFullCircle_StaysFaint_AtEveryPixel() => OnContext(context => HueTable.AssertFullFloor(context.Device));

        [EsFact]
        public void TheHost_PresentsAndResizes_WithoutAnError() => GpuDevice.OnWindowThread(() =>
        {
            using var context = new EsContext(64, 48, vsync: true);
            GlesHost host = context.Host;
            Assert.StartsWith("OpenGL ES 3.", host.DriverName);
            Assert.Equal(host.VSyncInForce ? PresentModeKind.Vsync : PresentModeKind.Immediate, host.PresentMode);
            host.SetVSync(false);
            Assert.False(host.VSync);
            Frame(64, 48);
            SDL3.SDL.SDL_SetWindowSize(context.Window, 200, 120);
            SDL3.SDL.SDL_SyncWindow(context.Window);
            host.Resize(200, 120);
            Frame(200, 120);
            Assert.Empty(context.Errors);
            Assert.False(host.Gfx.IsLost, host.Gfx.LostReason);
            Assert.True(host.LossNotices is "OpenGL ES 3.2" || host.LossNotices.StartsWith("GL_") || host.LossNotices.StartsWith("none: "), host.LossNotices);

            void Frame(int width, int height)
            {
                context.Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 1, 1)));
                HueTable.Fill(context.Device, new Rectangle(0, 0, width, height), new Rectangle(width - 9, 2, 5, 4), 0xFF0000FF);
                var pixels = new byte[width * height * 4];
                context.Device.ReadPixels(null, new Rectangle(0, 0, width, height), pixels);
                Assert.Equal((255, 0), (pixels[(3 * width + width - 7) * 4], pixels[(3 * width + width - 7) * 4 + 2]));
                Assert.Equal((0, 255), (pixels[(10 * width + width - 7) * 4], pixels[(10 * width + width - 7) * 4 + 2]));
                host.Present();
            }
        });

        // on this PC's driver: nothing is left that FNA's window would meet
        [EsFact]
        public void TheProbe_Passes_AndLeavesNothing() => GpuDevice.OnWindowThread(() =>
        {
            Assert.True(SDL3.SDL.SDL_InitSubSystem(SDL3.SDL.SDL_InitFlags.SDL_INIT_VIDEO));

            try
            {
                int before = Windows();
                Assert.True(GlesHost.TryProbe(out string driver, out string reason), reason);
                Assert.Contains("OpenGL ES 3.", driver);
                Assert.Equal(before, Windows());
                Assert.Equal(IntPtr.Zero, SDL3.SDL.SDL_GL_GetCurrentContext());
                Assert.True(SDL3.SDL.SDL_GL_GetAttribute(SDL3.SDL.SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, out int profile));
                Assert.Equal(0, profile);
            }
            finally
            {
                SDL3.SDL.SDL_QuitSubSystem(SDL3.SDL.SDL_InitFlags.SDL_INIT_VIDEO);
            }

            static int Windows()
            {
                SDL3.SDL.SDL_free(SDL3.SDL.SDL_GetWindows(out int count));

                return count;
            }
        });

        /// <summary>Every value, in a texture of an odd width that goes up in several pieces, and after an update of a part in
        /// its middle. Five bits become eight as in Direct3D 11, v / 31, within 1/255 for a driver's rounding; a value without
        /// alpha draws nothing.</summary>
        [EsFact]
        public void Bgra5551_DrawsEveryValue_AsDirect3D11() => OnContext(context =>
        {
            const int width = 1001, height = 271;
            GfxDevice device = context.Device;
            var values = new ushort[width * height];

            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (ushort)i;
            }

            using GfxTexture texture = device.CreateTexture(width, height, GfxFormat.Bgra5551);
            device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes<ushort>(values));
            Compare(device, texture, values);

            var part = new Rectangle(333, 101, 335, 77);
            var changed = new ushort[part.Width * part.Height];

            for (int y = 0; y < part.Height; y++)
            {
                for (int x = 0; x < part.Width; x++)
                {
                    values[(part.Y + y) * width + part.X + x] = changed[y * part.Width + x] = (ushort)~(y * part.Width + x);
                }
            }

            device.Update(texture, part, MemoryMarshal.AsBytes<ushort>(changed));
            Compare(device, texture, values);
        });

        [EsFact]
        public void Bgra5551_OfSmallOddWidths_HasNoGapsBetweenRows() => OnContext(context =>
        {
            foreach (int width in new[] { 1, 3, 5, 7 })
            {
                var values = new ushort[width * 5];

                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = (ushort)(0x8000 | i * 1057);
                }

                using GfxTexture texture = context.Device.CreateTexture(width, 5, GfxFormat.Bgra5551);
                context.Device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes<ushort>(values));
                Compare(context.Device, texture, values);
            }
        });

        // draws the texture 1:1 on a target of its size and compares each pixel with its value
        private static void Compare(GfxDevice device, GfxTexture texture, ushort[] values)
        {
            int width = texture.Width, height = texture.Height;
            using GfxTarget target = device.CreateTarget(width, height, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            using GfxBuffer sprite = device.CreateBuffer(GfxBufferKind.SpriteInstances, 44, false);
            device.Write(sprite, 0, MemoryMarshal.AsBytes<float>([0, 0, 1, 1, 0, 0, width, height, 0.5f, 1, 0]), GfxWrite.Discard);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(new Vector4(0, 0, 0, 0)));
            device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.Opaque, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms
            {
                MatrixTransform = Matrix.CreateOrthographicOffCenter(0, width, height, 0, 0, -1), WorldMatrix = Matrix.Identity,
                ViewportSize = new Vector2(width, height)
            });

            for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
            {
                device.Bind(slot, slot < 3 ? texture : null, GfxSampler.PointClamp);
            }

            device.DrawInstanced(sprite, 0, 1);
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            var pixels = new byte[width * height * 4];
            device.ReadPixels(target, target.Bounds, pixels);
            int wrong = 0;
            string first = null;

            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i], alpha = v >> 15;

                for (int c = 0; c < 4; c++)
                {
                    int expected = alpha == 0 ? 0 : c == 3 ? 255 : (int)Math.Round((v >> (10 - 5 * c) & 31) * 255 / 31.0);

                    if (Math.Abs(pixels[i * 4 + c] - expected) > (c == 3 || alpha == 0 ? 0 : 1))
                    {
                        wrong++;
                        first ??= $"pixel {i % width},{i / width}, value {v:X4}, channel {c}: {pixels[i * 4 + c]}, not {expected}";
                    }
                }
            }

            Assert.True(wrong == 0, $"{wrong} channels differ; {first}");
        }

        [EsFact]
        public void TheBackBuffer_IsReadTopRowFirst_WithinTheClip() => OnContext(context =>
        {
            GfxDevice device = context.Device;
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 1, 1)));
            HueTable.Fill(device, new Rectangle(0, 0, 64, 48), new Rectangle(5, 3, 7, 4), 0xFF0000FF);
            var pixels = new byte[64 * 48 * 4];
            device.ReadPixels(null, new Rectangle(0, 0, 64, 48), pixels);

            for (int i = 0; i < 64 * 48; i++)
            {
                bool inside = new Rectangle(5, 3, 7, 4).Contains(i % 64, i / 64);
                Assert.Equal((inside ? 255 : 0, 0, inside ? 0 : 255, 255), (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]));
            }
        });
    }
}
