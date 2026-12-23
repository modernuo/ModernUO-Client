// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    public abstract class GfxTexture : IDisposable
    {
        private protected GfxTexture(int width, int height, bool isTarget) : this(width, height) => IsTarget = isTarget;

        protected GfxTexture(int width, int height)
        {
            Width = width;
            Height = height;
        }

        // a field, because Bind asks for every texture
        internal readonly bool IsTarget;

        // not abstract, because every sprite reads them
        public int Width { get; }
        public int Height { get; }

        /// <summary>All of it, from (0, 0).</summary>
        public Rectangle Bounds => new Rectangle(0, 0, Width, Height);

        public abstract GfxFormat Format { get; }
        public abstract bool IsDisposed { get; }

        /// <summary>
        /// The owner's data, not used here. The atlases keep the page a texture belongs to in it: the page clock is told of the
        /// texture of every draw and has nothing else to find the page with but a lookup per draw.
        /// </summary>
        public object Tag { get; set; }

        /// <summary>A texture that is bound to a slot is unbound.</summary>
        /// <exception cref="InvalidOperationException">It is the current target: begin a pass on another one first.</exception>
        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            if (IsCurrentTarget)
            {
                throw new InvalidOperationException("The current target cannot be disposed");
            }

            DisposeCore();
        }

        protected virtual bool IsCurrentTarget => false;

        protected abstract void DisposeCore();
    }

    public abstract class GfxTarget : GfxTexture
    {
        protected GfxTarget(int width, int height) : base(width, height, true)
        {
        }

        public abstract GfxDepthBuffer DepthBuffer { get; }

        /// <summary>
        /// Whether a later pass may <see cref="GfxLoad.Keep"/> what an earlier one left. The colour can be sampled and read
        /// back until the next pass on the target in both cases, also many frames later; only depth and stencil may be lost when
        /// this is false, and only when another target becomes current: a target that stays current keeps its contents, and its
        /// next pass may Keep them.
        /// </summary>
        public abstract bool Preserves { get; }

        /// <summary>0 without multisampling.</summary>
        public abstract int SampleCount { get; }

        protected abstract override bool IsCurrentTarget { get; }
    }

    // its values are fields and not abstract, because every draw checks them
    public abstract class GfxBuffer : IDisposable
    {
        internal bool Written;

        protected GfxBuffer(GfxBufferKind kind, int bytes, bool dynamic)
        {
            Kind = kind;
            SizeInBytes = bytes;
            Count = bytes / ElementSize(kind);
            Dynamic = dynamic;
        }

        public GfxBufferKind Kind { get; }
        public int SizeInBytes { get; }

        /// <summary>Vertices, instances or indices.</summary>
        public int Count { get; }
        public bool Dynamic { get; }
        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            if (!IsDisposed)
            {
                IsDisposed = true;
                DisposeCore();
            }
        }

        protected abstract void DisposeCore();

        public static int ElementSize(GfxBufferKind kind) => kind == GfxBufferKind.QuadVertices ? 48 : kind == GfxBufferKind.SpriteInstances ? 44 : 2;
    }
}
