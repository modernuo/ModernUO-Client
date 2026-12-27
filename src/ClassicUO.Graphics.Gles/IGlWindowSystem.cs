// SPDX-License-Identifier: BSD-2-Clause

using System;
using SDL3;
using static SDL3.SDL;

namespace ClassicUO.Graphics.Gles
{
    /// <summary>What <see cref="GlesHost"/> needs of the window system, so that tests can refuse each step.</summary>
    internal interface IGlWindowSystem
    {
        /// <summary>What a window and its context are made with. They apply to every later window, also those of FNA, until
        /// <see cref="ResetAttributes"/>.</summary>
        void SetAttributes();
        void ResetAttributes();

        /// <returns>Zero when it is refused; then <see cref="Error"/>.</returns>
        IntPtr CreateHiddenWindow(int width, int height);
        void DestroyWindow(IntPtr window);

        /// <summary>Also makes it current.</summary>
        /// <param name="lossNotices">Asks for one that tells when it is lost. A driver may refuse that, or give one that does
        /// not tell.</param>
        /// <returns>Zero when it is refused; then <see cref="Error"/>.</returns>
        IntPtr CreateContext(IntPtr window, bool lossNotices);
        void DestroyContext(IntPtr context);
        IntPtr GetProc(string name);

        /// <summary>Of the back buffer of the current context; null when the driver does not say.</summary>
        int? DepthBits { get; }
        int? StencilBits { get; }
        /// <summary>The back buffer of the current context changes every colour to sRGB. Draws on it.</summary>
        bool EncodesSrgb { get; }

        bool SetSwapInterval(int interval);
        bool GetSwapInterval(out int interval);
        bool Swap(IntPtr window);

        /// <summary>The user's or the system's text for the last failure.</summary>
        string Error { get; }
        void ClearError();

        int DisplayCount { get; }
        string DisplayName(int index);
    }

    internal sealed unsafe class SdlGlWindowSystem : IGlWindowSystem
    {
        internal const int ProfileEs = 4; // SDL_GL_CONTEXT_PROFILE_ES

