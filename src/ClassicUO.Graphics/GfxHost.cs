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

    /// <summary>See <see cref="GfxHost.SubmitReceiver"/>.</summary>
    public interface ISubmitReceiver
    {
        /// <summary>Asked just before the submit.</summary>
        bool WantsFence { get; }

        /// <summary>After each submit of drawing, also the one of a read-back in the middle of a frame.</summary>
        /// <param name="sent">False: it failed. The GPU may have got it all the same.</param>
        /// <param name="fence">Zero, or the fence that was wanted. The receiver releases it, and not before it is done.</param>
        void Submitted(bool sent, IntPtr fence);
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
        public virtual void BindWindow(IntPtr window) => CheckThread();

        // ---- for the GPU renderer, which draws with SDL_GPU itself ----

        /// <summary>The SDL_GPUDevice* this backend draws with, or zero: then there is no GPU renderer.</summary>
        public virtual IntPtr SdlGpuDevice => IntPtr.Zero;

        /// <summary>SDL's name of its driver ("vulkan"), or null without the device.</summary>
        public virtual string SdlGpuBackend => null;

        /// <summary>The SDL_GPUTexture* behind a target; zero without one. Ask every frame: targets are made again on a resize.
        /// </summary>
        public virtual IntPtr SdlGpuTextureOf(GfxTarget target) => IntPtr.Zero;

        /// <summary>The GPU renderer records into the frame's command buffer, so it runs in the order of the calls. False: it submits
        /// its own at once, before all that is drawn through <see cref="Gfx"/> in the same frame.</summary>
        public virtual bool SharesFrame => false;

        /// <summary>With <see cref="SharesFrame"/>: ends the pass and gives the frame's command buffer. After the use of it call
        /// <see cref="GfxDevice.ForgetState"/>. Zero: there is none, and the frame is lost.</summary>
        public virtual IntPtr FrameCommands() => IntPtr.Zero;

        /// <summary>With <see cref="SharesFrame"/>: who is told of each submit of a frame's command buffer. One at a time; null takes
        /// it away. The end of the host tells nothing, so the receiver waits and releases its fences before it.</summary>
        public virtual ISubmitReceiver SubmitReceiver { get => null; set { } }

        /// <summary>Why the GPU renderer must not be made on this device; null: it may.</summary>
        public virtual string GpuRendererRefusal => null;

        /// <summary>Submits of the last frame, its uploads' too; 0 when the backend does not know.</summary>
        public virtual int FrameSubmits => 0;

        /// <summary>The last frame was drawn apart and then copied to the window. False when the backend does not know.</summary>
        public virtual bool FrameCopied => false;

        // ---- the device ----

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

        /// <summary>Before the first draw of a frame of which something is read after its first draw on the back buffer: the back
        /// buffer itself or a target. For that one frame. Without it such a read may fail.</summary>
        /// <returns>False: too late for this frame, whose reads fail.</returns>
        public virtual bool WillRead() => true;

        /// <summary>Stopwatch ticks that this frame has waited for the window while it was drawn, until <see cref="Present"/>. For
        /// the statistics, which count that wait as presenting.</summary>
        public virtual long WindowWait => 0;

        /// <summary>Shows the back buffer. No target may be current.</summary>
        public abstract void Present();

        /// <summary>The last <see cref="Present"/> showed nothing, and the next one may. False when the host knows that the device is lost.</summary>
        public bool PresentFailed { get; protected set; }

        /// <summary>What was drawn since the <see cref="Present"/> before the last one may never have been, in targets too: a submit
        /// failed. Their contents are those of before, and a new target has none. <see cref="PresentFailed"/> is then true as well.
        /// False on a backend that does not know (<see cref="TellsLostFrames"/>), and when the device is lost.</summary>
        public bool FrameLost { get; protected set; }

        /// <summary><see cref="FrameLost"/> is ever true here. Otherwise nobody needs to keep what a lost frame goes back to.</summary>
        public bool TellsLostFrames { get; protected init; }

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
        /// <see cref="SaveBackBuffer"/> is only for between the drawing and the <see cref="Present"/> of a frame that
        /// <see cref="WillRead"/> was called for.</summary>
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
