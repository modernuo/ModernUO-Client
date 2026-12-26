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
        private readonly IntPtr _window, _context;

        /// <summary>What <see cref="GlesGfxDevice.CheckErrors"/> logged, and errors from making the device.</summary>
        public readonly List<string> Errors = new();

        /// <summary>This machine gives no OpenGL ES 3.0 context: the one reason to skip a test.</summary>
        public sealed class NoContextException : InvalidOperationException
        {
            public NoContextException(string message) : base(message) { }
        }

        /// <exception cref="NoContextException">No window or no context here; the message says why.</exception>
        public EsContext(int width, int height)
        {
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
            {
                throw new NoContextException("no display: " + SDL_GetError());
            }

            try
            {
                SDL_GL_ResetAttributes();

                foreach ((SDL_GLAttr attribute, int value) in new[]
                {
                    (SDL_GLAttr.SDL_GL_RED_SIZE, 8), (SDL_GLAttr.SDL_GL_GREEN_SIZE, 8), (SDL_GLAttr.SDL_GL_BLUE_SIZE, 8),
                    (SDL_GLAttr.SDL_GL_ALPHA_SIZE, 0), (SDL_GLAttr.SDL_GL_DOUBLEBUFFER, 1), (SDL_GLAttr.SDL_GL_DEPTH_SIZE, 24),
                    (SDL_GLAttr.SDL_GL_STENCIL_SIZE, 8), (SDL_GLAttr.SDL_GL_MULTISAMPLEBUFFERS, 0),
                    (SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3), (SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 0),
                    (SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, 4 /* ES */)
                })
                {
                    SDL_GL_SetAttribute(attribute, value);
                }

                _window = SDL_CreateWindow("test", width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_OPENGL);
                _context = _window == IntPtr.Zero ? IntPtr.Zero : SDL_GL_CreateContext(_window);

                if (_context == IntPtr.Zero)
                {
                    throw new NoContextException("no OpenGL ES context: " + SDL_GetError());
                }

                SDL_GL_SetSwapInterval(0);
                Device = new GlesGfxDevice(GlApi.Load(SDL_GL_GetProcAddress), GlesShaders.Load(), width, height);
#if CUO_DEVTOOLS
                Device.LogError = Errors.Add;
#endif
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        public GlesGfxDevice Device { get; }

        public void Present() => SDL_GL_SwapWindow(_window);

        public void Dispose()
        {
            Device?.Dispose();
            if (_context != IntPtr.Zero) SDL_GL_DestroyContext(_context);
            if (_window != IntPtr.Zero) SDL_DestroyWindow(_window);
            SDL_GL_ResetAttributes();
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
        }
    }
}