        public void SetAttributes()
        {
            SDL_GL_ResetAttributes();
            Set(SDL_GLAttr.SDL_GL_RED_SIZE, 8);
            Set(SDL_GLAttr.SDL_GL_GREEN_SIZE, 8);
            Set(SDL_GLAttr.SDL_GL_BLUE_SIZE, 8);
            Set(SDL_GLAttr.SDL_GL_ALPHA_SIZE, 0); // a window with alpha can show what is behind it
            Set(SDL_GLAttr.SDL_GL_DOUBLEBUFFER, 1);
            Set(SDL_GLAttr.SDL_GL_DEPTH_SIZE, 24);
            Set(SDL_GLAttr.SDL_GL_STENCIL_SIZE, 8);
            Set(SDL_GLAttr.SDL_GL_MULTISAMPLEBUFFERS, 0);
            Set(SDL_GLAttr.SDL_GL_FRAMEBUFFER_SRGB_CAPABLE, 0);
            Set(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
            Set(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 0);
            Set(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, ProfileEs);
        }

        private static void Set(SDL_GLAttr attribute, int value) => SDL_GL_SetAttribute(attribute, value);

        public void ResetAttributes() => SDL_GL_ResetAttributes();

        public IntPtr CreateHiddenWindow(int width, int height) =>
            SDL_CreateWindow("", width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_OPENGL);

        public void DestroyWindow(IntPtr window) => SDL_DestroyWindow(window);

        public IntPtr CreateContext(IntPtr window, bool lossNotices)
        {
            // Wayland, and X11 without the GLX extension for ES: SDL has loaded EGL with the window's making. On Windows SDL
            // may switch to EGL only inside SDL_GL_CreateContext: then egl is false here, EGL refuses the flag, and the host
            // asks again for a normal context.
            bool egl = SDL_EGL_GetCurrentDisplay() != IntPtr.Zero;
            Set(SDL_GLAttr.SDL_GL_CONTEXT_FLAGS, lossNotices && !egl ? RobustAccess : 0);
            Set(SDL_GLAttr.SDL_GL_CONTEXT_RESET_NOTIFICATION, lossNotices && !egl ? LoseContext : 0);

            if (!lossNotices || !egl)
            {
                return SDL_GL_CreateContext(window);
            }

            SDL_EGL_SetAttributeCallbacks(null, null, _eglNotices, IntPtr.Zero);

            try
            {
                return SDL_GL_CreateContext(window);
            }
            finally
            {
                SDL_EGL_SetAttributeCallbacks(null, null, null, IntPtr.Zero); // it applies to every later context
            }
        }

        private const int RobustAccess = 4, LoseContext = 1; // SDL_GL_CONTEXT_ROBUST_ACCESS_FLAG, SDL_GL_CONTEXT_RESET_LOSE_CONTEXT

        private static readonly SDL_EGLIntArrayCallback _eglNotices = EglNotices;

        // SDL (3.4.22) gives EGL its flags, which EGL refuses for ES, and not the reset attribute at all. So: the attributes of
        // EGL_EXT_create_context_robustness, robust access and a context that is lost at a reset, in a list that SDL frees.
        internal static IntPtr EglNotices()
        {
            ReadOnlySpan<int> attributes = [0x30BF, 1, 0x3138, 0x31BF, 0x3038];
            IntPtr list = SDL_malloc((nuint)(attributes.Length * sizeof(int)));

            if (list != IntPtr.Zero)
            {
                attributes.CopyTo(new Span<int>((void*)list, attributes.Length));
            }

            return list; // zero: SDL refuses the context, and a normal one is asked for
        }

        public void DestroyContext(IntPtr context) => SDL_GL_DestroyContext(context);
        public IntPtr GetProc(string name) => SDL_GL_GetProcAddress(name);

        public int? DepthBits => Get(SDL_GLAttr.SDL_GL_DEPTH_SIZE);
        public int? StencilBits => Get(SDL_GLAttr.SDL_GL_STENCIL_SIZE);

        // looked at, because the driver's answer is no use: NVIDIA says sRGB of a back buffer that keeps what is written
        public bool EncodesSrgb
        {
            get
            {
                var clearColour = (delegate* unmanaged<float, float, float, float, void>)GetProc("glClearColor");
                var clear = (delegate* unmanaged<uint, void>)GetProc("glClear");
                var read = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)GetProc("glReadPixels");

                if (clearColour == null || clear == null || read == null)
                {
                    return false; // GlApi names what is missing
                }

                uint pixel = 0;
                clearColour(0.5f, 0.5f, 0.5f, 1);
                clear(Gl.COLOR_BUFFER_BIT);
                read(0, 0, 1, 1, Gl.RGBA, Gl.UNSIGNED_BYTE, &pixel);

                return ReadsAsSrgb(pixel);
            }
        }

        // half grey cleared and read back: 188 instead of 128. A driver that gives nothing of a hidden window is not refused
        internal static bool ReadsAsSrgb(uint pixel) => (pixel & 0xFF) is > 160 and < 210;

        private static int? Get(SDL_GLAttr attribute) => SDL_GL_GetAttribute(attribute, out int value) ? value : null;

        public bool SetSwapInterval(int interval) => SDL_GL_SetSwapInterval(interval);
        public bool GetSwapInterval(out int interval) => SDL_GL_GetSwapInterval(out interval);
        public bool Swap(IntPtr window) => SDL_GL_SwapWindow(window);
        public string Error => SDL_GetError();
        public void ClearError() => SDL_ClearError();

        public int DisplayCount
        {
            get
            {
                SDL_free(SDL_GetDisplays(out int count));

                return count;
            }
        }

        public string DisplayName(int index)
        {
            IntPtr list = SDL_GetDisplays(out int count);

            try
            {
                return index >= 0 && index < count ? SDL_GetDisplayName(((uint*)list)[index]) : null;
            }
            finally
            {
                SDL_free(list);
            }
        }
    }
}
