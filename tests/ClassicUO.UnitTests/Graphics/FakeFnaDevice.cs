// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// FNA without a device: writes down the calls the backend makes. A change of target does what FNA's does
    /// (GraphicsDevice.SetRenderTargets): nothing for the bound target, else viewport and scissor reset and a clear if the new
    /// target discards. What FNA does on its own is written in brackets.
    /// </summary>
    internal sealed class FakeFnaDevice : IFnaDevice
    {
        public readonly List<string> Calls = new();
        public bool Record = true;

        public event Action Reset;

        public bool BackBufferPreserves { get; set; }
        public SurfaceFormat BackBufferFormat { get; set; } = SurfaceFormat.Color;
        public int BackBufferSampleCount { get; set; }
        public Rectangle BackBufferBounds { get; set; } = new(0, 0, 800, 600);
        public RenderTarget2D Target { get; private set; }
        public Viewport Viewport { get; private set; } = new(0, 0, 800, 600);
        public Rectangle Scissor { get; private set; } = new(0, 0, 800, 600);

        // what a draw would use
        public BlendState Blend;
        public DepthStencilState DepthStencil;
        public RasterizerState Rasterizer;
        public readonly Texture[] Textures = new Texture[16];
        public readonly SamplerState[] Samplers = new SamplerState[16];
        public IndexBuffer Indices;
        public VertexBufferBinding[] Streams = Array.Empty<VertexBufferBinding>();

#if CUO_DEVTOOLS
        BlendState IFnaDevice.HeldBlend => Blend;
        DepthStencilState IFnaDevice.HeldDepthStencil => DepthStencil;
        RasterizerState IFnaDevice.HeldRasterizer => Rasterizer;
        Rectangle IFnaDevice.HeldScissor => Scissor;
        Texture IFnaDevice.HeldTexture(int slot) => Textures[slot] is { IsDisposed: true } ? null : Textures[slot]; // FNA unbinds it
        SamplerState IFnaDevice.HeldSampler(int slot) => Samplers[slot];
        IndexBuffer IFnaDevice.HeldIndices => Indices;
        int IFnaDevice.HeldStreams => Streams.Length;
        VertexBufferBinding IFnaDevice.HeldStream(int stream) => Streams[stream];
#endif

        /// <summary>The next targets cannot be made.</summary>
        public bool FailTargets;
        public string AllocationError => FailTargets ? "no memory" : null;

        /// <summary>FNA used next to the backend, without a call written down.</summary>
        public void ChangeOutside(Rectangle? viewport = null, Rectangle? scissor = null)
        {
            if (viewport is { } v) Viewport = new Viewport(v);
            if (scissor is { } s) Scissor = s;
        }

        private readonly VertexBufferBinding[] _one = new VertexBufferBinding[1];

        public string[] Take()
        {
            string[] calls = Calls.ToArray();
            Calls.Clear();

            return calls;
        }

        public void RaiseReset() => Reset?.Invoke();

        private void Add(string call)
        {
            if (Record) Calls.Add(call);
        }

        // the text is only made while recording, so an allocation test sees the backend alone
        private void Add([InterpolatedStringHandlerArgument("")] ref Line line)
        {
            if (Record) Calls.Add(line.Text.ToStringAndClear());
        }

        [InterpolatedStringHandler]
        private ref struct Line
        {
            public DefaultInterpolatedStringHandler Text;

            public Line(int literalLength, int formattedCount, FakeFnaDevice device, out bool record)
            {
                record = device.Record;
                Text = record ? new DefaultInterpolatedStringHandler(literalLength, formattedCount, CultureInfo.InvariantCulture) : default;
            }

            public void AppendLiteral(string s) => Text.AppendLiteral(s);
            public void AppendFormatted<T>(T value) => Text.AppendFormatted(value);
        }

        private static string R(in Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

        public Texture2D CreateTexture(int width, int height, SurfaceFormat format)
        {
            Add($"new texture {width}x{height} {format}");
            var texture = Fake<Texture2D>();
            Size(texture, width, height, format);

            return texture;
        }

        public RenderTarget2D CreateTarget(int width, int height, SurfaceFormat format, DepthFormat depth, int samples, RenderTargetUsage usage)
        {
            Add($"new target {width}x{height} {format} {depth} {samples} {usage}");

            if (FailTargets)
            {
                return null;
            }

            var target = Fake<RenderTarget2D>();
            Size(target, width, height, format);
            Put(target, typeof(RenderTarget2D), "DepthStencilFormat", depth);
            Put(target, typeof(RenderTarget2D), "MultiSampleCount", samples);
            Put(target, typeof(RenderTarget2D), "RenderTargetUsage", usage);

            return target;
        }

        public VertexBuffer CreateVertexBuffer(VertexDeclaration declaration, int vertices, bool dynamic)
        {
            Add($"new vertices {vertices}x{declaration.VertexStride} {(dynamic ? "dynamic" : "static")}");

            VertexBuffer buffer = dynamic ? Fake<DynamicVertexBuffer>() : Fake<VertexBuffer>();
            Put(buffer, typeof(VertexBuffer), "VertexCount", vertices);

            return buffer;
        }

        public IndexBuffer CreateIndexBuffer(int indices, bool dynamic)
        {
            Add($"new indices {indices} {(dynamic ? "dynamic" : "static")}");

            return dynamic ? Fake<DynamicIndexBuffer>() : Fake<IndexBuffer>();
        }

        public void WriteTexture(Texture2D texture, in Rectangle rect, IntPtr data, int bytes) => Add($"write texture {R(rect)} {bytes}");
        public void WriteVertices(VertexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options) => Add($"write vertices {offset}+{bytes} {options}");
        public void WriteIndices(IndexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options) => Add($"write indices {offset}+{bytes} {options}");

        public void SetTarget(RenderTarget2D target)
        {
            if (target == null) Add("target back"); else Add($"target {target.Width}x{target.Height}");

            if (target == Target)
            {
                return;
            }

            Target = target;
            Rectangle bounds = target == null ? BackBufferBounds : new Rectangle(0, 0, target.Width, target.Height);
            Viewport = new Viewport(bounds);
            Scissor = bounds;
            Add("[viewport, scissor]");

            if (!(target == null ? BackBufferPreserves : target.RenderTargetUsage != RenderTargetUsage.DiscardContents))
            {
                Add("[clear all]");
            }
        }

        public void Clear(ClearOptions parts, in Vector4 colour, float depth, int stencil) =>
            Add($"clear {parts} {colour.X},{colour.Y},{colour.Z},{colour.W} {depth} {stencil}");

        public void SetViewport(in Rectangle rect)
        {
            Add($"viewport {R(rect)}");
            Viewport = new Viewport(rect);
        }

        public void SetScissor(in Rectangle rect)
        {
            Add($"scissor {R(rect)}");
            Scissor = rect;
        }

        public void SetRasterizer(RasterizerState state)
        {
            Add(state.ScissorTestEnable ? "raster clip" : "raster open");
            Rasterizer = state;
        }

        public void SetBlend(BlendState state)
        {
            Add("blend");
            Blend = state;
        }

        public void SetDepthStencil(DepthStencilState state)
        {
            Add("depth");
            DepthStencil = state;
        }

        public void SetTexture(int slot, Texture2D texture)
        {
            Add($"texture {slot}{(texture == null ? " null" : "")}");
            Textures[slot] = texture;
        }

        public void SetSampler(int slot, SamplerState state)
        {
            Add($"sampler {slot}");
            Samplers[slot] = state;
        }

        public void SetTechnique(GfxProgram program) => Add($"technique {program}");
        public void SetUniforms(in GfxUniforms uniforms, FnaUniforms changed) => Add($"uniforms {changed}");
        public void ApplyPass() => Add("apply");
        public void SetIndices(IndexBuffer buffer)
        {
            Add("indices");
            Indices = buffer;
        }

        public void SetVertices(VertexBuffer buffer)
        {
            Add("stream");
            _one[0] = new VertexBufferBinding(buffer);
            Streams = _one;
        }

        public void SetVertices(VertexBufferBinding[] buffers)
        {
            Add($"streams {buffers[0].InstanceFrequency}@{buffers[0].VertexOffset} {buffers[1].InstanceFrequency}@{buffers[1].VertexOffset}");
            Streams = buffers;
        }

        public void Draw(int vertices, int firstIndex, int triangles) => Add($"draw {vertices} {firstIndex} {triangles}");
        public void DrawInstanced(int instances) => Add($"draw instances {instances}");
        public void ReadTarget(RenderTarget2D target, in Rectangle rect, IntPtr into, int bytes) => Add($"read {R(rect)} {bytes}");
        public bool ReadsBackBufferFromBottom { get; set; }

        /// <summary>What a read of the back buffer writes to the memory it was given; null: nothing.</summary>
        public byte[] BackBufferPixels;

        public void ReadBackBuffer(in Rectangle rect, IntPtr into, int bytes)
        {
            if (Record) Add($"read back {R(rect)} {bytes}");
            if (BackBufferPixels != null) System.Runtime.InteropServices.Marshal.Copy(BackBufferPixels, 0, into, bytes);
        }
        public void Dispose() => Add("dispose");

        /// <summary>As FNA after Dispose, without the native call (there is no device).</summary>
        public static void MarkDisposed(GraphicsResource resource) => Put(resource, typeof(GraphicsResource), "IsDisposed", true);

        public static T Fake<T>() where T : class
        {
            var o = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            GC.SuppressFinalize(o);

            return o;
        }

        private static void Size(Texture2D texture, int width, int height, SurfaceFormat format)
        {
            Put(texture, typeof(Texture2D), "Width", width);
            Put(texture, typeof(Texture2D), "Height", height);
            Put(texture, typeof(Texture), "Format", format);
        }

        private static void Put(object o, Type type, string property, object value) =>
            type.GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(o, value);
    }
}
