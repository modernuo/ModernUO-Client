// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    /// <summary>
    /// What the client needs from a graphics API; one sealed implementation per backend, chosen at start. All members are for
    /// the game thread, the one that made the device; a developer build throws <see cref="InvalidOperationException"/> at a call
    /// from another one. Callers may set the same state again: a backend skips a pipeline, uniforms and textures that it already set,
    /// but may send the viewport and the clip each time.
    /// </summary>
    /// <remarks>
    /// <para>The public methods check the call and then make the backend's one (the ...Core method), so every backend, the
    /// recording one of the tests too, refuses the same calls. A backend checks nothing that is checked here.</para>
    /// <para>A draw needs the pipeline, the uniforms, the clip and the textures its program samples to have been set since the
    /// device was made or last forgot its state (<see cref="ForgetState"/>), and throws <see cref="InvalidOperationException"/>
    /// if one was not. A texture bound to two slots must have the same sampler in both: OpenGL keeps the filter in the
    /// texture.</para>
    /// <para>The origin of targets and textures is the top left corner, with y down: for the viewport, the clip, the rows of
    /// <see cref="Update"/> and those of <see cref="ReadPixels"/>. <see cref="GfxUniforms.MatrixTransform"/> makes clip space
    /// with y up and z from 0 (near) to 1 (as Direct3D). A backend whose API differs converts.</para>
    /// <para>A triangle whose corners run counter-clockwise on the screen is not drawn, on every target: the two halves of a
    /// steep land tile can fold over each other. A backend that draws its targets upside down turns the rule round for them.</para>
    /// <para>A resource may be disposed, and a texture or a dynamic buffer written (<see cref="Update"/>, <see cref="Write"/>),
    /// right after the draw that used it, within the rules of those two: the backend keeps what the GPU still needs. What a new
    /// texture, target or buffer holds before it is written or cleared is undefined.</para>
    /// <para>A pass goes on after an <see cref="Update"/> or a <see cref="ReadPixels"/> in the middle of it: the target, what
    /// was drawn and all state stay, also on a target that does not preserve its contents.</para>
    /// <para>What a device made is for that device only, and goes with it: another one refuses it with an
    /// <see cref="InvalidOperationException"/>. After <see cref="Dispose"/> every call throws, and all that was made counts as
    /// disposed; a cache that outlives the device finds out by that.</para>
    /// <para>A device that is lost for a while is not told of here, and the calls still go to it: the callers stop drawing and
    /// uploading (GpuSuspend in ClassicUO.Renderer). <see cref="IsLost"/> is about one that does not come back.</para>
    /// <para>The contents of the back buffer do not survive Present: the pass that begins on it clears or discards. The
    /// device is not told of Present: that a frame begins with a pass is not checked.</para>
    /// </remarks>
    public abstract class GfxDevice : IDisposable
    {
        /// <summary>Slots of <see cref="Bind"/>: 0 the art, 1 and 2 the hue tables, 3 the land surface.</summary>
        public const int TextureSlots = 4;

        // what is set since the last ForgetState; a bit is off while the backend changes the state below it, so a call that
        // failed leaves it not set
        private const int HasClip = 1, HasPipeline = 2, HasUniforms = 4, HasSlot0 = 8;
        private const int NeedsHue = HasClip | HasPipeline | HasUniforms | HasSlot0 | HasSlot0 << 1 | HasSlot0 << 2;
        private const int NeedsLandClip = NeedsHue | HasSlot0 << 3;

        private readonly GfxTexture[] _textures = new GfxTexture[TextureSlots];
        private int _set;
        private int _sampledTargets; // the slots that hold the current target
        private int _needs = NeedsHue;
        private GfxProgram _program;
        private GfxClip _clip;

        protected GfxDevice(bool supportsInstancing) => SupportsInstancing = supportsInstancing;

#if CUO_DEVTOOLS
        private readonly int _thread = Environment.CurrentManagedThreadId;
#endif

        /// <summary>For every function that reaches the driver, those of a backend too. Nothing in a release build.</summary>
        [Conditional("CUO_DEVTOOLS")]
        protected internal void CheckThread([CallerMemberName] string call = null)
        {
#if CUO_DEVTOOLS
            Diagnostics.GfxThreadCheck.Run(_thread, nameof(GfxDevice), call);
#endif
        }

        /// <summary>Whether <see cref="DrawInstanced"/> works. Fixed for the life of the device.</summary>
        public bool SupportsInstancing { get; }

        /// <summary>The largest width and height of a texture or a target. A smaller one can still fail for lack of memory.</summary>
        public abstract int MaxTextureSize { get; }

        /// <summary>The device or its context is gone for good, with all that was in it. The backend makes no native call any
        /// more and every call here is still allowed: draws and writes do nothing, new resources hold nothing (a target too: it
        /// is not refused), <see cref="ReadPixels"/> gives false. False on a backend that cannot tell. A backend with
        /// <see cref="GfxHost.Recreate"/> can leave this state: see <see cref="Losses"/>.</summary>
        public virtual bool IsLost => false;

        /// <summary>For the log: how the loss showed; null while <see cref="IsLost"/> is false.</summary>
        public virtual string LostReason => null;

        /// <summary>Somebody else who draws with the native device, the GPU renderer, found it lost: <see cref="IsLost"/> from now
        /// on. Nothing on a backend that cannot be told.</summary>
        public virtual void NoteLoss(string reason)
        {
        }

        /// <summary>For them, right after something of theirs could not be made: whether that failure says that the
        /// device is lost, which it then is (<see cref="IsLost"/>). Allocates nothing. False on a backend that cannot tell.</summary>
        public virtual bool LostByFailure() => false;

        /// <summary>Whether a texture, or a target, can have this format. Rgba8 always can.</summary>
        public bool Supports(GfxFormat format, bool target)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            return SupportsCore(format, target);
        }

        /// <summary>Makes ready what land_surface_clip draws with (<see cref="GfxProgram.LandSurface"/> into an R32F target with
        /// depth, then <see cref="GfxProgram.LandClip"/>). Null: it can be used; else why not. A backend that finds out only at a
        /// draw would leave out the objects. Cheap when called again.</summary>
        public string PrepareLandClip()
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            return PrepareLandClipCore();
        }

        /// <summary>The current target from (0, 0), or the back buffer.</summary>
        public abstract Rectangle TargetBounds { get; }

        public abstract Rectangle Viewport { get; }

        protected internal abstract Rectangle BackBufferBounds { get; }

        protected abstract GfxFormat BackBufferFormat { get; }

        /// <summary>Null: whether the back buffer is current.</summary>
        protected abstract bool IsCurrent(GfxTarget target);

        /// <summary>
        /// Goes up with each reset of the device. A reset keeps the textures that are no targets and the static buffers; targets
        /// and dynamic buffers may have lost their contents. An owner that keeps a copy of what it wrote to one of those compares
        /// the count with the one at its last write, and writes again when they differ. The vertices of mesh layers, the baked lights and the
        /// baked UI border do not compare it yet (FNA keeps their contents through a reset). A new device after a loss counts
        /// too, but that one has no contents at all: see <see cref="Losses"/>.
        /// </summary>
        public int Resets { get; protected set; }

        /// <summary>
        /// Goes up once with each new device after a loss (<see cref="GfxHost.Recreate"/>). This object, the textures, targets and
        /// buffers stay, with their sizes, and nothing is in them (<see cref="GfxTexture.HasContent"/>). Whoever wrote something
        /// compares the count with the one at its last write, and writes again when they differ.
        /// </summary>
        public int Losses { get; protected set; }

        /// <summary>All textures and targets that are not disposed, to find what has no content after a loss. Empty on a backend that
        /// cannot make its device again.</summary>
        public virtual IReadOnlyCollection<GfxTexture> LiveTextures => [];

        /// <summary>The same of the buffers.</summary>
        public virtual IReadOnlyCollection<GfxBuffer> LiveBuffers => [];

        /// <summary>For the backend that made its device again.</summary>
        protected static void Empty(GfxTexture texture) => texture.HasContent = false;
        protected static void Empty(GfxBuffer buffer) => buffer.Written = false;

        /// <summary>Goes up with each <see cref="ForgetState"/>. Whoever sets a state only when it changed compares the count with
        /// the one at the last time it set all, and sets all again when they differ.</summary>
        public int Forgets { get; private set; }

        // ---- resources ----

        /// <summary>There is no answer for a lack of memory, as <see cref="CreateTarget"/> has one: the client may end.</summary>
        /// <exception cref="ArgumentException">The format is not one of a texture (see <see cref="Supports"/>).</exception>
        /// <exception cref="ArgumentOutOfRangeException">The width or the height is not positive or over the device's limit.</exception>
        public GfxTexture CreateTexture(int width, int height, GfxFormat format)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            CheckSize(width, height);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(Math.Max(width, height), MaxTextureSize, nameof(width));

            if (!Supports(format, false))
            {
                throw new ArgumentException($"No textures of format {format}", nameof(format));
            }

            GfxTexture texture = CreateTextureCore(width, height, format);
            texture.Owner = this;
