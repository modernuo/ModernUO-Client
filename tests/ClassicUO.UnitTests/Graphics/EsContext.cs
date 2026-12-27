// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Graphics.Gles;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// A hidden window with an OpenGL ES 3.0 context of the driver, for the tests and the pixel check. One thread; it stays
    /// current until it is disposed.
    /// </summary>
    internal sealed class EsContext : IDisposable
    {
        private readonly IntPtr _window;
        private readonly GlesHost _host;

        /// <summary>What the host and <see cref="GlesGfxDevice.CheckErrors"/> logged.</summary>
        public readonly List<string> Errors = new();

        /// <summary>This machine gives no OpenGL ES 3.0 context: the one reason to skip a test.</summary>
        public sealed class NoContextException : InvalidOperationException
        {
            public NoContextException(string message) : base(message) { }
        }

        /// <exception cref="NoContextException">No window or no context here; the message says why.</exception>
        public EsContext(int width, int height, bool vsync = false)
        {
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
            {
                throw new NoContextException("no display: " + SDL_GetError());
            }

            _host = new GlesHost(vsync, Errors.Add, null);

            try
            {
                var flags = (SDL_WindowFlags)_host.PrepareWindow();
                _window = SDL_CreateWindow("test", width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_RESIZABLE | flags);

                if (_window == IntPtr.Zero)
                {
                    throw new NoContextException("no window for OpenGL ES: " + SDL_GetError());
                }

                try { _host.BindWindow(_window); }
                catch (InvalidOperationException e) { throw new NoContextException(e.Message); }

                Device = (GlesGfxDevice)_host.CreateDevice(_window, width, height, null);
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        public GlesGfxDevice Device { get; }
        public GlesHost Host => _host;
        public IntPtr Window => _window;

        public void Present() => SDL_GL_SwapWindow(_window);

        public void Dispose()
        {
            _host.Dispose();
            if (_window != IntPtr.Zero) SDL_DestroyWindow(_window);
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        }
    }
}
