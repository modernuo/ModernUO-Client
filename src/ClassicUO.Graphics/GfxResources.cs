// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics
{
    public abstract class GfxTexture : IDisposable
    {
        public abstract int Width { get; }
        public abstract int Height { get; }
        public abstract GfxFormat Format { get; }
        public abstract bool IsDisposed { get; }
        public abstract void Dispose();
    }

    public abstract class GfxTarget : GfxTexture
    {
        public abstract GfxDepthBuffer DepthBuffer { get; }

        /// <summary>The contents outlive a change of target. If not, a pass may not <see cref="GfxLoad.Keep"/> them.</summary>
        public abstract bool Preserves { get; }

        /// <summary>0 without multisampling.</summary>
        public abstract int SampleCount { get; }
    }

    public abstract class GfxBuffer : IDisposable
    {
        public abstract GfxBufferKind Kind { get; }
        public abstract int SizeInBytes { get; }
        public abstract bool IsDisposed { get; }
        public abstract void Dispose();
    }
}