#if CUO_DEVTOOLS
            Recorder?.Texture(texture);
#endif

            return texture;
        }

        /// <summary><paramref name="data"/> holds the rectangle's rows without gaps; it is copied before the call returns.</summary>
        /// <remarks>
        /// The upload has no order to the draws of the same frame: some APIs do it before all of them. Do not change pixels that
        /// a draw of this frame has sampled; pixels that no draw of the frame used may be written at any time before the first
        /// draw that needs them. An update of a target that this frame also draws to may run before those draws.
        /// </remarks>
        public void Update(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            CheckThread();

            ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
            CheckOwner(texture);
            int bytes = CheckedSize(new Rectangle(0, 0, texture.Width, texture.Height), texture.Format, rect);

            if (data.Length < bytes)
            {
                throw new ArgumentException("The data is smaller than the rectangle", nameof(data));
            }

            if (bytes != 0)
            {
                UpdateCore(texture, rect, data.Slice(0, bytes));
                texture.HasContent = true;
#if CUO_DEVTOOLS
                Recorder?.Update(texture, rect, data.Slice(0, bytes));
#endif
            }
        }

        /// <returns>
        /// Null when the device cannot make it: the size or the format is not supported, or there is no memory for all of its
        /// parts. Nothing is left behind and the current target is unchanged, so the caller can go on with what it has. A target
        /// that is returned is complete and has the format asked for.
        /// </returns>
        public GfxTarget CreateTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            CheckSize(width, height);
            TargetError = null;

            if (Math.Max(width, height) > MaxTextureSize || !Supports(format, true))
            {
                TargetError = $"no targets of {width}x{height} {format}";

                return null;
            }

            GfxTarget target = CreateTargetCore(width, height, format, depth, preserve);

            if (target != null)
            {
                target.Owner = this;
            }

