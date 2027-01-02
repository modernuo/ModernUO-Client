using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MUOC.Graphics;
using Microsoft.Xna.Framework;

namespace MUOC.UnitTests.Graphics
{
    /// <summary>
    /// One pixel for each hue mode, with values at the edges, through either vertex program: a row for each mode and hue, in it
    /// each colour of the art with each alpha. Then the circle of transparency on a viewport of odd sizes, pixel by pixel from its
    /// centre outwards. HueTable.expected.txt holds what FNA draws on OpenGL; the pixel check (outside
    /// the repository) makes it from this file too.
    /// </summary>
    internal static class HueTable
    {
        // 20 and more: a gump, whose darkest pixels keep hue 0
        public static readonly int[] Modes = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 21, 22 };
        // from 16384 on FNA's cut constants pick another row than exact ones would
        public static readonly int[] Hues = { 0, 1, 15, 16, 3000, 16383, 16384 };

        // Rgba8, so the red is the lowest byte: the limits at 0.02 (gumps) and 0.04 (text), one that is not grey, half alpha
        public static readonly uint[] Art =
        {
            0, 0xFF050505, 0xFF060606, 0xFF0A0A0A, 0xFF0A0B0A, 0xFF0B0B0B, 0xFF808080, 0xFFFFFFFF, 0xFF80C040, 0x80404040
        };

        // over 1: the circle of transparency, whose radius is 0 here, less 1
        public static readonly float[] Alphas = { 1f, 1.5f };

        // by the column; an instance always has the first
        private static readonly Vector3[] _normals = { new(0, 0, 1), new(0, 1, 1), new(3, -2, 9), new(0, -1, 0), new(-5, 8, 1) };

        public static int Width => Art.Length * Alphas.Length;
        public static int Height => Modes.Length * Hues.Length;

        /// <summary>The place of a texel, in steps of more than 1/255: a wrong look-up is no rounding.</summary>
        private static uint[] Table(int width, int height)
        {
            var texels = new uint[width * height];

            for (int i = 0; i < texels.Length; i++)
            {
                int x = i % width, y = i / width;
                texels[i] = 0xFF000000u | (uint)(x % 32 * 8) | (uint)(y * 24 & 255) << 8 | (uint)((x / 32 * 16 + y / 16) & 255) << 16;
            }

            return texels;
        }

        private static GfxTexture Texture(GfxDevice device, int width, int height, uint[] texels)
        {
            GfxTexture texture = device.CreateTexture(width, height, GfxFormat.Rgba8);
            device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes<uint>(texels));

