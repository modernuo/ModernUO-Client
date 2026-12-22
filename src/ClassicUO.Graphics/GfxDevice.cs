// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    /// <summary>
    /// What the client needs from a graphics API; one sealed implementation per backend, chosen at start. All members are for
    /// the game thread. A backend skips a state it already set, so callers may set the same state again at no cost.
    /// </summary>
    /// <remarks>
    /// A draw needs the pipeline, the uniforms, the clip and the textures its program samples to have been set since the
    /// device was made or last forgot its state (<see cref="ForgetState"/>), and throws <see cref="InvalidOperationException"/>
    /// if one was not. A texture bound to two slots must have the same sampler in both: OpenGL keeps the filter in the texture.
    /// </remarks>
    public abstract class GfxDevice : IDisposable
    {
        /// <summary>Slots of <see cref="Bind"/>: 0 the art, 1 and 2 the hue tables, 3 the land surface.</summary>
        public const int TextureSlots = 4;

        /// <summary>Whether <see cref="DrawInstanced"/> works. Fixed for the life of the device.</summary>
        public abstract bool SupportsInstancing { get; }

        /// <summary>The current target from (0, 0), or the back buffer.</summary>
        public abstract Rectangle TargetBounds { get; }

        public abstract Rectangle Viewport { get; }

        public abstract GfxTexture CreateTexture(int width, int height, GfxFormat format);

        /// <summary><paramref name="data"/> holds the rectangle's rows without gaps; it is copied before the call returns.</summary>
        public abstract void Update(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data);

        public abstract GfxTarget CreateTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve);

        /// <param name="dynamic">Written while draws are in flight; otherwise written once, before the first draw.</param>
        public abstract GfxBuffer CreateBuffer(GfxBufferKind kind, int bytes, bool dynamic);

        /// <summary><paramref name="data"/> is copied before the call returns.</summary>
        public abstract void Write(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode);

        /// <summary>
        /// Makes <paramref name="target"/> (null: the back buffer) current, with the viewport on all of it and no clip, also
        /// when it already was. Pipeline, uniforms and textures stay set.
        /// </summary>
        /// <exception cref="InvalidOperationException"><see cref="GfxLoad.Keep"/> for contents the target does not have any more:
        /// it was not current and does not preserve them.</exception>
        public abstract void BeginPass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear);

        /// <summary>Clears these parts of the whole current target: the viewport, the clip and the write masks do not limit it.</summary>
        public abstract void Clear(GfxClearParts parts, in GfxClear clear);

        /// <summary>Set the clip again afterwards if there is one: a backend may have cut it to the old viewport.</summary>
        public abstract void SetViewport(in Rectangle rect);

        /// <param name="rect">In target pixels, inside the target. Not used by <see cref="GfxClip.None"/>.</param>
        public abstract void SetScissor(GfxClip clip, in Rectangle rect);

        /// <param name="stencilRef">0 to 255; used by the stencil modes only.</param>
        public abstract void SetPipeline(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef);

        public abstract void SetUniforms(in GfxUniforms uniforms);

        /// <param name="texture">Null unbinds the slot. A texture that is disposed while bound is unbound.</param>
        public abstract void Bind(int slot, GfxTexture texture, GfxSampler sampler);

        /// <summary>Triangles from <see cref="GfxBufferKind.QuadVertices"/>; the indices count from the start of the buffer.</summary>
        public abstract void DrawIndexed(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount);

        /// <summary>One quad per instance, with <see cref="GfxProgram.HueInstanced"/>.</summary>
        public abstract void DrawInstanced(GfxBuffer instances, int firstInstance, int count);

        /// <summary>
        /// Copies pixels back (null: the back buffer), in the target's format, rows without gaps. Waits for the GPU and may
        /// allocate. False when the target is disposed.
        /// </summary>
        public abstract bool ReadPixels(GfxTarget target, in Rectangle rect, Span<byte> into);

        /// <summary>
        /// Something else used the device: nothing set before counts as set any more, so everything a draw needs must be set
        /// again. To be called by the code that comes back to this interface after code that does not use it (or after the
        /// device was reset), before its first call here.
        /// </summary>
        public abstract void ForgetState();

        public abstract void Dispose();
    }
}