#if CUO_DEVTOOLS
            Recorder?.Target(target, format);
#endif

            return target;
        }

        /// <summary>For the log: why the last <see cref="CreateTarget"/> gave null; null if it did not.</summary>
        public string TargetError { get; protected set; }

        /// <param name="dynamic">Written while draws are in flight. Otherwise it is written with one call, before the first draw
        /// that uses it.</param>
        public GfxBuffer CreateBuffer(GfxBufferKind kind, int bytes, bool dynamic)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (bytes <= 0 || bytes % GfxBuffer.ElementSize(kind) != 0)
            {
                throw new ArgumentException("The size is not a whole number of elements", nameof(bytes));
            }

            GfxBuffer buffer = CreateBufferCore(kind, bytes, dynamic);
            buffer.Owner = this;
#if CUO_DEVTOOLS
            Recorder?.Buffer(buffer);
#endif

            return buffer;
        }

        /// <summary>The reason of the last <see cref="Write"/> that was refused.</summary>
        public virtual string WriteError => null;

        /// <summary><paramref name="data"/> is copied before the call returns.</summary>
        /// <exception cref="InvalidOperationException">A second write to a buffer that is not dynamic: it could change draws
        /// already issued.</exception>
        /// <returns>False: the backend refused it, and a buffer that is not dynamic can still be written. OpenGL ES tells of a
        /// lack of memory here only at the end of the frame, in the log.</returns>
        public bool Write(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            CheckThread();

            ObjectDisposedException.ThrowIf(buffer.IsDisposed, buffer);
            CheckOwner(buffer);

            if (offset < 0 || data.Length > buffer.SizeInBytes - offset)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            if (data.IsEmpty)
            {
                return true;
            }

            if (!buffer.Dynamic && buffer.Written)
            {
                throw new InvalidOperationException("A buffer that is not dynamic is written once");
            }

            if (!WriteCore(buffer, offset, data, mode))
            {
                return false;
            }

            buffer.Written = true;
#if CUO_DEVTOOLS
            Recorder?.Write(buffer, offset, data, mode);
#endif

            return true;
        }

        // ---- passes ----

        /// <summary>
        /// Makes <paramref name="target"/> (null: the back buffer) current, with the viewport on all of it and no clip, also
        /// when it already was. Pipeline, uniforms and textures stay set.
        /// </summary>
        /// <remarks>A backend may start the pass late, at its first clear or draw; the previous target stops being current here
        /// all the same. A pass that discards colour and depth/stencil and in which nothing is cleared or drawn does nothing
        /// (callers begin one to leave a target), so a backend may drop it. A pass that begins with <see cref="GfxLoad.Clear"/>
        /// clears even if nothing is drawn.</remarks>
        /// <exception cref="InvalidOperationException"><see cref="GfxLoad.Keep"/> on the back buffer or on a target that does
        /// not preserve its contents, also when it is current.</exception>
        /// <exception cref="ObjectDisposedException">The target is disposed.</exception>
        public void BeginPass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (target != null)
            {
                ObjectDisposedException.ThrowIf(target.IsDisposed, target);
                CheckOwner(target);
            }

            bool current = IsCurrent(target);

            if ((colour == GfxLoad.Keep || depthStencil == GfxLoad.Keep && target?.DepthBuffer != GfxDepthBuffer.None) &&
                target is not { Preserves: true })
            {
                throw new InvalidOperationException("The target does not preserve its contents: they cannot be kept");
            }

            _set &= ~HasClip;
            BeginPassCore(target, colour, depthStencil, clear, current);

            if (target != null && colour != GfxLoad.Keep)
            {
                target.HasContent = true;
            }

