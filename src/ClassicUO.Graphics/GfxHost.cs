// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ClassicUO.Graphics
{
    /// <summary>Where the window is, compared with the display the device was made or last reset for.</summary>
    public enum DisplayMove
    {
        Same,
        Moved,

        /// <summary>The backend does not know this display.</summary>
        Unknown
    }

    /// <summary>
    /// What the window and the loop need of a graphics backend besides <see cref="GfxDevice"/>: making the device on a window,
    /// the size of the back buffer, how it is presented, resets, the names for the log and the screenshot. One object per
    /// device, no global state. Sizes are pixels. Game thread.
    /// </summary>
    public abstract class GfxHost : IDisposable
    {
#if CUO_DEVTOOLS
        private readonly int _thread = Environment.CurrentManagedThreadId;
#endif

        /// <summary>First in every function of a backend that reaches the driver, before it changes anything. Nothing in a
        /// release build.</summary>
        [Conditional("CUO_DEVTOOLS")]
        protected void CheckThread([CallerMemberName] string call = null)
        {
#if CUO_DEVTOOLS
            Diagnostics.GfxThreadCheck.Run(_thread, nameof(GfxHost), call);
#endif
        }

        // ---- the start ----

        /// <summary>Chooses the driver. Once, before the window is made.</summary>
        /// <returns>The SDL window flags the driver needs.</returns>
        public abstract ulong PrepareWindow();

        /// <summary>Once, right after the window is made: takes it for this backend. The last step that may refuse; the caller
        /// then disposes this object and the window, and can start with another backend.</summary>
        /// <exception cref="InvalidOperationException">The driver refuses; the message says why.</exception>
        public virtual void BindWindow(IntPtr window)
        {
        }

        /// <summary>Once.</summary>
        /// <param name="window">The SDL window; it must outlive this object.</param>
        /// <param name="program">The compiled shaders.</param>
        public abstract GfxDevice CreateDevice(IntPtr window, int pixelWidth, int pixelHeight, byte[] program);

        /// <summary>Null before <see cref="CreateDevice"/> and after <see cref="Dispose"/>.</summary>
        public GfxDevice Gfx { get; protected set; }

        /// <summary>The device exists; the sizes and names below are those of it.</summary>
        public abstract bool HasDevice { get; }

        /// <summary>The device was reset: another size, present mode or display. <see cref="Gfx"/> already knows of it.</summary>
        public event Action Reset;

        protected void RaiseReset() => Reset?.Invoke();

        // ---- the frame ----

        /// <summary>False: there is nothing to draw with, so no <see cref="Present"/> either.</summary>
        public abstract bool BeginFrame();

        /// <summary>Shows the back buffer. No target may be current.</summary>
        public abstract void Present();

        /// <summary>The last <see cref="Present"/> showed nothing, and the next one may. False when the host knows that the device is lost.</summary>
        public bool PresentFailed { get; protected set; }

        /// <summary>For an update that presents nothing (minimised, idle): what <see cref="Present"/> asks the driver now and then,
        /// at the same times. Nothing in a backend whose Present asks nothing.</summary>
        public virtual void CheckWithoutPresent()
        {
        }

        /// <summary>Asks the driver now whether the device is lost, and waits for the answer: before much is released, because that
        /// must not go to a lost device. <see cref="GfxDevice.IsLost"/> has the answer. Not for every frame.</summary>
        public virtual void CheckNow()
        {
        }

        // ---- how it is presented ----

        /// <summary>What was asked for.</summary>
        public abstract bool VSync { get; }

        /// <summary>What the device was made or last reset with.</summary>
        public abstract bool VSyncInForce { get; }

        /// <summary>The mode in force.</summary>
        public PresentModeKind PresentMode { get; protected set; }

        /// <summary>Resets the device when it changes.</summary>
        public abstract void SetVSync(bool on);

        /// <summary>vsync_mailbox: vsync presents in mailbox mode where that is supported.</summary>
        /// <param name="reset">Apply it now, which resets the device if vsync is on; otherwise it applies at the next reset.</param>
        public abstract void SetMailbox(bool on, bool reset);

        // ---- the back buffer ----

        public abstract int BackBufferWidth { get; }
        public abstract int BackBufferHeight { get; }

        /// <summary>The size last given to <see cref="Resize"/>. The backend may size the back buffer itself when the window
        /// changes, so it can differ until the client has followed.</summary>
        public abstract int RequestedWidth { get; }
        public abstract int RequestedHeight { get; }

        /// <summary>Resets the device for another size.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A size is not positive.</exception>
        public abstract void Resize(int pixelWidth, int pixelHeight);

        /// <summary>False: after <see cref="Present"/> the back buffer's contents are undefined, so
        /// <see cref="SaveBackBuffer"/> is only for between the drawing and the <see cref="Present"/>.</summary>
        public virtual bool KeepsBackBuffer => true;

        /// <summary>Writes the back buffer to a PNG file, as it will be presented. Waits for the GPU and allocates. When it
        /// cannot be read, no file is made. See <see cref="KeepsBackBuffer"/>.</summary>
        /// <returns>False: it could not be read.</returns>
        public abstract bool SaveBackBuffer(string path);

        // ---- displays ----

        public abstract int DisplayCount { get; }
        public abstract string DisplayName(int index);

        /// <param name="index">The display the window is on, in SDL's order; negative if it is not in the list.</param>
        /// <param name="count">The length of that list: another one than the backend's means that it has not followed a change.</param>
        public abstract DisplayMove CheckDisplay(int index, int count);

        /// <summary>Resets the device for the display the window moved to.</summary>
        public abstract void MoveToDisplay(int index);

        // ---- names for the log ----

        /// <summary>The driver of the device, or null without one.</summary>
        public abstract string DriverName { get; }

        /// <summary>The adapter that draws, or null if it is not known.</summary>
        public abstract string AdapterName { get; }

        /// <summary>By what the driver tells of a lost device, or why it does not; null when the backend has nothing to say.</summary>
        public virtual string LossNotices => null;

        /// <summary>Releases the device, after everything that draws with it and before the window.</summary>
        public abstract void Dispose();
    }
}
