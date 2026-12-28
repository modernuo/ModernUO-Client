// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO.Host
{
    /// <summary>There is no window, so there will be no device either.</summary>
    internal sealed class WindowRefusedException : InvalidOperationException
    {
        public WindowRefusedException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// A window of our own, which behaves as FNA's does. It knows two units: pixels (the back buffer) and points (SDL's
    /// window units, the same on Windows and X11). It is not asked for its events: the event pump calls <see cref="Resized"/>.
    /// </summary>
    internal sealed class SdlHostWindow : HostWindow, IDisposable
    {
        private const int StartPointWidth = 800, StartPointHeight = 480;

        // SDL_WINDOWPOS_CENTERED_DISPLAY; SDL3-CS has no macros
        private const uint CentredOnDisplay = 0x2FFF0000;

        private readonly ISdlWindowApi _sdl;
        private IntPtr _handle;
        private volatile uint _id; // kept: SDL tells it on the main thread only, and its event filter can run on another one
        private string _title;

        /// <summary>Makes the window, hidden. After the start of the platform.</summary>
        /// <param name="driverFlags">From <see cref="Graphics.GfxHost.PrepareWindow"/>.</param>
        /// <param name="highDpi">Asks for a back buffer in the display's own pixels; see <see cref="HighDpi"/>.</param>
        /// <exception cref="WindowRefusedException">SDL refused, as a rule because of the driver's flags.</exception>
        public SdlHostWindow(ISdlWindowApi sdl, ulong driverFlags, bool highDpi)
        {
            _sdl = sdl;
            _title = DefaultTitle();
            SDL_WindowFlags flags = SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS | SDL_WindowFlags.SDL_WINDOW_MOUSE_FOCUS
                | (SDL_WindowFlags)driverFlags;

            if (highDpi)
            {
                flags |= SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
            }

            _handle = sdl.CreateWindow(_title, StartPointWidth, StartPointHeight, flags);

            if (_handle == IntPtr.Zero)
            {
                throw new WindowRefusedException($"SDL could not make the window: {sdl.GetError()}");
            }

            _id = sdl.GetId(_handle);
            sdl.DisableScreenSaver();
            sdl.HideCursor(); // until the host shows it
            HighDpi = Has(SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
        }

        /// <summary>Whether the high pixel density was asked for, as SDL's flag says it. Our SDL keeps the flag on a display
        /// without such a density too, so true does not mean a density above 1.</summary>
        public bool HighDpi { get; }

        /// <summary>Zero after <see cref="Dispose"/>.</summary>
        public override IntPtr Handle => _handle;

        public override bool IsMine(uint windowId) => windowId == _id;

        /// <inheritdoc/>
        /// <remarks>In points; in fullscreen the whole display, at 0,0.</remarks>
        public override Rectangle ClientBounds
        {
            get
            {
                if (Has(SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) &&
                    _sdl.TryGetDisplaySizeInPoints(_sdl.GetDisplay(_handle), out int displayWidth, out int displayHeight))
                {
                    return new Rectangle(0, 0, displayWidth, displayHeight);
                }

                _sdl.GetPosition(_handle, out int x, out int y);
                _sdl.GetSizeInPoints(_handle, out int width, out int height);

                return new Rectangle(x, y, width, height);
            }
        }

        public override float DisplayScale => _sdl.GetDisplayScale(_handle);
        public override float PixelDensity => _sdl.GetPixelDensity(_handle);

        public override string Title
        {
            get => _title;
            set
            {
                ArgumentNullException.ThrowIfNull(value);

                if (_title != value)
                {
                    _sdl.SetTitle(_handle, value);
                    _title = value;
                }
            }
        }

        public override bool AllowUserResizing
        {
            get => Has(SDL_WindowFlags.SDL_WINDOW_RESIZABLE);
            set => _sdl.SetResizable(_handle, value);
        }

        public override void GetBackBufferSize(out int width, out int height) => _sdl.GetSizeInPixels(_handle, out width, out height);

        /// <inheritdoc/>
        /// <remarks>A window of another size is also centred on its display. One of this size stays where it is, and so does a
        /// fullscreen one, whose size is the system's.</remarks>
        public override void RequestSize(int pixelWidth, int pixelHeight)
        {
            if (Has(SDL_WindowFlags.SDL_WINDOW_FULLSCREEN))
            {
                return;
            }

            _sdl.GetSizeInPoints(_handle, out int oldPointWidth, out int oldPointHeight);
            _sdl.GetSizeInPixels(_handle, out int oldPixelWidth, out int oldPixelHeight);
            (int pointWidth, int pointHeight) = (pixelWidth, pixelHeight);

            if (oldPointWidth > 0 && oldPointHeight > 0 && oldPixelWidth > 0 && oldPixelHeight > 0)
            {
                pointWidth = ToPoints(pixelWidth, oldPointWidth, oldPixelWidth);
                pointHeight = ToPoints(pixelHeight, oldPointHeight, oldPixelHeight);
            }

            if (pointWidth == oldPointWidth && pointHeight == oldPointHeight)
            {
                return;
            }

            uint display = _sdl.GetDisplay(_handle); // before the new size, with which it can lie mostly on another one
            int centred = (int)(CentredOnDisplay | display);
            // Also before the size: a window that grows on to a display of another scale gets that display's DPI, and on the way
            // back SDL scales it (3.4.22). From the centre most of it stays on this one.
            _sdl.SetPosition(_handle, centred, centred);
            _sdl.SetSizeInPoints(_handle, pointWidth, pointHeight);
            _sdl.SetPosition(_handle, centred, centred);
        }

        // in whole numbers, so that the window's own size in pixels always gives back its size in points
        // cut off, decided: at densities such as 1.25 a saved size can lose one point, once; rounding could grow it at each login
        private static int ToPoints(int pixels, int oldPoints, int oldPixels) => (int)((long)pixels * oldPoints / oldPixels);

        public void Show() => _sdl.ShowWindow(_handle);

        /// <summary>Makes a hidden window for a new device, with what the driver sees of this one.</summary>
        /// <returns>Zero when SDL refused.</returns>
        public IntPtr MakeNext(ulong driverFlags)
        {
            const SDL_WindowFlags Same = SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY | SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_BORDERLESS
                | SDL_WindowFlags.SDL_WINDOW_ALWAYS_ON_TOP;

            _sdl.GetSizeInPoints(_handle, out int width, out int height);

            return _sdl.CreateWindow(_title, width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN | (SDL_WindowFlags)driverFlags | _sdl.GetFlags(_handle) & Same);
        }

        /// <summary>From now on this object is the window from <see cref="MakeNext"/>, at the place and in the state of the one before.
        /// That one is hidden and never destroyed: a lost device still has it. Without the focus this takes none: SDL would, on Windows,
        /// both to restore a maximised window and to maximise the new one. So that is then a normal window over the same place.</summary>
        public void GoTo(IntPtr next)
        {
            IntPtr old = _handle;
            _handle = next;
            _id = _sdl.GetId(next); // before the calls below, for the events of the two that come in there
            SDL_WindowFlags flags = _sdl.GetFlags(old);
            bool takesFocus = (flags & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0, maximised = takesFocus && (flags & SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0;

            if (maximised)
            {
                _sdl.RestoreWindow(old); // SDL tells the normal place in no other way
            }

            _sdl.GetPosition(old, out int x, out int y);
            _sdl.GetSizeInPoints(old, out int width, out int height);
            _sdl.GetMinimumSize(old, out int minimumWidth, out int minimumHeight);
            _sdl.SetMinimumSize(next, minimumWidth, minimumHeight);
            _sdl.SetPosition(next, x, y); // before the size too: a display of another scale changes that
            _sdl.SetSizeInPoints(next, width, height);
            _sdl.SetPosition(next, x, y);

            if (maximised)
            {
                _sdl.MaximizeWindow(next);
            }
            else if ((flags & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0)
            {
                _sdl.MinimizeWindow(next);
            }

            _sdl.StartTextInput(next);

            if ((flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) == 0)
            {
                // the new one first, so that the system gives the focus to no other program between the two
                string activates = _sdl.GetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN);
                if (!takesFocus) _sdl.OverrideHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
                _sdl.ShowWindow(next);
                if (!takesFocus) _sdl.OverrideHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, activates);
                _sdl.HideWindow(old);
            }
        }

        /// <summary>For the event pump: SDL reported another size. Always passed on. FNA drops it on a window without the focus,
        /// and the back buffer then keeps the old size.</summary>
        public void Resized() => RaiseClientSizeChanged();

        /// <summary>Destroys the window. A step of its own, only after <see cref="Graphics.GfxHost.Dispose"/>: the device
        /// draws into this window, and with SDL_GPU the other order can crash the next window's creation.</summary>
        public void Dispose()
        {
            if (_handle == IntPtr.Zero)
            {
                return;
            }

            // some window managers would minimise it first
            _sdl.OverrideHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0");
            _sdl.DestroyWindow(_handle);
            _handle = IntPtr.Zero;
        }

        /// <summary>Destroys the window before it was ever shown, for a start with another backend: changes no hint.</summary>
        public void Discard()
        {
            _sdl.DestroyWindow(_handle);
            _handle = IntPtr.Zero;
        }

        private bool Has(SDL_WindowFlags flag) => (_sdl.GetFlags(_handle) & flag) != 0;

        // FNA's rule: the title of the program, else its name
        internal static string DefaultTitle()
        {
            Assembly program = Assembly.GetEntryAssembly();
            string title = program?.GetCustomAttribute<AssemblyTitleAttribute>()?.Title;

            return string.IsNullOrEmpty(title) ? program?.GetName().Name ?? "" : title;
        }
    }
}