#if CUO_DEVTOOLS
            Recorder?.Pass(target, colour, depthStencil, clear);
#endif
            _clip = GfxClip.None;
            _set |= HasClip;
            _sampledTargets = 0;

            for (int slot = 0; slot < TextureSlots; slot++)
            {
                if (target != null && _textures[slot] == target)
                {
                    _sampledTargets |= HasSlot0 << slot;
                }
            }
        }

        /// <summary>Clears these parts of the whole current target: the viewport, the clip and the write masks do not limit it.
        /// Parts the target does not have are ignored.</summary>
        public void Clear(GfxClearParts parts, in GfxClear clear)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (parts != 0)
            {
                ClearCore(parts, clear);
#if CUO_DEVTOOLS
                Recorder?.Clear(parts, clear);
#endif
            }
        }

        /// <summary>A clip rectangle must be set again afterwards (a draw throws until then): a backend may have cut it to the
        /// old viewport.</summary>
        public void SetViewport(in Rectangle rect)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rect));
            }

            if (_clip == GfxClip.Rect)
            {
                _set &= ~HasClip;
            }

            SetViewportCore(rect);
#if CUO_DEVTOOLS
            Recorder?.Viewport(rect);
#endif
        }

        /// <param name="rect">In target pixels, not negative; what is outside the target has no effect. Not used by
        /// <see cref="GfxClip.None"/>.</param>
        public void SetScissor(GfxClip clip, in Rectangle rect)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (clip == GfxClip.Rect && (rect.X | rect.Y | rect.Width | rect.Height) < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rect));
            }

            _set &= ~HasClip;
            SetScissorCore(clip, rect);
#if CUO_DEVTOOLS
            Recorder?.Scissor(clip, rect);
#endif
            _clip = clip;
            _set |= HasClip;
        }

        // ---- draw state ----

        /// <param name="stencilRef">0 to 255; used by the stencil modes only.</param>
        public void SetPipeline(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)stencilRef, 255u, nameof(stencilRef));
            bool known = (_set & HasPipeline) != 0;
            _set &= ~HasPipeline;
            SetPipelineCore(program, blend, depth, stencilRef, known);
            _program = program;
