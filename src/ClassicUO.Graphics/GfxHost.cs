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

        /// <summary>After each submit of drawing, also the one of a read-back in the middle of a frame. Not after one that failed: the
        /// device is lost then.</summary>
        /// <param name="fence">Zero, or the fence that was wanted. The receiver releases it, and not before it is done.</param>
        void Submitted(IntPtr fence);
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

        /// <summary>Once, when the start is over: from here on the caller cannot start with another backend, and keeps this one
        /// also over what it refuses.</summary>
        public virtual void EndStart() => CheckThread();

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
        /// <see cref="GfxDevice.ForgetState"/>. Zero: there is none, and the device is lost.</summary>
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

        // ---- a new device after a loss ----

        /// <summary><see cref="Recreate"/> may be tried. False on a backend that has no way back from a loss.</summary>
        public virtual bool CanRecreate => false;

        /// <summary>There is another driver that <see cref="Recreate"/> may take.</summary>
        public virtual bool HasOtherDriver => false;

        /// <summary>Bytes that the device has at least for <see cref="Gfx"/> and all that it made. A lost one keeps them until the
        /// process ends.</summary>
        public virtual long MemoryHeld => 0;

        /// <summary>
        /// After a loss (<see cref="GfxDevice.IsLost"/>): makes a new native device on another window. <see cref="Gfx"/> and all that it made
        /// stay the same objects, without content (<see cref="GfxDevice.Losses"/>). The lost device and its window are left alone, so
        /// the caller hides that one and never destroys it. When this fails, also with an exception, all is as before: the device is
        /// lost, and it can be called again.
        /// </summary>
        /// <param name="window">Not shown yet. After a failure it can be destroyed unless <see cref="HoldsWindow"/>.</param>
        /// <param name="otherDriver">Take the other driver, if there is one. It stays the driver also after a failure.</param>
        /// <param name="made">Called when there is a native device, also one that is refused after that.</param>
        /// <param name="more">What the caller needs on the new device from the start; null or why it cannot be had, which refuses the
        /// device. It has released what it made then. It gets a host with the new device, which it does not keep; this one is
        /// still lost, and nothing of its <see cref="Gfx"/> may be made or disposed in there.</param>
        public virtual bool Recreate(IntPtr window, bool otherDriver, Action made, Func<GfxHost, string> more, out string reason)
        {
            reason = "this backend cannot make its device again";

            return false;
        }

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

        /// <summary>The last <see cref="Present"/> put its frame on the window. A hidden window shows none, which is no
        /// <see cref="PresentFailed"/>.</summary>
        public virtual bool FrameShown => !PresentFailed;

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

        /// <summary>After <see cref="Dispose"/>, or a <see cref="Recreate"/> that failed: the native device is lost and still has the window. Its driver watches the window's
        /// events by its address, which a new window could get, so the window must not be destroyed.</summary>
        public virtual bool HoldsWindow => false;
    }
}
