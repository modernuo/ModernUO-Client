// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.Gles;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Host
{
    /// <summary>own_window: our window, our event pump and our loop. The backend only draws; FNA plays the sound unless sdl_audio is on.</summary>
    internal sealed class SdlGameHost : IGameHost, IPumpTarget
    {
        private readonly IHostedGame _game;
        private readonly ISdlWindowApi _sdl;
        private readonly SdlHostWindow _window;
        private readonly EventPump _pump;
        private readonly Func<long> _ticks;
        private readonly Action _serveSound;
        private FrameClock _clock;
        private bool _started, _unloads, _disposed;

        // cleared by the end only, and never set again: Exit can come from inside the pump, which then still says true
        private bool _running = true;
        private bool _suppressed, _active, _mouseVisible;

        /// <summary>Starts the platform and makes the hidden window. The device follows when the game runs.</summary>
        public SdlGameHost(IHostedGame game, bool vsync, bool mailbox, bool highDpi, Action serveSound = null,
            GraphicsBackend backend = GraphicsBackend.Fna) : this(game, new SdlWindowApi(), () =>
        {
            FnaHost.StartPlatform(); // SDL's video, the end of SDL and FNA's sound: with every backend while FNA is in the program

            return (backend == GraphicsBackend.Gles ? StartGles(vsync) : null) ?? new FnaHost(vsync, mailbox);
        }, highDpi, serveSound: serveSound, startAgain: backend == GraphicsBackend.Fna ? null : (driver, reason) =>
        {
            RendererStartup.RefuseBackend(DriverRefused, driver, reason);

            return new FnaHost(vsync, mailbox);
        })
        {
        }

        private const string DriverRefused = "The graphics driver of this PC does not offer what it needs (OpenGL ES 3.0).";

        // after the platform: SDL has copied the environment by then, with FNA3D's settings in it
        private static GfxHost StartGles(bool vsync)
        {
            if (GlesHost.TryProbe(out string driver, out string reason))
            {
                return new GlesHost(vsync, static text => Log.Warn(text), Images.SavePng);
            }

            RendererStartup.RefuseBackend(DriverRefused, driver, reason);

            return null;
        }

        /// <param name="startGraphics">Starts the platform too.</param>
        /// <param name="events">SDL's when null, as with the other two.</param>
        /// <param name="ticks">See <see cref="FrameClock"/>.</param>
        /// <param name="startAgain">Makes the host to go on with when the window or the first one refuses, from the driver (""
        /// when it is not known) and the reason; null: that ends the start.</param>
        /// <param name="serveSound">What <see cref="ServeSound"/> calls; null for a game without sound.</param>
        internal SdlGameHost(IHostedGame game, ISdlWindowApi sdl, Func<GfxHost> startGraphics, bool highDpi, ISdlEvents events = null,
            Func<long> ticks = null, Action serveSound = null, Func<string, string, GfxHost> startAgain = null)
        {
            (_game, _sdl) = (game, sdl);
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException; // after the client's own, which writes crash.txt
            Graphics = startGraphics();

            try
            {
                _window = new SdlHostWindow(sdl, Graphics.PrepareWindow(), highDpi);
                Graphics.BindWindow(_window.Handle);
            }
            catch (InvalidOperationException e) when (startAgain != null && Graphics is not FnaHost)
            {
                string driver = Graphics.DriverName is { } name ? $"{Graphics.AdapterName}, {name}" : ""; // gone after the next line
                Graphics.Dispose(); // the context before its window
                _window?.Discard();
                Graphics = startAgain(driver, e.Message);
                _window = new SdlHostWindow(sdl, Graphics.PrepareWindow(), highDpi);
                Graphics.BindWindow(_window.Handle);
            }

            _pump = new EventPump(events ?? new SdlEvents(_window), this);
            _ticks = ticks ?? SystemTicks();
            _serveSound = serveSound;
        }

        private static Func<long> SystemTicks()
        {
            Stopwatch watch = Stopwatch.StartNew();

            return () => watch.Elapsed.Ticks;
        }

        public HostWindow Window => _window;
        public GfxHost Graphics { get; }
        public bool OwnsWindow => true;
        public bool HighDpi => _window.HighDpi;
        public bool IsActive => _active;

        public bool IsMouseVisible
        {
            get => _mouseVisible;
            set
            {
                if (_mouseVisible == value)
                {
                    return;
                }

                _mouseVisible = value;

                if (value)
                {
                    _sdl.ShowCursor();
                }
                else
                {
                    _sdl.HideCursor();
                }
            }
        }

        public void Run()
        {
            Start();
            _window.Show(); // the client's event filter is in place since Initialize, so it sees what this brings
            SetActive(true); // before the system says so
            _clock = new FrameClock(_ticks); // the time of the loading does not count
            Loop();
        }

        /// <summary>The turns until the end.</summary>
        internal void Loop()
        {
            while (_running)
            {
                if (RunFrame())
                {
                    _game.Wait();
                }
            }

            _game.Exiting();
        }

        private void Start()
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _game.Initialize();
            _unloads = true; // also when the load fails
            _game.Load();
        }

        /// <inheritdoc/>
        /// <remarks>Without <see cref="Run"/>, the first one starts the game, on a hidden window.</remarks>
        public bool RunFrame()
        {
            Start();
            _clock ??= new FrameClock(_ticks);
            FrameTime time = _clock.Advance(); // before the pump, as FNA: the time in the event filter belongs to the next turn

            if (_running && !_pump.Pump())
            {
                _running = false; // the window was closed: this turn is finished, with its picture
            }

            _game.Update(time);

            if (_suppressed)
            {
                _suppressed = false; // only here: Exit from inside the pump has set it before Update

                return _running;
            }

            if (!_game.BeginFrame())
            {
                return false;
            }

            _game.Draw(time);
            _game.EndFrame();

            return _running;
        }

        public void SuppressDraw() => _suppressed = true;

        public void ServeSound() => _serveSound?.Invoke();

        public void StartTextInput() => _sdl.StartTextInput(_window.Handle);

        public void Exit()
        {
            _running = false;
            _suppressed = true;
        }

        void IPumpTarget.ActiveChanged(bool active) => SetActive(active);
        void IPumpTarget.WindowResized() => _window.Resized();
        void IPumpTarget.DisplayChanged() => _game.DisplayChanged();

        void IPumpTarget.Screensaver(bool allowed)
        {
            if (allowed)
            {
                _sdl.EnableScreenSaver();
            }
            else
            {
                _sdl.DisableScreenSaver();
            }
        }

        private void SetActive(bool active)
        {
            if (_active != active)
            {
                _active = active;
                _game.ActiveChanged(active);
            }
        }

        /// <summary>What draws, then the device, then the window. SDL itself ends with the process.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                if (_unloads)
                {
                    _game.Unload();
                }
            }
            finally
            {
                Graphics.Dispose(); // Unload has done it, if it came that far
                _window.Dispose();
                AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
            }
        }

        // also when the constructor failed, so before there is a window
        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs args) =>
            ShowMissingHardware(_sdl, _window, args.ExceptionObject as Exception);

        /// <summary>Tells the user when the PC lacks what the client needs; nothing for other errors.</summary>
        /// <param name="window">Null when it could not be made.</param>
        internal static void ShowMissingHardware(ISdlWindowApi sdl, HostWindow window, Exception exception)
        {
            string text = exception is WindowRefusedException ? SdlPlatform.NoGraphicsDevice(exception.Message) : FnaHost.MissingHardware(exception);

            if (text != null)
            {
                sdl.ShowError(window?.Title ?? SdlHostWindow.DefaultTitle(), text, window?.Handle ?? IntPtr.Zero);
            }
        }
    }
}
