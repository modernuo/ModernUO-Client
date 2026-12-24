// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO.Graphics.Fna
{
    // Before there is a device: FNA3D and SDL read their settings with SDL_GetHint, which falls back to the environment.
    public sealed unsafe partial class FnaHost
    {
        private const string DriverVariable = "FNA3D_FORCE_DRIVER", HighDpiVariable = "FNA_GRAPHICS_ENABLE_HIGHDPI";

        /// <summary>First of all, before the window exists.</summary>
        public static void PrepareProcess(bool highDpi)
        {
            if (highDpi)
            {
                SetNativeSetting(HighDpiVariable, "1");
            }

            // NOTE: this is a workaroud to fix d3d11 on windows 11 + scale windows
            SetNativeSetting("FNA3D_D3D11_FORCE_BITBLT", "1");
            SetNativeSetting("FNA3D_BACKBUFFER_SCALE_NEAREST", "1");
            SetNativeSetting("FNA3D_OPENGL_FORCE_COMPATIBILITY_PROFILE", "1");
            SetNativeSetting(SDL.SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH, "1");
        }

        /// <summary>
        /// Starts FNA's platform: SDL's video and gamepads, FNA's hints, its log callbacks in FNA3D, the end of SDL at the end
        /// of the process. For a window of ours, on its thread; FNA's game does the same by itself. After <see
        /// cref="FnaDllMap.Init"/>, <see cref="FnaLog.Listen"/> and all settings (on Windows, SDL copies the environment at its
        /// first use); before <see cref="FnaLog.ListenForLostDevice"/>, <see cref="PrepareWindow"/> and the window. A second
        /// call does nothing.
        /// </summary>
        public static void StartPlatform()
        {
            _ = GraphicsAdapter.Adapters; // asks the platform, whose static constructor is the start
            PlatformStarted = true;
        }

        internal static bool PlatformStarted { get; private set; }

        /// <summary>What FNA's game tells the user when the PC lacks what it needs; null for any other error.</summary>
        public static string MissingHardware(Exception error) => error switch
        {
            NoSuitableGraphicsDeviceException => NoGraphicsDevice(error.Message),
            Microsoft.Xna.Framework.Audio.NoAudioHardwareException =>
                "Could not find a suitable audio device.  Verify that a sound card is\ninstalled, and check the driver properties to make sure it is not disabled.",
            _ => null
        };

        public static string NoGraphicsDevice(string reason) => $"Could not find a suitable graphics device. More information:\n\n{reason}";

        /// <summary>A setting for FNA, FNA3D or SDL. A variable the user set outside still wins for native code outside
        /// Windows.</summary>
        public static void SetNativeSetting(string name, string value) => SetNativeSetting(name, value, FnaDllMap.Os);

        /// <param name="os">As <see cref="FnaDllMap.FileName"/> takes it.</param>
        internal static void SetNativeSetting(string name, string value, string os)
        {
            // FNA's C# and this class read .NET's copy
            Environment.SetEnvironmentVariable(name, value);

            if (NeedsHint(name, value, os))
            {
                // normal priority: refused when the user's environment has the variable
                SDL.SDL_SetHint(name, value);
            }
        }

        /// <summary>Whether native code gets the setting as an SDL hint. Outside Windows, .NET's SetEnvironmentVariable does not
        /// reach the process environment, which is what SDL and FNA3D read.</summary>
        /// <remarks>Never on Windows. SDL there reads a copy of the environment made at its first use, so what is written after the
        /// renderer probe does not reach it; that is left as it has been.</remarks>
        internal static bool NeedsHint(string name, string value, string os) =>
            os != "windows" && name switch
            {
                SDL.SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH or "FNA3D_BACKBUFFER_SCALE_NEAREST" => true,
                // macOS has Metal only, and FNA3D picks it itself
                "SDL_GPU_DRIVER" => os == "linux",
                // the one value that changes what FNA3D picks: it tries SDL_GPU (Vulkan, Metal) first by itself, and forced, it
                // no longer falls back to OpenGL. D3D11 is Windows only
                DriverVariable => string.Equals(value, "OpenGL", StringComparison.OrdinalIgnoreCase),
                // FNA3D_D3D11_FORCE_BITBLT: Windows only. FNA3D_OPENGL_FORCE_COMPATIBILITY_PROFILE: macOS has core or legacy 2.1
                // only, and SDL's default context is that 2.1 (on Linux too, where asking for a profile takes another path to it).
                // FNA_GRAPHICS_ENABLE_HIGHDPI: only FNA's C# reads it
                _ => false
            };

        /// <summary>Also when the user set the variable outside.</summary>
        // https://github.com/FNA-XNA/FNA/wiki/7:-FNA-Environment-Variables#fna_graphics_enable_highdpi
        public static bool HighDpi => Environment.GetEnvironmentVariable(HighDpiVariable) == "1";

        /// <summary>The driver the device will be made with; null: FNA3D's own order. The user can set the variable outside.</summary>
        public static string ForcedDriver
        {
            get => Environment.GetEnvironmentVariable(DriverVariable);
            set => SetNativeSetting(DriverVariable, value);
        }

        /// <summary>Whether FNA3D's SDL_GPU driver can run here.</summary>
        public static bool ProbeSdlGpu(out string reason)
        {
            string backend = Environment.GetEnvironmentVariable("SDL_GPU_DRIVER");

            if (string.IsNullOrEmpty(backend))
            {
                backend = "vulkan";
            }

            // SDL_GPU's Vulkan check loads the Vulkan loader through the video subsystem. FNA's own SDL_Init comes later
            // (FNAPlatform), so init it for the probe only and quit again: FNA then initialises video as it always did.
            if (!SDL.SDL_InitSubSystem(SDL.SDL_InitFlags.SDL_INIT_VIDEO))
            {
                return Fail(out reason, $"SDL video init failed: {SDL.SDL_GetError()}");
            }

            try
            {
                // MojoShader gives FNA's effects only SPIR-V on SDL_GPU, so FNA3D's SDL_GPU driver works only on Vulkan
                if (!SDL.SDL_GPUSupportsShaderFormats(SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, backend))
                {
                    return Fail(out reason, $"no SDL_GPU {backend} device for SPIR-V shaders ({ErrorOr("no Vulkan driver")})");
                }

                // the same properties FNA3D's SDL_GPU driver checks in PrepareWindowAttributes and creates its device with
                // (SDLGPU_INTERNAL_FillProperties): SPIR-V only, no optional features, hardware Vulkan only
                uint props = SDL.SDL_CreateProperties();

                try
                {
                    SDL.SDL_SetStringProperty(props, "SDL.gpu.device.create.name", backend);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.debugmode", false);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.preferlowpower", SDL.SDL_GetHintBoolean("FNA3D_PREFER_LOW_POWER", false));
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.shaders.spirv", true);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.feature.clip_distance", false);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.feature.depth_clamping", false);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.feature.indirect_draw_first_instance", false);
                    SDL.SDL_SetBooleanProperty(props, "SDL.gpu.device.create.vulkan.requirehardwareacceleration", true);

                    if (!SDL.SDL_GPUSupportsProperties(props))
                    {
                        return Fail(out reason, $"SDL_GPU {backend} does not support FNA3D's device properties ({ErrorOr("no suitable device")})");
                    }
                }
                finally
                {
                    SDL.SDL_DestroyProperties(props);
                }

                reason = null;

                return true;
            }
            finally
            {
                SDL.SDL_QuitSubSystem(SDL.SDL_InitFlags.SDL_INIT_VIDEO);
            }
        }

        private static string ErrorOr(string fallback)
        {
            string e = SDL.SDL_GetError();

            return string.IsNullOrEmpty(e) ? fallback : e;
        }

        private static bool Fail(out string reason, string why)
        {
            reason = why;

            return false;
        }

        /// <summary>The driver to use when SDL_GPU can't run: D3D11 on Windows when a hardware feature level 10.0+ device
        /// exists (what FNA3D's D3D11 driver requires), else OpenGL.</summary>
        public static string FallbackDriver() => OperatingSystem.IsWindows() && D3D11Available() ? "D3D11" : "OpenGL";

        private static bool D3D11Available()
        {
            if (!NativeLibrary.TryLoad("d3d11.dll", out IntPtr module))
            {
                return false;
            }

            try
            {
                if (!NativeLibrary.TryGetExport(module, "D3D11CreateDevice", out IntPtr fn))
                {
                    return false;
                }

                // D3D11CreateDevice(adapter, D3D_DRIVER_TYPE_HARDWARE, software, flags, levels, count, D3D11_SDK_VERSION,
                // ppDevice, pFeatureLevel, ppContext); null out-pointers = only test that a device could be created
                var create = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, uint, int*, uint, uint, IntPtr, int*, IntPtr, int>)fn;
                int* levels = stackalloc int[] { 0xb100, 0xb000, 0xa100, 0xa000 };
                int level = 0;
                int hr = create(IntPtr.Zero, 1, IntPtr.Zero, 0, levels, 4, 7, IntPtr.Zero, &level, IntPtr.Zero);

                return hr >= 0;
            }
            finally
            {
                NativeLibrary.Free(module);
            }
        }
    }
}