#if CUO_DEVTOOLS
            (HeldBlend, HeldDepth, HeldStencilRef) = (blend, depth, stencilRef);
            Recorder?.Pipeline(program, blend, depth, stencilRef);
#endif
            _needs = program == GfxProgram.LandClip ? NeedsLandClip : NeedsHue;
            _set |= HasPipeline;
        }

        public void SetUniforms(in GfxUniforms uniforms)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            bool known = (_set & HasUniforms) != 0;
            _set &= ~HasUniforms;
            SetUniformsCore(uniforms, known);
#if CUO_DEVTOOLS
            HeldUniforms = uniforms;
            Recorder?.Uniforms(uniforms);
#endif
            _set |= HasUniforms;
        }

        /// <param name="texture">Null unbinds the slot, and a texture that is disposed while bound is unbound. The slot still
        /// counts as set: a draw that samples it is allowed, but the colour it gets is undefined and differs between the drivers
        /// (an API that needs a texture there gets a dummy). The current target can
        /// be in a slot, bound to slot 0 or by a pass that begins on a bound target, but a draw that may sample it throws.</param>
        /// <exception cref="InvalidOperationException">The current target, to another slot than 0: some APIs refuse that at
        /// once.</exception>
        public void Bind(int slot, GfxTexture texture, GfxSampler sampler)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            int bit = HasSlot0 << slot;
            bool known = (_set & bit) != 0;
            GfxTexture old = _textures[slot];
            bool sampled = false;

            if (texture != null)
            {
                ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
                CheckOwner(texture);
                sampled = texture.IsTarget && IsCurrent((GfxTarget)texture);

                if (sampled && slot != 0)
                {
                    throw new InvalidOperationException($"The current target cannot be bound to slot {slot}");
                }
            }

            _set &= ~bit;
            BindCore(slot, texture, sampler, known && old == texture, known);
#if CUO_DEVTOOLS
            Recorder?.Bind(slot, texture, sampler);
