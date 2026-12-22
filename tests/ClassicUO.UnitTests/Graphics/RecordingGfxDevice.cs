// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// A <see cref="GfxDevice"/> without a GPU: writes every call down in order, keeps the state a draw would see, and enforces
    /// the contract of the interface as the real backends do. With <see cref="Record"/> off it allocates nothing per call.
    /// </summary>
    internal sealed class RecordingGfxDevice : GfxDevice
    {
        public readonly List<string> Calls = new();
        public readonly Dictionary<object, string> Names = new(ReferenceEqualityComparer.Instance);
        public bool Record = true;
        public bool Instancing = true;
        public bool BackBufferPreserves;
        public Rectangle BackBuffer = new(0, 0, 800, 600);

        // what the next draw would use
        public GfxTarget Target;
        public GfxProgram Program;
        public GfxBlend Blend;
        public GfxDepth Depth;
        public int StencilRef;
        public GfxUniforms Uniforms;
        public GfxClip Clip;
        public Rectangle Scissor;
        public readonly GfxTexture[] Textures = new GfxTexture[TextureSlots];
        public readonly GfxSampler[] Samplers = new GfxSampler[TextureSlots];
        public int Draws;

        private Rectangle _viewport = new(0, 0, 800, 600);
        private bool _pipeline, _uniforms, _clip;
        private readonly bool[] _bound = new bool[TextureSlots];

        public T Name<T>(T resource, string name) where T : class
        {
            Names[resource] = name;

            return resource;
        }

        public List<string> Take()
        {
            var calls = new List<string>(Calls);
            Calls.Clear();

            return calls;
        }

        private string N(object o) => o == null ? "null" : Names.TryGetValue(o, out string name) ? name : "?";

        private static string R(in Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

        private static string C(in GfxClear c) => string.Create(CultureInfo.InvariantCulture, $"{c.Colour.X},{c.Colour.Y},{c.Colour.Z},{c.Colour.W}/{c.Depth}/{c.Stencil}");

        public override bool SupportsInstancing => Instancing;

        public override Rectangle TargetBounds => Target == null ? BackBuffer : new Rectangle(0, 0, Target.Width, Target.Height);

        public override Rectangle Viewport => _viewport;

        public override GfxTexture CreateTexture(int width, int height, GfxFormat format)
        {
            if (Record) Calls.Add($"texture:{width}x{height},{format}");

            return new Texture(width, height, format);
        }

        public override void Update(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            Alive(texture.IsDisposed);
            if (Record) Calls.Add($"update:{N(texture)}@{R(rect)}");
            CopyRows(texture, rect, data);
        }

        public override GfxTarget CreateTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            if (Record) Calls.Add($"target:{width}x{height},{format},{depth},{(preserve ? "preserve" : "lose")}");

            return new RenderTarget(width, height, format == GfxFormat.BackBuffer ? GfxFormat.Rgba8 : format, depth, preserve);
        }

        public override GfxBuffer CreateBuffer(GfxBufferKind kind, int bytes, bool dynamic)
        {
            if (Record) Calls.Add($"buffer:{kind},{bytes},{(dynamic ? "dynamic" : "static")}");

            return new Buffer(kind, bytes);
        }

        public override void Write(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            Alive(buffer.IsDisposed);
            if (Record) Calls.Add($"write:{N(buffer)}@{offset}+{data.Length},{mode}");
            data.CopyTo(((Buffer)buffer).Data.AsSpan(offset));
        }

        public override void BeginPass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear)
        {
            bool keeps = colour == GfxLoad.Keep || depthStencil == GfxLoad.Keep && target?.DepthBuffer != GfxDepthBuffer.None;

            if (keeps && target != Target && !(target?.Preserves ?? BackBufferPreserves))
            {
                throw new InvalidOperationException("Keep on a target that lost its contents");
            }

            if (Record) Calls.Add($"pass:{N(target)},{colour},{depthStencil}{(colour == GfxLoad.Clear || depthStencil == GfxLoad.Clear ? "," + C(clear) : "")}");
            Target = target;
            _viewport = TargetBounds;
            Clip = GfxClip.None;
            _clip = true;
        }

        public override void Clear(GfxClearParts parts, in GfxClear clear)
        {
            if (Record) Calls.Add($"clear:{parts},{C(clear)}");
        }

        public override void SetViewport(in Rectangle rect)
        {
            if (Record) Calls.Add("viewport:" + R(rect));
            _viewport = rect;
        }

        public override void SetScissor(GfxClip clip, in Rectangle rect)
        {
            if (Record) Calls.Add(clip == GfxClip.None ? "clip:none" : "clip:" + R(rect));
            Clip = clip;
            Scissor = rect;
            _clip = true;
        }

        public override void SetPipeline(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef)
        {
            if (Record) Calls.Add($"pipeline:{program},{blend},{depth},{stencilRef}");
            Program = program;
            Blend = blend;
            Depth = depth;
            StencilRef = stencilRef;
            _pipeline = true;
        }

        public override void SetUniforms(in GfxUniforms uniforms)
        {
            if (Record) Calls.Add("uniforms");
            Uniforms = uniforms;
            _uniforms = true;
        }

        public override void Bind(int slot, GfxTexture texture, GfxSampler sampler)
        {
            Alive(texture is { IsDisposed: true });
            if (Record) Calls.Add($"bind:{slot},{N(texture)},{sampler}");
            Textures[slot] = texture;
            Samplers[slot] = sampler;
            _bound[slot] = true;
        }

        public override void DrawIndexed(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            BeforeDraw(false);
            Buffers(vertices, GfxBufferKind.QuadVertices);
            Buffers(indices, GfxBufferKind.Indices16);
            if (Record) Calls.Add($"draw:{N(vertices)}+{N(indices)}@{firstIndex}+{indexCount}");
        }

        public override void DrawInstanced(GfxBuffer instances, int firstInstance, int count)
        {
            BeforeDraw(true);
            Buffers(instances, GfxBufferKind.SpriteInstances);
            if (Record) Calls.Add($"instances:{N(instances)}@{firstInstance}+{count}");
        }

        public override bool ReadPixels(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            if (Record) Calls.Add($"read:{N(target)}@{R(rect)}");

            return target is not { IsDisposed: true };
        }

        public override void ForgetState()
        {
            if (Record) Calls.Add("forget");
            _pipeline = _uniforms = _clip = false;
            Array.Clear(_bound);
            Array.Clear(Textures);
        }

        public override void Dispose()
        {
        }

        private void BeforeDraw(bool instanced)
        {
            if (!_pipeline || !_uniforms || !_clip || !_bound[0] || !_bound[1] || !_bound[2] || Program == GfxProgram.LandClip && !_bound[3])
            {
                throw new InvalidOperationException("A draw without all of its state set");
            }

            if (Program == GfxProgram.HueInstanced != instanced)
            {
                throw new InvalidOperationException("The program does not fit the draw");
            }

            Draws++;
        }

        private static void Buffers(GfxBuffer buffer, GfxBufferKind kind)
        {
            Alive(buffer.IsDisposed);

            if (buffer.Kind != kind)
            {
                throw new ArgumentException("Wrong kind of buffer");
            }
        }

        private static void Alive(bool disposed) => ObjectDisposedException.ThrowIf(disposed, typeof(GfxDevice));

        private static void CopyRows(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            byte[] pixels = ((IPixels)texture).Pixels;
            int size = PixelSize(texture.Format), row = rect.Width * size;

            for (int y = 0; y < rect.Height; y++)
            {
                data.Slice(y * row, row).CopyTo(pixels.AsSpan(((rect.Y + y) * texture.Width + rect.X) * size));
            }
        }

        private static int PixelSize(GfxFormat format) => format is GfxFormat.Bgr565 or GfxFormat.Bgra5551 ? 2 : 4;

        private interface IPixels
        {
            byte[] Pixels { get; }
        }

        internal sealed class Texture : GfxTexture, IPixels
        {
            private bool _disposed;

            public Texture(int width, int height, GfxFormat format)
            {
                Width = width;
                Height = height;
                Format = format;
                Pixels = new byte[width * height * PixelSize(format)];
            }

            public byte[] Pixels { get; }
            public override int Width { get; }
            public override int Height { get; }
            public override GfxFormat Format { get; }
            public override bool IsDisposed => _disposed;
            public override void Dispose() => _disposed = true;
        }

        internal sealed class RenderTarget : GfxTarget, IPixels
        {
            private bool _disposed;

            public RenderTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
            {
                Width = width;
                Height = height;
                Format = format;
                DepthBuffer = depth;
                Preserves = preserve;
                Pixels = new byte[width * height * PixelSize(format)];
            }

            public byte[] Pixels { get; }
            public override int Width { get; }
            public override int Height { get; }
            public override GfxFormat Format { get; }
            public override GfxDepthBuffer DepthBuffer { get; }
            public override bool Preserves { get; }
            public override int SampleCount => 0;
            public override bool IsDisposed => _disposed;
            public override void Dispose() => _disposed = true;
        }

        internal sealed class Buffer : GfxBuffer
        {
            private bool _disposed;

            public Buffer(GfxBufferKind kind, int bytes)
            {
                Kind = kind;
                Data = new byte[bytes];
            }

            public byte[] Data { get; }
            public override GfxBufferKind Kind { get; }
            public override int SizeInBytes => Data.Length;
            public override bool IsDisposed => _disposed;
            public override void Dispose() => _disposed = true;
        }
    }
}
