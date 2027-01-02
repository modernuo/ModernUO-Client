using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using MUOC.Graphics;
using Microsoft.Xna.Framework;

namespace MUOC.UnitTests.Graphics
{
    /// <summary>
    /// A <see cref="GfxDevice"/> without a GPU: writes every call down in order and keeps the state a draw would see. What
    /// it refuses is in GfxDevice, the same for the real backends (GfxContractTests runs over both). With
    /// <see cref="Record"/> off it allocates nothing per call.
    /// </summary>
    internal sealed class RecordingGfxDevice : GfxDevice
    {
        public readonly List<string> Calls = new();
        public readonly Dictionary<object, string> Names = new(ReferenceEqualityComparer.Instance);
        public bool Record = true;

        /// <summary>
        /// The buffer writes and the draws alone, each draw with everything it uses, however the calls before it set that. Two
        /// callers with equal lists draw the same.
        /// </summary>
        public readonly List<string> Seen = new();
        public bool RecordSeen;
        public int MaxSize = 16384;
        public readonly HashSet<GfxFormat> NoTextures = new(), NoTargets = new() { GfxFormat.Bgr565, GfxFormat.Bgra5551 };

        /// <summary>The next targets cannot be made, as when memory runs out.</summary>
        public bool FailTargets;

        /// <summary>So many targets can still be made; negative: any number.</summary>
        public int TargetsLeft = -1;
        public GfxTarget LastTarget;

        /// <summary>That of the targets like the back buffer that are made next.</summary>
        public int BackBufferSampleCount;
        public Rectangle BackBuffer = new(0, 0, 800, 600);

        /// <summary>What a read of the whole back buffer gives; null: zeros.</summary>
        public byte[] BackBufferPixels;
        public int Disposals;
        public Action OnDispose;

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

        public RecordingGfxDevice(bool instancing = true) : base(instancing)
        {
        }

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

        public List<string> TakeSeen()
        {
            var seen = new List<string>(Seen);
            Seen.Clear();

            return seen;
        }

        private void See(string draw)
        {
            string textures = $"{N(Textures[0])},{Samplers[0]}";

            if (Program == GfxProgram.LandClip)
            {
                textures += $" land:{N(Textures[3])}";
            }

            Vector3 world = Uniforms.WorldMatrix.Translation;
            var text = new System.Text.StringBuilder(string.Create(CultureInfo.InvariantCulture, $"{draw} {Program} {Blend} {Depth}{(StencilRef == 0 ? "" : ":" + StencilRef)} {textures}"));
            if (world != Vector3.Zero) text.Append(CultureInfo.InvariantCulture, $" world:{world.X},{world.Y}");
            if (Uniforms.Brightlight != 0) text.Append(CultureInfo.InvariantCulture, $" light:{Uniforms.Brightlight}");
            if (Uniforms.CircleOfTransparencyRadius != 0) text.Append(CultureInfo.InvariantCulture, $" radius:{Uniforms.CircleOfTransparencyRadius}");
            if (Uniforms.CircleOfTransparencyCentre != Vector2.Zero) text.Append(CultureInfo.InvariantCulture, $" centre:{Uniforms.CircleOfTransparencyCentre.X},{Uniforms.CircleOfTransparencyCentre.Y}");
            if (Uniforms.GeoCam != 0) text.Append(CultureInfo.InvariantCulture, $" geo:{Uniforms.GeoCam}");
            if (Uniforms.LandCameraQ != 0) text.Append(CultureInfo.InvariantCulture, $" q:{Uniforms.LandCameraQ}");
            if (Clip == GfxClip.Rect) text.Append(" clip:" + R(Scissor));

            if (LongSeen)
            {
                // without the circle's centre, which is above: the lists recorded before it existed stay comparable
                ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<GfxUniforms>(in Uniforms));
                int centre = (int)Marshal.OffsetOf<GfxUniforms>(nameof(GfxUniforms.CircleOfTransparencyCentre));
                text.Append(" bytes:").Append(Convert.ToHexString(bytes[..centre])).Append(Convert.ToHexString(bytes[(centre + 8)..]));
            }

            Seen.Add(text.ToString());
        }

        /// <summary><see cref="Seen"/> also has the bytes of the uniforms.</summary>
        public bool LongSeen;

        /// <summary>A resource without a name gets its place in the order of use: two devices can be compared.</summary>
        public bool NameByUse;

        /// <summary>The bytes of the updates and writes too.</summary>
        public bool RecordData;

        private string N(object o)
        {
            if (o == null) return "null";
            if (Names.TryGetValue(o, out string name)) return name;

            return NameByUse ? Names[o] = Names.Count.ToString(CultureInfo.InvariantCulture) : "?";
        }

