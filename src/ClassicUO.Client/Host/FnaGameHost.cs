// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;

namespace ClassicUO.Host
{
    /// <summary>FNA's game: it owns the window, the events, the loop and the device, and passes its calls on.</summary>
    internal sealed class FnaGameHost : Microsoft.Xna.Framework.Game, IGameHost
    {
        private readonly IHostedGame _game;
        private readonly FnaWindow _window;
        private GameTime _time;
        private bool _suppressed;

        /// <summary>Starts FNA's platform and makes the hidden window. The device follows when the game runs.</summary>
        public FnaGameHost(IHostedGame game, bool vsync, bool mailbox)
        {
            _game = game;
            Graphics = new FnaHost(new GraphicsDeviceManager(this), vsync, mailbox);
            _window = new FnaWindow(base.Window); // listens after the manager, which resizes the device first
            IsFixedTimeStep = false;
            TargetElapsedTime = TimeSpan.FromMilliseconds(1000.0 / 250.0);
        }

        /// <summary>The backend on this window.</summary>
        public GfxHost Graphics { get; }

        HostWindow IGameHost.Window => _window;

        bool IGameHost.OwnsWindow => false;

        /// <summary>FNA turns the variable off when its window did not get it.</summary>
        bool IGameHost.HighDpi => FnaHost.HighDpi;

        bool IGameHost.RunFrame()
        {
            RunOneFrame();

            return false; // it has waited
        }

        void IGameHost.StartTextInput() => Microsoft.Xna.Framework.Input.TextInputEXT.StartTextInput();

        void IGameHost.SuppressDraw()
        {
            _suppressed = true;
            SuppressDraw();
        }

        void IGameHost.ServeSound() => base.Update(_time);

        protected override void Initialize()
        {
            _game.Initialize();
            base.Initialize(); // from here on the end of the device unloads; then LoadContent
        }

        protected override void LoadContent() => _game.Load();

        protected override void Update(GameTime gameTime)
        {
            _time = gameTime;
            _suppressed = false;
            _game.Update(Convert(gameTime));

            if (_suppressed)
            {
                _game.Wait();
            }
        }

        protected override bool BeginDraw() => _game.BeginFrame();

        protected override void Draw(GameTime gameTime) => _game.Draw(Convert(gameTime));

        protected override void EndDraw()
        {
            _game.EndFrame();
            _game.Wait();
        }

        protected override void OnActivated(object sender, EventArgs args)
        {
            base.OnActivated(sender, args);
            _game.ActiveChanged(true);
        }

        protected override void OnDeactivated(object sender, EventArgs args)
        {
            base.OnDeactivated(sender, args);
            _game.ActiveChanged(false);
        }

        protected override void OnExiting(object sender, EventArgs args) => _game.Exiting();

        protected override void UnloadContent() => _game.Unload();

        private static FrameTime Convert(GameTime time) => new(time.TotalGameTime, time.ElapsedGameTime);

        private sealed class FnaWindow : HostWindow
        {
            private readonly GameWindow _window;

            public FnaWindow(GameWindow window)
            {
                _window = window;
                _window.ClientSizeChanged += (_, _) => RaiseClientSizeChanged();
            }

            public override IntPtr Handle => _window.Handle;
            public override Rectangle ClientBounds => _window.ClientBounds;
            public override float DisplayScale => SDL3.SDL.SDL_GetWindowDisplayScale(Handle);

            /// <summary>FNA takes points for pixels.</summary>
            public override float PixelDensity => 1f;
            public override string Title { get => _window.Title; set => _window.Title = value; }
            public override bool AllowUserResizing { get => _window.AllowUserResizing; set => _window.AllowUserResizing = value; }

            public override void GetBackBufferSize(out int width, out int height)
            {
                Rectangle bounds = _window.ClientBounds;
                width = bounds.Width;
                height = bounds.Height;
            }

            /// <summary>Only centres a window that will get another size, for the reason in <see cref="SdlHostWindow.RequestSize"/>:
            /// FNA's manager sets the size with the change of the back buffer, and centres after it.</summary>
            public override void RequestSize(int pixelWidth, int pixelHeight)
            {
                const uint CentredOnDisplay = 0x2FFF0000; // SDL_WINDOWPOS_CENTERED_DISPLAY
                Rectangle bounds = _window.ClientBounds;
                bool fullscreen = (SDL3.SDL.SDL_GetWindowFlags(Handle) & SDL3.SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;

                if (!fullscreen && (bounds.Width != pixelWidth || bounds.Height != pixelHeight))
                {
                    int centred = (int)(CentredOnDisplay | SDL3.SDL.SDL_GetDisplayForWindow(Handle));
                    SDL3.SDL.SDL_SetWindowPosition(Handle, centred, centred);
                }
            }
        }
    }
}
