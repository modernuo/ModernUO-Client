// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// The interface on FNA. It remembers the pipeline, the uniforms, the textures and the buffers it set and skips what is set
    /// already; target, viewport and scissor are not remembered, they always go to FNA. Whoever uses the GraphicsDevice next to
    /// this object must have <see cref="GfxDevice.ForgetState"/> called before this object is used again; a build with devtools
    /// checks that at every draw (FnaStateCheck.cs). A reset of the device forgets by itself.
    /// </summary>
    public sealed unsafe partial class FnaGfxDevice : GfxDevice
    {
        private const int None = -1;

        // While parts of the client upload textures next to this object, slot 0 goes to FNA on every draw: such an upload
        // changes OpenGL's unit 0 and nothing can see it (_slot0Lost knows only this object's own). When the last one is gone
        // (phase 1, task 7 or 8) set this to false, and the slot is sent only when it changed or was lost.
        internal bool SendSlot0AtEveryDraw = true;

        private readonly IFnaDevice _device;
        private readonly RasterizerState _rasterizer = FnaStates.NewRasterizer();
        private readonly VertexBuffer _corners;
        private readonly IndexBuffer _cornerIndices;
        private readonly VertexBufferBinding[] _instanceStreams = new VertexBufferBinding[2];

        private GfxProgram _program;
        private GfxBlend _blend;
        private GfxDepth _depth;
        private int _stencilRef;
        private GfxUniforms _uniforms;
        private readonly GfxSampler[] _samplers = new GfxSampler[TextureSlots];

        // Slot 0 has to be sent by the next draw: Bind leaves it to the draw, and FNA3D's OpenGL driver binds a texture to
        // unit 0 to create, write or read it (BindTexture in FNA3D_Driver_OpenGL.c) without FNA being told.
        private bool _slot0Lost;

        private int _technique = None; // the effect's current technique: only this object changes it, so it is never forgotten
        private int _applied = None;   // the program whose pass is applied with the current uniforms

        private FnaBuffer _vertices, _instances;
        private FnaBuffer _indices;    // null while the quad of the instances is bound
        private bool _indicesKnown;
        private int _firstInstance;

        /// <param name="effect">The compiled IsometricWorld effect.</param>
        /// <param name="supportsInstancing">FNA3D's answer (FNA3D_SupportsHardwareInstancing), which FNA does not expose.</param>
        public FnaGfxDevice(GraphicsDevice device, byte[] effect, bool supportsInstancing) : this(new FnaDevice(device, effect), supportsInstancing)
        {
        }

        internal FnaGfxDevice(IFnaDevice device, bool supportsInstancing) : base(supportsInstancing)
        {
            _device = device;
            _device.Reset += OnReset;

            if (supportsInstancing)
            {
                ReadOnlySpan<Vector2> corners = FnaStates.Corners;
                ReadOnlySpan<short> indices = FnaStates.CornerIndices;
                _corners = _device.CreateVertexBuffer(FnaStates.Corner, corners.Length, false);
                _cornerIndices = _device.CreateIndexBuffer(indices.Length, false);

                fixed (Vector2* c = corners)
                {
                    _device.WriteVertices(_corners, 0, (IntPtr)c, corners.Length * sizeof(Vector2), SetDataOptions.None);
                }

                fixed (short* i = indices)
                {
                    _device.WriteIndices(_cornerIndices, 0, (IntPtr)i, indices.Length * sizeof(short), SetDataOptions.None);
                }
            }
        }

        /// <summary>FNA3D does not tell its limit. This is that of Direct3D 11 hardware and the desktop drivers; a device with a
        /// smaller one fails when the texture is made, as it does without this object.</summary>
        public override int MaxTextureSize => 16384;

        // FNA makes a colour target instead for a format it cannot render to (Texture2D's constructor)
        public override bool Supports(GfxFormat format, bool target) =>
            target ? format is GfxFormat.Rgba8 or GfxFormat.R32F or GfxFormat.BackBuffer : format != GfxFormat.BackBuffer;

        public override Rectangle TargetBounds
        {
            get
            {
                RenderTarget2D target = _device.Target;

                return target == null ? _device.BackBufferBounds : new Rectangle(0, 0, target.Width, target.Height);
            }
        }

        public override Rectangle Viewport => _device.Viewport.Bounds;
        protected override Rectangle BackBufferBounds => _device.BackBufferBounds;
        protected override GfxFormat BackBufferFormat => FnaStates.Format(_device.BackBufferFormat);
        protected override bool BackBufferPreserves => _device.BackBufferPreserves;
        protected override bool IsCurrent(GfxTarget target) => _device.Target == ((FnaTarget)target)?.Target;

        // ---- resources ----

        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            _slot0Lost = true;

            return new FnaTexture(_device.CreateTexture(width, height, FnaStates.Format(format)));
        }

        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            bool likeBackBuffer = format == GfxFormat.BackBuffer;
            SurfaceFormat native = likeBackBuffer ? _device.BackBufferFormat : FnaStates.Format(format);
            DepthFormat depthFormat = depth == GfxDepthBuffer.None ? DepthFormat.None : depth == GfxDepthBuffer.Depth ? DepthFormat.Depth24 : DepthFormat.Depth24Stencil8;
            _slot0Lost = true;
            RenderTarget2D target = _device.CreateTarget(width, height, native, depthFormat, likeBackBuffer ? _device.BackBufferSampleCount : 0,
                preserve ? RenderTargetUsage.PreserveContents : RenderTargetUsage.DiscardContents);

            if (target == null)
            {
                TargetError = _device.AllocationError;

                return null;
            }

            return new FnaTarget(_device, target);
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            _slot0Lost = true;

            fixed (byte* p = data)
            {
                _device.WriteTexture(((IFnaTexture)texture).Native, rect, (IntPtr)p, data.Length);
            }
        }

        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            int count = bytes / GfxBuffer.ElementSize(kind);

            return kind == GfxBufferKind.Indices16
                ? new FnaBuffer(kind, bytes, dynamic, null, _device.CreateIndexBuffer(count, dynamic))
                : new FnaBuffer(kind, bytes, dynamic, _device.CreateVertexBuffer(kind == GfxBufferKind.QuadVertices ? FnaStates.QuadVertex : FnaStates.SpriteInstance, count, dynamic), null);
        }

        protected override void WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            var native = (FnaBuffer)buffer;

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

        protected override void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current)
        {
            // before the change of target, because that is where FNA applies the raster state (GraphicsDevice.SetRenderTargets)
            SetScissorCore(GfxClip.None, default);

            // FNA clears a target that does not preserve its contents when it is bound, and resets viewport and scissor; for the
            // target that is bound already it does neither
            _device.SetTarget(((FnaTarget)target)?.Target);

            if (current)
            {
                Rectangle bounds = TargetBounds;
                _device.SetViewport(bounds);
                _device.SetScissor(bounds);
            }

            NoteRegion();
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
                ClearCore(parts, clear);
            }
        }

        // the same bits; FNA drops the parts the target does not have
        protected override void ClearCore(GfxClearParts parts, in GfxClear clear) =>
            _device.Clear((ClearOptions)parts, clear.Colour, clear.Depth, clear.Stencil);

        protected override void SetViewportCore(in Rectangle rect)
        {
            _device.SetViewport(rect);
            NoteViewport();
        }

        protected override void SetScissorCore(GfxClip clip, in Rectangle rect)
        {
            bool clipped = clip == GfxClip.Rect;

            if (clipped)
            {
                _device.SetScissor(rect);
            }

            // FNA reads the raster state on every draw (GraphicsDevice.ApplyState), so the bound object may change
            _rasterizer.ScissorTestEnable = clipped;
            _device.SetRasterizer(_rasterizer);
            NoteRegion();
        }

        // ---- draw state ----

        protected override void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known)
        {
            if (!FnaStates.UsesStencil(depth))
            {
                stencilRef = 0;
            }

            _program = program;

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
        }

        protected override void SetUniformsCore(in GfxUniforms uniforms, bool known)
        {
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

            _applied = None;
            _device.SetUniforms(uniforms, changed);
            _uniforms = uniforms;
        }

        // by bytes: a NaN equals itself
        private static bool Same<T>(in T a, in T b) where T : unmanaged =>
            MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));

        protected override void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known)
        {
            if (!sameTexture)
            {
                if (slot == 0)
                {
                    _slot0Lost = true;
                }
                else
                {
                    _device.SetTexture(slot, ((IFnaTexture)texture)?.Native);
                }
            }

            if (!known || sampler != _samplers[slot])
            {
                _device.SetSampler(slot, FnaStates.Sampler(sampler));
                _samplers[slot] = sampler;
            }

            NoteSlot(slot);
        }

        // ---- draws ----

        protected override void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            FnaBuffer v = (FnaBuffer)vertices, i = (FnaBuffer)indices;
            BeforeDraw();

            if (_vertices != v)
            {
                _vertices = _instances = null;
                _device.SetVertices(v.Vertices);
                _vertices = v;
                GfxCounters.VertexBuffers++;
            }

            if (_indices != i)
            {
                _indices = null;
                _indicesKnown = false;
                _device.SetIndices(i.Indices);
                _indices = i;
                _indicesKnown = true;
            }

            CheckHeldState(false);

            // The vertex count is a hint for OpenGL (glDrawRangeElements), where it must cover the indices; the other drivers
            // do not use it. The client passed the vertices of the run.
            _device.Draw(v.Count, firstIndex, indexCount / 3);
        }

        protected override void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count)
        {
            var n = (FnaBuffer)instances;
            BeforeDraw();

            if (_instances != n || _firstInstance != firstInstance)
            {
                _vertices = _instances = null;
                _instanceStreams[0] = new VertexBufferBinding(_corners, 0, 0);
                _instanceStreams[1] = new VertexBufferBinding(n.Vertices, firstInstance, 1);
                _device.SetVertices(_instanceStreams);
                _instances = n;
                _firstInstance = firstInstance;
                GfxCounters.VertexBuffers++;
            }

            if (!_indicesKnown || _indices != null)
            {
                _indices = null;
                _indicesKnown = false;
                _device.SetIndices(_cornerIndices);
                _indicesKnown = true;
            }

            CheckHeldState(true);
            _device.DrawInstanced(count);
        }

        private void BeforeDraw()
        {
            if (SendSlot0AtEveryDraw || _slot0Lost)
            {
                // null for a texture that was disposed: FNA has unbound it, but an upload may have bound another since
                _device.SetTexture(0, ((IFnaTexture)Bound(0))?.Native);
                _slot0Lost = false;
            }

            if (_applied != (int)_program)
            {
                if (_technique != (int)_program)
                {
                    _technique = None;
                    _device.SetTechnique(_program);
                    _technique = (int)_program;
                    GfxCounters.Programs++;
                }

                _applied = None;
                _device.ApplyPass();
                _applied = (int)_program;
                GfxCounters.Applies++;
            }
        }

        // no bodies, and so no calls, in a build without devtools
        partial void CheckHeldState(bool instanced);
        partial void NoteSlot(int slot);
        partial void NoteViewport();
        partial void NoteRegion();
        partial void ForgetNotes();

        // ---- the rest ----

        protected override void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            _slot0Lost = true;

            if (target == null)
            {
                var pixels = new byte[into.Length];
                _device.ReadBackBuffer(rect, pixels);
                pixels.CopyTo(into);
            }
            else
            {
                fixed (byte* p = into)
                {
                    _device.ReadTarget(((FnaTarget)target).Target, rect, (IntPtr)p, into.Length);
                }
            }
        }

        protected override void ForgetStateCore()
        {
            _applied = None;
            _slot0Lost = true;
            ForgetNotes();
            _vertices = _indices = _instances = null;
            _indicesKnown = false;
        }

        private void OnReset()
        {
            Resets++;
            ForgetState();
        }

        public override void Dispose()
        {
            _device.Reset -= OnReset;
            ForgetState();
            _corners?.Dispose();
            _cornerIndices?.Dispose();
            _device.Dispose();
        }
    }
}