        private static string R(in Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

        private static string C(in GfxClear c) => string.Create(CultureInfo.InvariantCulture, $"{c.Colour.X},{c.Colour.Y},{c.Colour.Z},{c.Colour.W}/{c.Depth}/{c.Stencil}");

        public override int MaxTextureSize => MaxSize;

        protected override bool SupportsCore(GfxFormat format, bool target) =>
            target ? !NoTargets.Contains(format) : format != GfxFormat.BackBuffer && !NoTextures.Contains(format);

        protected internal override Rectangle BackBufferBounds => BackBuffer;
        protected override GfxFormat BackBufferFormat => GfxFormat.Rgba8;
        protected override bool IsCurrent(GfxTarget target) => target == Target;

        public override Rectangle TargetBounds => Target == null ? BackBuffer : new Rectangle(0, 0, Target.Width, Target.Height);

        public override Rectangle Viewport => _viewport;

        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            if (Record) Calls.Add($"texture:{width}x{height},{format}");

            return new Texture(width, height, format);
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            if (Record) Calls.Add($"update:{N(texture)}@{R(rect)}");
            if (RecordData) Calls.Add("data:" + Convert.ToHexString(data));
            CopyRows(texture, rect, data);
        }

        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            if (FailTargets || TargetsLeft == 0)
            {
                TargetError = "no memory";
                if (Record) Calls.Add("target failed");

                return null;
            }

            if (Record) Calls.Add($"target:{width}x{height},{format},{depth},{(preserve ? "preserve" : "lose")}");

            if (TargetsLeft > 0) TargetsLeft--;