#endif

            if (old != texture)
            {
                _textures[slot] = texture;
            }

            _sampledTargets = sampled ? _sampledTargets | bit : _sampledTargets & ~bit;
            _set |= bit;
        }

        // ---- draws ----

        /// <summary>Triangles from <see cref="GfxBufferKind.QuadVertices"/>; the indices count from the start of the buffer.
        /// That the indices stay inside the vertex buffer is not checked.</summary>
        /// <param name="indexCount">At least one triangle: callers skip an empty run.</param>
        public void DrawIndexed(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            CheckThread();

            if (vertices.Kind != GfxBufferKind.QuadVertices || indices.Kind != GfxBufferKind.Indices16)
            {
                ThrowKind();
            }

            if (firstIndex < 0 || indexCount <= 0 || indexCount > indices.Count - firstIndex || indexCount % 3 != 0)
            {
                ThrowRange(firstIndex, indexCount, indices);
            }

            if (vertices.IsDisposed || indices.IsDisposed)
            {
                ThrowDisposed(vertices.IsDisposed ? vertices : indices);
            }

            CheckOwner(vertices);
            CheckOwner(indices);

            if ((_set & ~_sampledTargets & _needs) != _needs || _program == GfxProgram.HueInstanced)
            {
                ThrowState(false);
            }

            DrawIndexedCore(vertices, indices, firstIndex, indexCount);
#if CUO_DEVTOOLS
            Recorder?.DrawIndexed(vertices, indices, firstIndex, indexCount);
#endif
        }

        /// <summary>One quad per instance, with <see cref="GfxProgram.HueInstanced"/>, if <see cref="SupportsInstancing"/>.</summary>
        /// <param name="count">At least one: callers skip an empty run.</param>
        public void DrawInstanced(GfxBuffer instances, int firstInstance, int count)
        {
            CheckThread();

            if (!SupportsInstancing)
            {
                throw new InvalidOperationException("The device has no instancing");
            }

            if (instances.Kind != GfxBufferKind.SpriteInstances)
            {
                ThrowKind();
            }

            if (firstInstance < 0 || count <= 0 || count > instances.Count - firstInstance)
            {
                ThrowRange(firstInstance, count, instances);
            }

            if (instances.IsDisposed)
            {
                ThrowDisposed(instances);
            }

            CheckOwner(instances);

            if ((_set & ~_sampledTargets & _needs) != _needs || _program != GfxProgram.HueInstanced)
            {
                ThrowState(true);
            }

            DrawInstancedCore(instances, firstInstance, count);
#if CUO_DEVTOOLS
            Recorder?.DrawInstanced(instances, firstInstance, count);
#endif
        }

        // ---- the rest ----

        /// <summary>
        /// Copies pixels back (null: the back buffer), in the target's format, rows without gaps, the top one first. Waits for
        /// the GPU and may allocate. False when the target is disposed, the device is lost or the GPU did not give the pixels: they
        /// are then not to be used. Not for <see cref="GfxFormat.R32F"/>: some drivers write
        /// other bytes than its floats. Reading the back buffer may need an extra copy in a backend (some APIs cannot read the
        /// swapchain's texture).
        /// </summary>
        /// <exception cref="InvalidOperationException">The target is multisampled and current: it is resolved only when a pass
        /// on another target begins.</exception>
        public bool ReadPixels(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (target is { IsDisposed: true })
            {
                return false;
            }

            if (target != null)
            {
                CheckOwner(target);
            }

            int bytes = target == null
                ? CheckedSize(BackBufferBounds, BackBufferFormat, rect)
                : CheckedSize(new Rectangle(0, 0, target.Width, target.Height), target.Format, rect);

            if (into.Length < bytes)
            {
                throw new ArgumentException("The span is smaller than the rectangle", nameof(into));
            }

            if (target is { SampleCount: > 0 } && IsCurrent(target))
            {
                throw new InvalidOperationException("A multisampled target is read when it is not current");
            }

            if (bytes == 0)
            {
                return !IsLost;
            }

            ReadPixelsCore(target, rect, into.Slice(0, bytes));

            return !IsLost && !ReadFailed;
        }

        /// <summary>
        /// Something else used the device: nothing set before counts as set any more. The target and the viewport are undefined
        /// too, but no draw checks them: begin a pass, then set what a draw needs. To be called by the code that comes back to
        /// this interface after code that used the native device without it (the GPU renderer), before its first call here.
        /// After a reset of the device the backend calls it itself.
        /// </summary>
        public void ForgetState()
        {
            CheckThread();
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            Forgets++;
            _set = 0;
            _sampledTargets = 0;
            _clip = GfxClip.None;
            Array.Clear(_textures);
            ForgetStateCore();
#if CUO_DEVTOOLS
            Recorder?.Forget();
#endif
        }

        /// <summary>
        /// Releases what the device made for itself, after which nothing may draw. The owners dispose their buffers, textures and
        /// targets before it, as far as they still know them; those that are left (the pages of the atlases) go with it: see
        /// <see cref="IsDisposed"/>. A second call does nothing.
        /// </summary>
        public void Dispose()
        {
            CheckThread(); // before anything counts as disposed: the owner can still do it

            if (!IsDisposed)
            {
                DisposeCore();
                _set = 0; // so no draw either
                Array.Clear(_textures);
                IsDisposed = true;
            }
        }

        public bool IsDisposed { get; private set; }

        // ---- for the backends ----
        // The arguments are checked. "known": the state was set by the last such call and not forgotten.

        /// <summary>The texture last bound to the slot; null if none, or if it was disposed since.</summary>
        protected GfxTexture Bound(int slot) => _textures[slot] is { IsDisposed: false } texture ? texture : null;

#if CUO_DEVTOOLS
        // what the next draw would use, for the renderer's checkers
        public GfxProgram HeldProgram => _program;
        public GfxBlend HeldBlend { get; private set; }
        public GfxDepth HeldDepth { get; private set; }
        public int HeldStencilRef { get; private set; }
        public GfxUniforms HeldUniforms { get; private set; }
        public GfxTexture HeldTexture(int slot) => Bound(slot);

        internal GfxRecorder Recorder { get; set; }

        /// <summary>CUO_SIMULATE_DEVICE_LOST: from now on as after a real loss. False: the backend cannot.</summary>
        public virtual bool SimulateLoss() => false;
