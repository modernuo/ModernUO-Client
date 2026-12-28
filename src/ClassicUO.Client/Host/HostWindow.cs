// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Host
{
    /// <summary>The window of the game. What only SDL can do goes through <see cref="Handle"/>. Game thread.</summary>
    internal abstract class HostWindow
    {
        /// <summary>The SDL window.</summary>
        public abstract IntPtr Handle { get; }

        /// <summary>False for an event of a window that this one has replaced.</summary>
        public virtual bool IsMine(uint windowId) => true;

        /// <summary>The client area on the desktop, in SDL's window units.</summary>
        public abstract Rectangle ClientBounds { get; }

        /// <summary>SDL's display scale: the pixel density times the scale of the content.</summary>
        public abstract float DisplayScale { get; }

        /// <summary>Pixels of <see cref="GetBackBufferSize"/> per window unit of <see cref="ClientBounds"/>.</summary>
        public abstract float PixelDensity { get; }

        public abstract string Title { get; set; }

        public abstract bool AllowUserResizing { get; set; }

        /// <summary>The window has another size, which the back buffer has to follow.</summary>
        public event Action ClientSizeChanged;

        protected void RaiseClientSizeChanged() => ClientSizeChanged?.Invoke();

        /// <summary>The size the back buffer should have for this window.</summary>
        public abstract void GetBackBufferSize(out int width, out int height);

        /// <summary>Gives the window the size for such a back buffer.</summary>
        public abstract void RequestSize(int pixelWidth, int pixelHeight);
    }
}
