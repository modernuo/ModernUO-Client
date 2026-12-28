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

        // set by the device that made it; null: the backend made it for itself
        internal GfxDevice Owner;

        // a field, because Bind asks for every texture
        internal readonly bool IsTarget;

        // not abstract, because every sprite reads them
        public int Width { get; }
        public int Height { get; }

        /// <summary>All of it, from (0, 0).</summary>
        public Rectangle Bounds => new Rectangle(0, 0, Width, Height);

        public abstract GfxFormat Format { get; }

        /// <summary>Also when the device is: it takes all it made with it.</summary>
        public bool IsDisposed => IsReleased || Owner is { IsDisposed: true };

        /// <summary>False: nothing was written to it, and no pass began on it with a clear or a discard, since it was made or since
        /// the device was made again. What the GPU renderer draws into a target does not count. An aid for diagnostics: an owner goes by
        /// <see cref="GfxDevice.Losses"/>, since a part that was written says nothing of the rest.</summary>
        public bool HasContent { get; internal set; }

        /// <summary><see cref="DisposeCore"/> was called.</summary>
        protected abstract bool IsReleased { get; }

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

            Owner?.CheckThread(); // before it counts as disposed: the owner can still do it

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
        /// this is false.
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
        internal GfxDevice Owner; // set by the device that made it; null: the backend made it for itself
        private bool _disposed;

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

        /// <summary>False: nothing was written to it since it was made, or since the device was made again
        /// (<see cref="GfxDevice.Losses"/>). One that is not dynamic can then be written once more.</summary>
        public bool HasContent => Written;

        /// <summary>Also when the device is: it takes all it made with it.</summary>
        public bool IsDisposed => _disposed || Owner is { IsDisposed: true };

        public void Dispose()
        {
            if (!IsDisposed)
            {
                Owner?.CheckThread();
                _disposed = true;
                DisposeCore();
            }
        }

        protected abstract void DisposeCore();

        public static int ElementSize(GfxBufferKind kind) => kind == GfxBufferKind.QuadVertices ? 48 : kind == GfxBufferKind.SpriteInstances ? 44 : 2;
    }
}