#endif

        /// <summary>Once. What the device made may still be alive, and must not reach the native device afterwards.</summary>
        protected abstract void DisposeCore();

        /// <summary>The last <see cref="ReadPixelsCore"/> could not read. A lost device needs not say so.</summary>
        protected virtual bool ReadFailed => false;

        protected abstract bool SupportsCore(GfxFormat format, bool target);
        protected virtual string PrepareLandClipCore() => null;
        protected abstract GfxTexture CreateTextureCore(int width, int height, GfxFormat format);
        protected abstract void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data);
        protected abstract GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve);
        protected abstract GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic);

        /// <returns>False: refused, and the buffer has nothing of it for sure. A lost device takes everything.</returns>
        protected abstract bool WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode);
        protected abstract void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current);
        protected abstract void ClearCore(GfxClearParts parts, in GfxClear clear);
        protected abstract void SetViewportCore(in Rectangle rect);
        protected abstract void SetScissorCore(GfxClip clip, in Rectangle rect);
        protected abstract void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known);
        protected abstract void SetUniformsCore(in GfxUniforms uniforms, bool known);
        protected abstract void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known);
        protected abstract void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount);
        protected abstract void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count);
        protected abstract void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into);
        protected abstract void ForgetStateCore();

        protected internal static int PixelSize(GfxFormat format) => format is GfxFormat.Bgr565 or GfxFormat.Bgra5551 ? 2 : 4;

        private static void CheckSize(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        }

        private static int CheckedSize(in Rectangle bounds, GfxFormat format, in Rectangle rect)
        {
            if ((rect.X | rect.Y | rect.Width | rect.Height) < 0 || rect.Width > bounds.Width - rect.X || rect.Height > bounds.Height - rect.Y)
            {
                throw new ArgumentOutOfRangeException(nameof(rect), "The rectangle is not inside the texture");
            }

            return checked(rect.Width * rect.Height * PixelSize(format));
        }

        /// <summary>This device made it, and it is not disposed.</summary>
        public bool Owns(GfxTexture texture) => texture != null && texture.Owner == this && !texture.IsDisposed;

        private void CheckOwner(GfxTexture texture)
        {
            if (texture.Owner != this && texture.Owner != null)
            {
                ThrowForeign();
            }
        }

        private void CheckOwner(GfxBuffer buffer)
        {
            if (buffer.Owner != this && buffer.Owner != null)
            {
                ThrowForeign();
            }
        }

        [DoesNotReturn]
        private static void ThrowForeign() => throw new InvalidOperationException("Another device made this resource");

        [DoesNotReturn]
        private static void ThrowKind() => throw new ArgumentException("The buffer is of the wrong kind for this draw");

        [DoesNotReturn]
        private static void ThrowDisposed(GfxBuffer buffer) => throw new ObjectDisposedException(buffer.Kind.ToString());

        [DoesNotReturn]
        private static void ThrowRange(int first, int count, GfxBuffer buffer) =>
            throw new ArgumentOutOfRangeException(nameof(count), $"{count} from {first} of {buffer.Count} {buffer.Kind}");

        [DoesNotReturn]
        private void ThrowState(bool instanced)
        {
            int missing = _needs & ~_set;

            if (missing != 0)
            {
                throw new InvalidOperationException("Not set since the device was made or forgot its state:" +
                    ((missing & HasClip) != 0 ? " clip" : "") + ((missing & HasPipeline) != 0 ? " pipeline" : "") +
                    ((missing & HasUniforms) != 0 ? " uniforms" : "") + (missing >= HasSlot0 ? $" textures (slot bits {missing / HasSlot0})" : ""));
            }

            throw new InvalidOperationException((_needs & _sampledTargets) != 0
                ? $"The current target is bound as a texture (slot bits {_sampledTargets / HasSlot0})"
                : $"{_program} cannot draw {(instanced ? "instances" : "indexed triangles")}");
        }
    }
}
