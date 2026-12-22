// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// The interface on FNA. It remembers the pipeline, the uniforms, the textures and the buffers it set and skips what is set
    /// already; target, viewport and scissor are not remembered, they always go to FNA. Whoever uses the GraphicsDevice next to
    /// this object must have <see cref="ForgetState"/> called before this object is used again. A reset of the device forgets by
    /// itself.
    /// </summary>
    public sealed unsafe class FnaGfxDevice : GfxDevice
    {
        private const int KnownClip = 1, KnownPipeline = 2, KnownUniforms = 4, KnownSlot0 = 8;
        private const int NeedsHue = KnownClip | KnownPipeline | KnownUniforms | KnownSlot0 | KnownSlot0 << 1 | KnownSlot0 << 2;
        private const int NeedsLandClip = NeedsHue | KnownSlot0 << 3;
        private const int None = -1;

        private readonly IFnaDevice _device;
        private readonly RasterizerState _rasterizer = FnaStates.NewRasterizer();
        private readonly FnaBuffer _corners, _cornerIndices;
        private readonly VertexBufferBinding[] _instanceStreams = new VertexBufferBinding[2];

        // a bit is set while the device is known to hold the value below it; cleared before a change, so a failed call leaves
        // the value unknown
        private int _known;
        private GfxProgram _program;
        private GfxBlend _blend;
        private GfxDepth _depth;
        private int _stencilRef;
        private GfxUniforms _uniforms;
        private readonly GfxTexture[] _textures = new GfxTexture[TextureSlots];
        private readonly GfxSampler[] _samplers = new GfxSampler[TextureSlots];

        // FNA3D's OpenGL driver binds a texture to unit 0 to create, write or read it (BindTexture in FNA3D_Driver_OpenGL.c) and
        // FNA is not told. Slot 0 is then sent again by the next Bind or draw.
        private bool _slot0Lost;

        private int _technique = None; // the effect's current technique: only this object changes it, so it is never forgotten
        private int _applied = None;   // the program whose pass is applied with the current uniforms

        private FnaBuffer _vertices, _indices, _instances;
        private int _firstInstance;

        /// <param name="effect">The compiled IsometricWorld effect.</param>
        /// <param name="supportsInstancing">FNA3D's answer (FNA3D_SupportsHardwareInstancing), which FNA does not expose.</param>
        public FnaGfxDevice(GraphicsDevice device, byte[] effect, bool supportsInstancing) : this(new FnaDevice(device, effect), supportsInstancing)
        {
        }

        internal FnaGfxDevice(IFnaDevice device, bool supportsInstancing)
        {
            _device = device;
            _device.Reset += ForgetState;
            SupportsInstancing = supportsInstancing;

            if (supportsInstancing)
            {
                ReadOnlySpan<Vector2> corners = FnaStates.Corners;
                int bytes = corners.Length * sizeof(Vector2);
                _corners = new FnaBuffer(GfxBufferKind.QuadVertices, bytes, corners.Length, false, _device.CreateVertexBuffer(FnaStates.Corner, corners.Length, false), null);
                Write(_corners, 0, MemoryMarshal.AsBytes(corners), GfxWrite.Discard);
                ReadOnlySpan<short> indices = FnaStates.CornerIndices;
                _cornerIndices = (FnaBuffer)CreateBuffer(GfxBufferKind.Indices16, indices.Length * sizeof(short), false);
                Write(_cornerIndices, 0, MemoryMarshal.AsBytes(indices), GfxWrite.Discard);
            }
        }

        public override bool SupportsInstancing { get; }

        public override Rectangle TargetBounds
        {
            get
            {
                RenderTarget2D target = _device.Target;

                return target == null ? _device.BackBufferBounds : new Rectangle(0, 0, target.Width, target.Height);
            }
        }

        public override Rectangle Viewport => _device.Viewport.Bounds;

        // ---- resources ----

        public override GfxTexture CreateTexture(int width, int height, GfxFormat format)
        {
            SurfaceFormat native = FnaStates.Format(format);
            _slot0Lost = true;

            return new FnaTexture(_device.CreateTexture(width, height, native));
        }

        public override GfxTarget CreateTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            bool likeBackBuffer = format == GfxFormat.BackBuffer;
            SurfaceFormat native = likeBackBuffer ? _device.BackBufferFormat : FnaStates.Format(format);
            DepthFormat depthFormat = depth == GfxDepthBuffer.None ? DepthFormat.None : depth == GfxDepthBuffer.Depth ? DepthFormat.Depth24 : DepthFormat.Depth24Stencil8;
            _slot0Lost = true;

            return new FnaTarget(_device.CreateTarget(width, height, native, depthFormat, likeBackBuffer ? _device.BackBufferSampleCount : 0,
                preserve ? RenderTargetUsage.PreserveContents : RenderTargetUsage.DiscardContents));
        }

        public override void Update(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            // FNA checks none of this for a pointer upload: it would read past the data or use a freed texture
            ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
            int bytes = CheckedSize(texture.Width, texture.Height, texture.Format, rect);

            if (data.Length < bytes)
            {
                throw new ArgumentException("The data is smaller than the rectangle", nameof(data));
            }

            if (bytes == 0)
            {
                return;
            }

            _slot0Lost = true;

            fixed (byte* p = data)
            {
                _device.WriteTexture(((IFnaTexture)texture).Native, rect, (IntPtr)p, bytes);
            }
        }

        public override GfxBuffer CreateBuffer(GfxBufferKind kind, int bytes, bool dynamic)
        {
            VertexDeclaration declaration = kind == GfxBufferKind.Indices16 ? null : kind == GfxBufferKind.QuadVertices ? FnaStates.QuadVertex : FnaStates.SpriteInstance;
            int size = declaration?.VertexStride ?? sizeof(short);

            if (bytes % size != 0)
            {
                throw new ArgumentException("The size is not a whole number of elements", nameof(bytes));
            }

            int count = bytes / size;

            return new FnaBuffer(kind, bytes, count, dynamic,
                declaration == null ? null : _device.CreateVertexBuffer(declaration, count, dynamic),
                declaration == null ? _device.CreateIndexBuffer(count, dynamic) : null);
        }

        public override void Write(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            var native = (FnaBuffer)buffer;
            ObjectDisposedException.ThrowIf(native.IsDisposed, native);

            if (offset < 0 || data.Length > native.SizeInBytes - offset)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            if (data.IsEmpty)
            {
                return;
            }

            // a static buffer is written as FNA's SetData does
            SetDataOptions options = !native.Dynamic ? SetDataOptions.None : mode == GfxWrite.Append ? SetDataOptions.NoOverwrite : SetDataOptions.Discard;

            fixed (byte* p = data)
            {
                if (native.Vertices != null)
                {
                    _device.WriteVertices(native.Vertices, offset, (IntPtr)p, data.Length, options);
                }
                else
                {
                    _device.WriteIndices(native.Indices, offset, (IntPtr)p, data.Length, options);
                }
            }
        }

        // ---- passes ----

        public override void BeginPass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear)
        {
            RenderTarget2D native = ((FnaTarget)target)?.Target;
            bool current = native == _device.Target;

            // FNA clears a target that does not preserve its contents when it is bound (GraphicsDevice.SetRenderTargets), but
            // does nothing when it is bound already
            if (!current && !(target?.Preserves ?? _device.BackBufferPreserves) &&
                (colour == GfxLoad.Keep || depthStencil == GfxLoad.Keep && target?.DepthBuffer != GfxDepthBuffer.None))
            {
                throw new InvalidOperationException("The target does not preserve its contents: they cannot be kept");
            }

            // before the change of target, because that is where FNA applies the raster state (GraphicsDevice.SetRenderTargets)
            SetScissor(GfxClip.None, default);
            _device.SetTarget(native);

            if (current)
            {
                Rectangle bounds = TargetBounds;
                _device.SetViewport(bounds);
                _device.SetScissor(bounds);
            }

            GfxClearParts parts = 0;

            if (colour == GfxLoad.Clear)
            {
                parts = GfxClearParts.Colour;
            }

            if (depthStencil == GfxLoad.Clear)
            {
                parts |= GfxClearParts.Depth | GfxClearParts.Stencil;
            }

            if (parts != 0)
            {
                Clear(parts, clear);
            }
        }

        public override void Clear(GfxClearParts parts, in GfxClear clear)
        {
            // the same bits; FNA drops the parts the target does not have
            _device.Clear((ClearOptions)parts, clear.Colour, clear.Depth, clear.Stencil);
        }

        public override void SetViewport(in Rectangle rect) => _device.SetViewport(rect);

        public override void SetScissor(GfxClip clip, in Rectangle rect)
        {
            _known &= ~KnownClip;

            if (clip == GfxClip.Rect)
            {
                _device.SetScissor(rect);
            }

            // FNA reads the raster state on every draw (GraphicsDevice.ApplyState), so the bound object may change
            _rasterizer.ScissorTestEnable = clip == GfxClip.Rect;
            _device.SetRasterizer(_rasterizer);
            _known |= KnownClip;
        }

        // ---- draw state ----

        public override void SetPipeline(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef)
        {
            if (!FnaStates.UsesStencil(depth))
            {
                stencilRef = 0;
            }

            bool known = (_known & KnownPipeline) != 0;
            _program = program;

            if (known && blend == _blend && depth == _depth && stencilRef == _stencilRef)
            {
                return;
            }

            _known &= ~KnownPipeline;

            if (!known || blend != _blend)
            {
                _device.SetBlend(FnaStates.Blend(blend));
                _blend = blend;
            }

            if (!known || depth != _depth || stencilRef != _stencilRef)
            {
                _device.SetDepthStencil(FnaStates.Depth(depth, stencilRef));
                _depth = depth;
                _stencilRef = stencilRef;
            }

            _known |= KnownPipeline;
        }

        public override void SetUniforms(in GfxUniforms uniforms)
        {
            bool known = (_known & KnownUniforms) != 0;

            if (known && Same(uniforms, _uniforms))
            {
                return;
            }

            FnaUniforms changed = FnaUniforms.All;

            if (known)
            {
                changed = 0;
                if (!Same(uniforms.MatrixTransform, _uniforms.MatrixTransform)) changed |= FnaUniforms.MatrixTransform;
                if (!Same(uniforms.WorldMatrix, _uniforms.WorldMatrix)) changed |= FnaUniforms.WorldMatrix;
                if (!Same(uniforms.ViewportSize, _uniforms.ViewportSize)) changed |= FnaUniforms.ViewportSize;
                if (!Same(uniforms.Brightlight, _uniforms.Brightlight)) changed |= FnaUniforms.Brightlight;
                if (!Same(uniforms.CircleOfTransparencyRadius, _uniforms.CircleOfTransparencyRadius)) changed |= FnaUniforms.CircleOfTransparencyRadius;
                if (!Same(uniforms.GeoCam, _uniforms.GeoCam)) changed |= FnaUniforms.GeoCam;
                if (!Same(uniforms.LandCameraQ, _uniforms.LandCameraQ)) changed |= FnaUniforms.LandCameraQ;
            }

            _known &= ~KnownUniforms;
            _applied = None;
            _device.SetUniforms(uniforms, changed);
            _uniforms = uniforms;
            _known |= KnownUniforms;
        }

        // by bytes: a NaN equals itself
        private static bool Same<T>(in T a, in T b) where T : unmanaged =>
            MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));

        public override void Bind(int slot, GfxTexture texture, GfxSampler sampler)
        {
            int bit = KnownSlot0 << slot;
            bool known = (_known & bit) != 0;
            bool lost = slot == 0 && _slot0Lost;
            bool sameTexture = known && texture == _textures[slot] && !lost;

            if (texture != null)
            {
                ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
            }

            if (sameTexture && sampler == _samplers[slot])
            {
                return;
            }

            _known &= ~bit;

            if (!sameTexture)
            {
                _device.SetTexture(slot, ((IFnaTexture)texture)?.Native);
                _textures[slot] = texture;

                if (lost)
                {
                    _slot0Lost = false;
                }
            }

            if (!known || sampler != _samplers[slot])
            {
                _device.SetSampler(slot, FnaStates.Sampler(sampler));
                _samplers[slot] = sampler;
            }

            _known |= bit;
        }

        // ---- draws ----

        public override void DrawIndexed(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            FnaBuffer v = Checked(vertices, GfxBufferKind.QuadVertices), i = Checked(indices, GfxBufferKind.Indices16);
            BeforeDraw(false);

            if (_vertices != v)
            {
                _instances = null;
                _device.SetVertices(v.Vertices);
                _vertices = v;
            }

            SetIndices(i);

            // The vertex count is a hint for OpenGL (glDrawRangeElements), where it must cover the indices; the other drivers
            // do not use it. The client passed the vertices of the run.
            _device.Draw(v.Count, firstIndex, indexCount / 3);
        }

        public override void DrawInstanced(GfxBuffer instances, int firstInstance, int count)
        {
            FnaBuffer n = Checked(instances, GfxBufferKind.SpriteInstances);
            BeforeDraw(true);

            if (_instances != n || _firstInstance != firstInstance)
            {
                _vertices = _instances = null;
                _instanceStreams[0] = new VertexBufferBinding(_corners.Vertices, 0, 0);
                _instanceStreams[1] = new VertexBufferBinding(n.Vertices, firstInstance, 1);
                _device.SetVertices(_instanceStreams);
                _instances = n;
                _firstInstance = firstInstance;
            }

            SetIndices(_cornerIndices);
            _device.DrawInstanced(count);
        }

        private void SetIndices(FnaBuffer indices)
        {
            if (_indices != indices)
            {
                _device.SetIndices(indices.Indices);
                _indices = indices;
            }
        }

        private void BeforeDraw(bool instanced)
        {
            int needs = _program == GfxProgram.LandClip ? NeedsLandClip : NeedsHue;

            if ((_known & needs) != needs)
            {
                ThrowNotSet(needs & ~_known);
            }

            if (_program == GfxProgram.HueInstanced != instanced)
            {
                throw new InvalidOperationException($"{_program} cannot draw this");
            }

            if (_slot0Lost)
            {
                // FNA has already unbound a texture that was disposed
                if (_textures[0] is not { IsDisposed: true })
                {
                    _device.SetTexture(0, ((IFnaTexture)_textures[0])?.Native);
                }

                _slot0Lost = false;
            }

            if (_applied != (int)_program)
            {
                if (_technique != (int)_program)
                {
                    _technique = None;
                    _device.SetTechnique(_program);
                    _technique = (int)_program;
                }

                _applied = None;
                _device.ApplyPass();
                _applied = (int)_program;
            }
        }

        private static FnaBuffer Checked(GfxBuffer buffer, GfxBufferKind kind)
        {
            var native = (FnaBuffer)buffer;
            ObjectDisposedException.ThrowIf(native.IsDisposed, native);

            if (native.Kind != kind)
            {
                throw new ArgumentException($"The draw needs {kind}, not {native.Kind}");
            }

            return native;
        }

        [DoesNotReturn]
        private static void ThrowNotSet(int missing) => throw new InvalidOperationException(
            "Not set since the device was made or forgot its state:" +
            ((missing & KnownClip) != 0 ? " clip" : "") + ((missing & KnownPipeline) != 0 ? " pipeline" : "") + ((missing & KnownUniforms) != 0 ? " uniforms" : "") +
            (missing >= KnownSlot0 ? $" textures (slot bits {missing / KnownSlot0})" : ""));

        // ---- the rest ----

        public override bool ReadPixels(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            if (target is { IsDisposed: true })
            {
                return false;
            }

            Rectangle bounds = target == null ? _device.BackBufferBounds : new Rectangle(0, 0, target.Width, target.Height);
            int bytes = CheckedSize(bounds.Width, bounds.Height, target?.Format ?? FnaStates.Format(_device.BackBufferFormat), rect);

            if (into.Length < bytes)
            {
                throw new ArgumentException("The span is smaller than the rectangle", nameof(into));
            }

            if (bytes == 0)
            {
                return true;
            }

            _slot0Lost = true;

            if (target == null)
            {
                var pixels = new byte[bytes];
                _device.ReadBackBuffer(rect, pixels);
                pixels.CopyTo(into);
            }
            else
            {
                fixed (byte* p = into)
                {
                    _device.ReadTarget(((FnaTarget)target).Target, rect, (IntPtr)p, bytes);
                }
            }

            return true;
        }

        public override void ForgetState()
        {
            _known = 0;
            _applied = None;
            _slot0Lost = false;
            _vertices = _indices = _instances = null;
            Array.Clear(_textures);
        }

        public override void Dispose()
        {
            _device.Reset -= ForgetState;
            ForgetState();
            _corners?.Dispose();
            _cornerIndices?.Dispose();
            _device.Dispose();
        }

        private static int CheckedSize(int width, int height, GfxFormat format, in Rectangle rect)
        {
            if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 || rect.Width > width - rect.X || rect.Height > height - rect.Y)
            {
                throw new ArgumentOutOfRangeException(nameof(rect), "The rectangle is not inside the texture");
            }

            return checked(rect.Width * rect.Height * (format is GfxFormat.Bgr565 or GfxFormat.Bgra5551 ? 2 : 4));
        }
    }
}