            return texture;
        }

        private static GfxBuffer Buffer(GfxDevice device, GfxBufferKind kind, ReadOnlySpan<byte> data)
        {
            GfxBuffer buffer = device.CreateBuffer(kind, data.Length, false);
            device.Write(buffer, 0, data, GfxWrite.Discard);

            return buffer;
        }

        public static uint[] Draw(GfxDevice device, bool instanced)
        {
            var values = new List<float>();
            var indices = new List<ushort>();
            int count = 0;

            for (int y = 0; y < Height; y++)
            {
                int mode = Modes[y / Hues.Length], hue = Hues[y % Hues.Length];

                for (int x = 0; x < Width; x++, count++)
                {
                    int art = x % Art.Length;
                    float alpha = Alphas[x / Art.Length], size = 1f / Art.Length;

                    if (instanced)
                    {
                        values.AddRange([art * size, 0, size, 1, x, y, 1, 1, 0.5f, alpha, BitConverter.UInt32BitsToSingle((uint)(hue | mode << 16))]);

                        continue;
                    }

                    foreach (ushort corner in new[] { 0, 1, 2, 1, 3, 2 })
                    {
                        indices.Add((ushort)(count * 4 + corner));
                    }

                    Vector3 normal = _normals[x % _normals.Length];

                    for (int corner = 0; corner < 4; corner++)
                    {
                        int right = corner & 1, down = corner >> 1;
                        values.AddRange([x + right, y + down, 0.5f, normal.X, normal.Y, normal.Z, (art + right) * size, down, 0, hue, mode, alpha]);
                    }
                }
            }

            ReadOnlySpan<byte> data = MemoryMarshal.AsBytes<float>(CollectionsMarshal.AsSpan(values));
            using GfxBuffer vertices = Buffer(device, instanced ? GfxBufferKind.SpriteInstances : GfxBufferKind.QuadVertices, data);
            using GfxBuffer order = instanced ? null : Buffer(device, GfxBufferKind.Indices16, MemoryMarshal.AsBytes<ushort>(CollectionsMarshal.AsSpan(indices)));
            using GfxTexture artTexture = Texture(device, Art.Length, 1, Art), hues = Texture(device, 512, 1024, Table(512, 1024)), lights = Texture(device, 32, 63, Table(32, 63));
            using GfxTarget target = device.CreateTarget(Width, Height, GfxFormat.Rgba8, GfxDepthBuffer.None, true) ?? throw new InvalidOperationException(device.TargetError);

            // a colour that no pixel gets shows where nothing was drawn
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(new Vector4(0.2f, 0.4f, 0.6f, 0.8f)));
            device.SetPipeline(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms
            {
                MatrixTransform = Matrix.CreateOrthographicOffCenter(0, Width, Height, 0, 0, -1), WorldMatrix = Matrix.Identity,
                ViewportSize = new Vector2(Width, Height), Brightlight = 1.5f
            });
            device.Bind(0, artTexture, GfxSampler.PointClamp);
            device.Bind(1, hues, GfxSampler.PointClamp);
            device.Bind(2, lights, GfxSampler.PointClamp);
            device.Bind(3, null, GfxSampler.PointClamp);

            if (instanced)
            {
                device.DrawInstanced(vertices, 0, count);
            }
            else
            {
                device.DrawIndexed(vertices, order, 0, count * 6);
            }

            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            var pixels = new uint[Width * Height];
            device.ReadPixels(target, target.Bounds, MemoryMarshal.AsBytes<uint>(pixels));

            return pixels;
        }

        // the circle is dropped within 0.85 of its radius (17) and fades up to 1 (20)
        private const int CircleWidth = 101, CircleHeight = 77, CircleRadius = 20, CirclePixels = 25;

        /// <summary>
        /// One white sprite over a target, seen through the circle: the pixels from the centre to the right, down and along the
        /// diagonal, so at whole distances and between them.
        /// </summary>
        private static IEnumerable<string> Circle(GfxDevice device, bool instanced)
        {
            const float alpha = 2; // through the circle, then 1
            var values = new List<float>();

            if (instanced)
            {
                values.AddRange([0, 0, 1, 1, 0, 0, CircleWidth, CircleHeight, 0.5f, alpha, 0]);
            }
            else
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    int right = corner & 1, down = corner >> 1;
                    values.AddRange([right * CircleWidth, down * CircleHeight, 0.5f, 0, 0, 1, right, down, 0, 0, 0, alpha]);
                }
            }

            using GfxBuffer vertices = Buffer(device, instanced ? GfxBufferKind.SpriteInstances : GfxBufferKind.QuadVertices, MemoryMarshal.AsBytes<float>(CollectionsMarshal.AsSpan(values)));
            using GfxBuffer order = instanced ? null : Buffer(device, GfxBufferKind.Indices16, MemoryMarshal.AsBytes<ushort>([0, 1, 2, 1, 3, 2]));
            using GfxTexture white = Texture(device, 1, 1, [0xFFFFFFFF]);
            using GfxTarget target = device.CreateTarget(CircleWidth, CircleHeight, GfxFormat.Rgba8, GfxDepthBuffer.None, true) ?? throw new InvalidOperationException(device.TargetError);

            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(new Vector4(0.2f, 0.4f, 0.6f, 0.8f)));
            device.SetPipeline(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms
            {
                MatrixTransform = Matrix.CreateOrthographicOffCenter(0, CircleWidth, CircleHeight, 0, 0, -1), WorldMatrix = Matrix.Identity,
                ViewportSize = new Vector2(CircleWidth, CircleHeight), CircleOfTransparencyRadius = CircleRadius
            });

            for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
            {
                device.Bind(slot, slot < 3 ? white : null, GfxSampler.PointClamp);
            }

            if (instanced)
            {
                device.DrawInstanced(vertices, 0, 1);
            }
            else
            {
                device.DrawIndexed(vertices, order, 0, 6);
            }

            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            var pixels = new uint[CircleWidth * CircleHeight];
            device.ReadPixels(target, target.Bounds, MemoryMarshal.AsBytes<uint>(pixels));

            foreach ((string name, int right, int down) in new[] { ("right", 1, 0), ("down", 0, 1), ("diagonal", 1, 1) })
            {
                var line = new uint[CirclePixels];

                for (int i = 0; i < line.Length; i++)
                {
                    line[i] = pixels[(CircleHeight / 2 + i * down) * CircleWidth + CircleWidth / 2 + i * right];
                }

                yield return $"circle {(instanced ? "instance" : "quad")} {name} {Convert.ToHexString(MemoryMarshal.AsBytes<uint>(line))}";
            }
        }

        /// <summary>
        /// The Gradient circle: one white sprite over a cleared target through both vertex programs, every pixel's alpha against
        /// the host's formula. The centre is not the target's. 1/255 is rounding.
        /// </summary>
        public static void AssertGradient(GfxDevice device)
        {
            const int radius = 30;
            var centre = new Vector2(7.25f, -4.5f); // from the target's centre, up positive
            using GfxTexture white = Texture(device, 1, 1, [0xFFFFFFFF]);
            using GfxTarget target = device.CreateTarget(CircleWidth, CircleHeight, GfxFormat.Rgba8, GfxDepthBuffer.None, true) ?? throw new InvalidOperationException(device.TargetError);

            foreach (bool instanced in new[] { false, true })
            foreach (bool floor in new[] { false, true })
            {
                float alpha = floor ? 3 : 2; // the circle's mark, and the floor's
                var values = new List<float>();

                if (instanced)
                {
                    values.AddRange([0, 0, 1, 1, 0, 0, CircleWidth, CircleHeight, 0.5f, alpha, 0]);
                }
                else
                {
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int right = corner & 1, down = corner >> 1;
                        values.AddRange([right * CircleWidth, down * CircleHeight, 0.5f, 0, 0, 1, right, down, 0, 0, 0, alpha]);
                    }
                }

                using GfxBuffer vertices = Buffer(device, instanced ? GfxBufferKind.SpriteInstances : GfxBufferKind.QuadVertices, MemoryMarshal.AsBytes<float>(CollectionsMarshal.AsSpan(values)));
                using GfxBuffer order = instanced ? null : Buffer(device, GfxBufferKind.Indices16, MemoryMarshal.AsBytes<ushort>([0, 1, 2, 1, 3, 2]));
                device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(Vector4.Zero));
                device.SetPipeline(instanced ? GfxProgram.HueInstanced : GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
                device.SetUniforms(new GfxUniforms
                {
                    MatrixTransform = Matrix.CreateOrthographicOffCenter(0, CircleWidth, CircleHeight, 0, 0, -1), WorldMatrix = Matrix.Identity,
                    ViewportSize = new Vector2(CircleWidth, CircleHeight), CircleOfTransparencyRadius = -radius, CircleOfTransparencyCentre = centre
                });

                for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
                {
                    device.Bind(slot, slot < 3 ? white : null, GfxSampler.PointClamp);
                }

                if (instanced) device.DrawInstanced(vertices, 0, 1);
                else device.DrawIndexed(vertices, order, 0, 6);

                device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
                var pixels = new uint[CircleWidth * CircleHeight];
                device.ReadPixels(target, target.Bounds, MemoryMarshal.AsBytes<uint>(pixels));

                for (int y = 0; y < CircleHeight; y++)
                for (int x = 0; x < CircleWidth; x++)
                {
                    int expected = Uo.Render.CotGradient.Alpha(x + 0.5f, y + 0.5f, CircleWidth * 0.5f + centre.X, CircleHeight * 0.5f - centre.Y, radius, true);
                    if (floor) expected = Math.Max(expected, (int)MathF.Round(Uo.Render.CotGradient.FloorAlpha * 255));
                    int got = (int)(pixels[y * CircleWidth + x] >> 24);

                    if (Math.Abs(expected - got) > 1)
                    {
                        throw new InvalidOperationException($"gradient {(instanced ? "instance" : "quad")}{(floor ? " floor" : "")} pixel {x},{y}: {got}, not {expected}");
                    }
                }
            }
        }

        /// <summary>The Full circle over a floor: nothing is dropped inside, where every pixel has at least the floor's alpha.</summary>
        public static void AssertFullFloor(GfxDevice device)
        {
            using GfxTexture white = Texture(device, 1, 1, [0xFFFFFFFF]);
            using GfxTarget target = device.CreateTarget(CircleWidth, CircleHeight, GfxFormat.Rgba8, GfxDepthBuffer.None, true) ?? throw new InvalidOperationException(device.TargetError);
            using GfxBuffer vertices = Buffer(device, GfxBufferKind.SpriteInstances, MemoryMarshal.AsBytes<float>([0, 0, 1, 1, 0, 0, CircleWidth, CircleHeight, 0.5f, 3, 0]));
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(Vector4.Zero));
            device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.Opaque, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms
            {
                MatrixTransform = Matrix.CreateOrthographicOffCenter(0, CircleWidth, CircleHeight, 0, 0, -1), WorldMatrix = Matrix.Identity,
                ViewportSize = new Vector2(CircleWidth, CircleHeight), CircleOfTransparencyRadius = CircleRadius
            });

            for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
            {
                device.Bind(slot, slot < 3 ? white : null, GfxSampler.PointClamp);
            }

            device.DrawInstanced(vertices, 0, 1);
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            var pixels = new uint[CircleWidth * CircleHeight];
            device.ReadPixels(target, target.Bounds, MemoryMarshal.AsBytes<uint>(pixels));

            for (int y = 0; y < CircleHeight; y++)
            for (int x = 0; x < CircleWidth; x++)
            {
                float dx = x + 0.5f - CircleWidth * 0.5f, dy = y + 0.5f - CircleHeight * 0.5f;
                float ratio = MathF.Sqrt(dx * dx + dy * dy) / CircleRadius, t = MathF.Max(0, (ratio - 0.85f) / 0.15f);
                int expected = ratio >= 1 ? 255 : (int)MathF.Round(MathF.Max(t * t * t, Uo.Render.CotGradient.FloorAlpha) * 255);
                int got = (int)(pixels[y * CircleWidth + x] >> 24);

                if (Math.Abs(ratio - 1) > 0.001f && Math.Abs(expected - got) > 1)
                {
                    throw new InvalidOperationException($"full floor pixel {x},{y}: {got}, not {expected}");
                }
            }
        }

        /// <summary>One sprite of a colour (0xAABBGGRR) on the current target of this size, cut by the clip.</summary>
        public static void Fill(GfxDevice device, Rectangle target, Rectangle clip, uint colour)
        {
            using GfxTexture art = Texture(device, 1, 1, [colour]);
            using GfxBuffer sprite = Buffer(device, GfxBufferKind.SpriteInstances, MemoryMarshal.AsBytes<float>([0, 0, 1, 1, 0, 0, target.Width, target.Height, 0.5f, 1, 0]));
            device.SetScissor(GfxClip.Rect, clip);
            device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.Opaque, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms
            {
                MatrixTransform = Matrix.CreateOrthographicOffCenter(0, target.Width, target.Height, 0, 0, -1), WorldMatrix = Matrix.Identity,
                ViewportSize = new Vector2(target.Width, target.Height)
            });

            for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
            {
                device.Bind(slot, slot < 3 ? art : null, GfxSampler.PointClamp);
            }

            device.DrawInstanced(sprite, 0, 1);
        }

        /// <summary>A line for each row: the program, the mode, the hue, then the pixels as RRGGBBAA. Then the lines of the circle.</summary>
        public static IEnumerable<string> Lines(GfxDevice device)
        {
            foreach (bool instanced in new[] { false, true })
            {
                byte[] pixels = MemoryMarshal.AsBytes<uint>(Draw(device, instanced)).ToArray();

                for (int y = 0; y < Height; y++)
                {
                    yield return $"{(instanced ? "instance" : "quad")} {Modes[y / Hues.Length]} {Hues[y % Hues.Length]} {Convert.ToHexString(pixels, y * Width * 4, Width * 4)}";
                }
            }

            foreach (bool instanced in new[] { false, true })
            {
                foreach (string line in Circle(device, instanced))
                {
                    yield return line;
                }
            }
        }
    }
}