            return LastTarget = new RenderTarget(this, width, height, format == GfxFormat.BackBuffer ? GfxFormat.Rgba8 : format, depth, preserve,
                format == GfxFormat.BackBuffer ? BackBufferSampleCount : 0);
        }

        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            if (Record) Calls.Add($"buffer:{kind},{bytes},{(dynamic ? "dynamic" : "static")}");

            var buffer = new Buffer(kind, bytes, dynamic);
            _buffers.Add(buffer);

            return buffer;
        }

        private readonly List<Buffer> _buffers = new();
        public bool RefuseWrites;

        protected override bool WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            if (Record) Calls.Add($"write:{N(buffer)}@{offset}+{data.Length},{mode}");
            if (RecordData) Calls.Add("data:" + Convert.ToHexString(data));
            if (RecordSeen) Seen.Add($"write:{N(buffer)}@{offset}+{data.Length},{mode}");
            if (RefuseWrites) return false;
            data.CopyTo(((Buffer)buffer).Data.AsSpan(offset));

            return true;
        }

        protected override void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current)
        {
            if (Record) Calls.Add($"pass:{N(target)},{colour},{depthStencil}{(colour == GfxLoad.Clear || depthStencil == GfxLoad.Clear ? "," + C(clear) : "")}");
            Target = target;
            _viewport = TargetBounds;
            Clip = GfxClip.None;
        }

        protected override void ClearCore(GfxClearParts parts, in GfxClear clear)
        {
            if (Record) Calls.Add($"clear:{parts},{C(clear)}");
        }

        protected override void SetViewportCore(in Rectangle rect)
        {
            if (Record) Calls.Add("viewport:" + R(rect));
            _viewport = rect;
        }

        protected override void SetScissorCore(GfxClip clip, in Rectangle rect)
        {
            if (Record) Calls.Add(clip == GfxClip.None ? "clip:none" : "clip:" + R(rect));
            Clip = clip;
            Scissor = rect;
        }

        protected override void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known)
        {
            if (Record) Calls.Add($"pipeline:{program},{blend},{depth},{stencilRef}");
            Program = program;
            Blend = blend;
            Depth = depth;
            StencilRef = stencilRef;
        }

        protected override void SetUniformsCore(in GfxUniforms uniforms, bool known)
        {
            if (Record) Calls.Add("uniforms:" + (known ? Changed(Uniforms, uniforms) : "all"));
            Uniforms = uniforms;
        }

        // by bytes, as the real backend compares
        private static string Changed(in GfxUniforms a, in GfxUniforms b)
        {
            var names = new List<string>();
            if (!Same(a.MatrixTransform, b.MatrixTransform)) names.Add(nameof(GfxUniforms.MatrixTransform));
            if (!Same(a.WorldMatrix, b.WorldMatrix)) names.Add(nameof(GfxUniforms.WorldMatrix));
            if (!Same(a.ViewportSize, b.ViewportSize)) names.Add(nameof(GfxUniforms.ViewportSize));
            if (!Same(a.Brightlight, b.Brightlight)) names.Add(nameof(GfxUniforms.Brightlight));
            if (!Same(a.CircleOfTransparencyRadius, b.CircleOfTransparencyRadius)) names.Add(nameof(GfxUniforms.CircleOfTransparencyRadius));
            if (!Same(a.CircleOfTransparencyCentre, b.CircleOfTransparencyCentre)) names.Add(nameof(GfxUniforms.CircleOfTransparencyCentre));
            if (!Same(a.GeoCam, b.GeoCam)) names.Add(nameof(GfxUniforms.GeoCam));
            if (!Same(a.LandCameraQ, b.LandCameraQ)) names.Add(nameof(GfxUniforms.LandCameraQ));

            return names.Count == 0 ? "none" : string.Join(',', names);
        }

        private static bool Same<T>(in T a, in T b) where T : unmanaged =>
            MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));

        protected override void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known)
        {
            if (Record) Calls.Add($"bind:{slot},{N(texture)},{sampler}");
            Textures[slot] = texture;
            Samplers[slot] = sampler;
        }

        protected override void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            Draws++;
            if (Record) Calls.Add($"draw:{N(vertices)}+{N(indices)}@{firstIndex}+{indexCount}");
            if (RecordSeen) See($"draw:{N(vertices)}+{N(indices)}@{firstIndex}+{indexCount}");
        }

        protected override void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count)
        {
            Draws++;
            if (Record) Calls.Add($"instances:{N(instances)}@{firstInstance}+{count}");
            if (RecordSeen) See($"instances:{N(instances)}@{firstInstance}+{count}");
        }

        protected override void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            if (Record) Calls.Add($"read:{N(target)}@{R(rect)}");
            into.Clear();

            if (target == null)
            {
                BackBufferPixels?.CopyTo(into);
            }
            else
            {
                int size = PixelSize(target.Format), row = rect.Width * size;

                for (int y = 0; y < rect.Height; y++)
                {
                    ((IPixels)target).Pixels.AsSpan(((rect.Y + y) * target.Width + rect.X) * size, row).CopyTo(into.Slice(y * row));
                }
            }
        }

        protected override void ForgetStateCore()
        {
            if (Record) Calls.Add("forget");
            Array.Clear(Textures);
        }

        /// <summary>As the FNA backend when its device was reset.</summary>
        public void RaiseReset()
        {
            Resets++;
            ForgetState();
        }

        /// <summary>As a backend that made a new device after a loss.</summary>
        public void RaiseLoss()
        {
            foreach (Buffer buffer in _buffers)
            {
                buffer.Written = false;
            }

            Losses++;
            RaiseReset();
        }

        protected override void DisposeCore()
        {
            Disposals++;
            OnDispose?.Invoke();
            if (Record) Calls.Add("dispose");
        }

        private static void CopyRows(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            byte[] pixels = ((IPixels)texture).Pixels;
            int size = PixelSize(texture.Format), row = rect.Width * size;

            for (int y = 0; y < rect.Height; y++)
            {
                data.Slice(y * row, row).CopyTo(pixels.AsSpan(((rect.Y + y) * texture.Width + rect.X) * size));
            }
        }

        private interface IPixels
        {
            byte[] Pixels { get; }
        }

        internal sealed class Texture : GfxTexture, IPixels
        {
            private bool _disposed;
            private byte[] _pixels;

            public Texture(int width, int height, GfxFormat format) : base(width, height) => Format = format;

            // made when used: many tests only need the size or the identity of a texture
            public byte[] Pixels => _pixels ??= new byte[Width * Height * PixelSize(Format)];
            public override GfxFormat Format { get; }
            protected override bool IsReleased => _disposed;
            protected override void DisposeCore() => _disposed = true;
        }

        internal sealed class RenderTarget : GfxTarget, IPixels
        {
            private bool _disposed;

            private readonly RecordingGfxDevice _device;

            public RenderTarget(RecordingGfxDevice device, int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve, int samples) : base(width, height)
            {
                _device = device;
                Format = format;
                DepthBuffer = depth;
                Preserves = preserve;
                SampleCount = samples;
                Pixels = new byte[width * height * PixelSize(format)];
            }

            public byte[] Pixels { get; }
            public override GfxFormat Format { get; }
            public override GfxDepthBuffer DepthBuffer { get; }
            public override bool Preserves { get; }
            public override int SampleCount { get; }
            protected override bool IsReleased => _disposed;
            protected override bool IsCurrentTarget => _device.Target == this;
            protected override void DisposeCore() => _disposed = true;
        }

        internal sealed class Buffer : GfxBuffer
        {
            public Buffer(GfxBufferKind kind, int bytes, bool dynamic) : base(kind, bytes, dynamic) => Data = new byte[bytes];

            public byte[] Data { get; }

            protected override void DisposeCore()
            {
            }
        }
    }
}
