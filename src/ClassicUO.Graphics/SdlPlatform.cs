// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using static SDL3.SDL;

namespace ClassicUO.Graphics
{
    /// <summary>
    /// The start of SDL for a backend without FNA, and the settings before it. The order: the native libraries' names (<see
    /// cref="NativeLibraries"/>), <see cref="PrepareProcess"/> and all other settings, then <see cref="Start"/>, then the window.
    /// On Windows SDL copies the environment at its first use, so a variable written later does not reach it.
    /// </summary>
    public static class SdlPlatform
    {
        internal const SDL_InitFlags Parts = SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_GAMEPAD;

        private const string HighDpiVariable = "FNA_GRAPHICS_ENABLE_HIGHDPI", DriverVariable = "FNA3D_FORCE_DRIVER";

        private static readonly Starter _starter = new(new SdlCalls());

        /// <summary>
        /// Starts SDL's video and gamepads with FNA's hints, and ends them with the process. On the window's thread. Does nothing
        /// when that is done already, by an earlier call or by FNA, which then ends SDL itself. A device of FNA does not need this
        /// call: FNA starts its platform. If it does so later than this, SDL counts both starts and ends with the second end.
        /// </summary>
        /// <exception cref="InvalidOperationException">SDL cannot start; a later call tries again.</exception>
        public static void Start() => _starter.Start();

        /// <summary>FNA's hints that matter to the client. FNA also has some for its command line, for phones (orientation) and
        /// for gamepad mappings and Steam's gamepads: the client reads no gamepad.</summary>
        internal static IEnumerable<(string Name, string Value)> Hints(string os, string videoDriver)
        {
            // where the mouse can be read outside the window: warping it is not turned into relative motion
            if (os is "windows" or "osx" || videoDriver == "x11")
            {
                yield return (SDL_HINT_MOUSE_EMULATE_WARP_WITH_RELATIVE, "0");
            }

            // a fullscreen window without the focus gets no events there, but would stay in front
            if (os == "windows")
            {
                yield return (SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "1");
            }

            yield return (SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        }

        /// <summary>First of all, before the window exists.</summary>
        public static void PrepareProcess(bool highDpi)
        {
            if (highDpi)
            {
                SetNativeSetting(HighDpiVariable, "1");
            }

            SetNativeSetting(SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH, "1");
        }

        /// <summary>Also when the user set the variable outside.</summary>
        // https://github.com/FNA-XNA/FNA/wiki/7:-FNA-Environment-Variables#fna_graphics_enable_highdpi
        public static bool HighDpi => Environment.GetEnvironmentVariable(HighDpiVariable) == "1";

        public static string NoGraphicsDevice(string reason) => $"Could not find a suitable graphics device. More information:\n\n{reason}";

        /// <summary>A setting for SDL, FNA or FNA3D. A variable the user set outside still wins for native code outside
        /// Windows.</summary>
        public static void SetNativeSetting(string name, string value) => SetNativeSetting(name, value, NativeLibraries.Os);

        /// <param name="os">As <see cref="NativeLibraries.FileName"/> takes it.</param>
        internal static void SetNativeSetting(string name, string value, string os)
        {
            // C# code reads .NET's copy
            Environment.SetEnvironmentVariable(name, value);

            if (NeedsHint(name, value, os))
            {
                // normal priority: refused when the user's environment has the variable
                SDL_SetHint(name, value);
            }
        }

        /// <summary>Whether native code gets the setting as an SDL hint. Outside Windows, .NET's SetEnvironmentVariable does not
        /// reach the process environment, which is what SDL and FNA3D read.</summary>
        /// <remarks>Never on Windows. SDL there reads a copy of the environment made at its first use, so what is written after the
        /// renderer probe does not reach it; that is left as it has been.</remarks>
        internal static bool NeedsHint(string name, string value, string os) =>
            os != "windows" && name switch
            {
                SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH or "FNA3D_BACKBUFFER_SCALE_NEAREST" => true,
                // macOS has Metal only, and FNA3D picks it itself
                "SDL_GPU_DRIVER" => os == "linux",
                // the one value that changes what FNA3D picks: it tries SDL_GPU (Vulkan, Metal) first by itself, and forced, it
                // no longer falls back to OpenGL. D3D11 is Windows only
                DriverVariable => string.Equals(value, "OpenGL", StringComparison.OrdinalIgnoreCase),
                // FNA3D_D3D11_FORCE_BITBLT: Windows only. FNA3D_OPENGL_FORCE_COMPATIBILITY_PROFILE: macOS has core or legacy 2.1
                // only, and SDL's default context is that 2.1 (on Linux too, where asking for a profile takes another path to it).
                // FNA_GRAPHICS_ENABLE_HIGHDPI: only C# code reads it
                _ => false
            };

        /// <summary>The start, on calls that a test can record.</summary>
        internal sealed class Starter(ISdlStart sdl)
        {
            private bool _started;

            public void Start()
            {
                if (_started || (sdl.WasInit(Parts) & Parts) == Parts)
                {
                    return;
                }

                sdl.SetMainReady(); // we do not use SDL's main

                if (!sdl.Init(Parts))
                {
                    throw new InvalidOperationException($"SDL cannot start: {sdl.Error}");
                }

                _started = true;
                sdl.AtExit(() => sdl.Quit(Parts));

                foreach ((string name, string value) in Hints(NativeLibraries.Os, sdl.VideoDriver))
                {
                    sdl.SetHint(name, value); // the user's own variable wins
                }
            }
        }

        internal interface ISdlStart
        {
            string Error { get; }
            string VideoDriver { get; }
            SDL_InitFlags WasInit(SDL_InitFlags parts);
            void SetMainReady();
            bool Init(SDL_InitFlags parts);
            void SetHint(string name, string value);
            void Quit(SDL_InitFlags parts);
            void AtExit(Action action);
        }

        private sealed class SdlCalls : ISdlStart
        {
            public string Error => SDL_GetError();
            public string VideoDriver => SDL_GetCurrentVideoDriver();
            public SDL_InitFlags WasInit(SDL_InitFlags parts) => SDL_WasInit(parts);
            public void SetMainReady() => SDL_SetMainReady();
            public bool Init(SDL_InitFlags parts) => SDL_Init(parts);
            public void SetHint(string name, string value) => SDL_SetHint(name, value);
            public void Quit(SDL_InitFlags parts) => SDL_QuitSubSystem(parts);
            public void AtExit(Action action) => AppDomain.CurrentDomain.ProcessExit += (_, _) => action();
        }
    }
}
