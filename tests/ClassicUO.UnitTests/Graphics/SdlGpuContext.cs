// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ClassicUO.Graphics.SdlGpu;
using SDL3;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>A real SDL_GPU device for the tests and the pixel check: alone, or that of <see cref="SdlGpuHost"/> on a hidden
    /// window. One thread, one at a time.</summary>
    internal sealed unsafe class SdlGpuContext : IDisposable
    {
        internal const SDL_GPUShaderFormat Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;

        // Of the Direct3D 12 debug layer, and no error of the caller:
        private static readonly string[] _harmless =
        {
            "WinPixEventRuntime.dll is not available", // names for a debugger
            "D3D12 WARNING: Live ", "D3D12 WARNING: \tLive " // at the end, what a test did not dispose; FakeSdlGpu checks the device's own
        };

        private readonly SDL_LogOutputFunction _log, _oldLog;
        private readonly IntPtr _oldData;
        private readonly SDL_AssertionHandler _assert;

        /// <summary>Warnings and errors that SDL logged, those of the validation layers too, and its assertions, which would
        /// otherwise open a window.</summary>
        public readonly List<string> Messages = new();

        /// <summary>Of Direct3D 12's debug layer, for clears to another value than the target was made for.</summary>
        public int ClearWarnings { get; private set; }

        /// <summary>False: SDL found no validation layers for the debug mode; only its own checks and assertions work.</summary>
        public bool Validates { get; private set; } = true;

        /// <param name="debug">SDL's debug mode, with the validation layers of the driver if they are installed.</param>
        /// <param name="window">With the host and a hidden window, whose back buffer this then draws on.</param>
        /// <param name="formats">Of the shaders, without the host.</param>
        /// <param name="copies">See <see cref="SdlGpuHost.AlwaysCopies"/>: the back buffer can then be read at any time.</param>
        /// <param name="api">With a window: in place of SDL itself.</param>
        public SdlGpuContext(string driver, int width, int height, bool debug, bool window = false, SDL_GPUShaderFormat formats = Formats, bool copies = true, ISdlGpuApi api = null)
        {
            _log = (_, _, priority, message) =>
            {
                string text = Marshal.PtrToStringUTF8((IntPtr)message);

                if (text.Contains("Validation layers not found"))
                {
                    Validates = false;
                }
                else if (text.Contains("The clear values do not match those passed to resource creation")) // a clear could be faster
                {
                    ClearWarnings++;
                }
                else if (priority >= SDL_LogPriority.SDL_LOG_PRIORITY_WARN && !Array.Exists(_harmless, text.Contains))
                {
                    Messages.Add(text);
                }
            };
            _assert = (data, _) =>
            {
                Messages.Add("assertion: " + Marshal.PtrToStringUTF8((IntPtr)data->condition));

                return SDL_AssertState.SDL_ASSERTION_IGNORE;
            };
            SDL_GetLogOutputFunction(out _oldLog, out _oldData);
            SDL_SetLogOutputFunction(_log, IntPtr.Zero);
            SDL_SetAssertionHandler(_assert, IntPtr.Zero);
            SDL_SetLogPriorities(SDL_LogPriority.SDL_LOG_PRIORITY_WARN); // otherwise only the errors of the GPU part come

            try
            {
                // SDL finds the Vulkan driver through its video part, which makes no window
                if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO)) throw new InvalidOperationException(SDL_GetError());

                if (window)
                {
                    Window = SDL_CreateWindow("", width, height, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
                    if (Window == IntPtr.Zero) throw new InvalidOperationException(SDL_GetError());

                    Host = new SdlGpuHost(api ?? new SdlGpuApi(), driver, true, false, Messages.Add, (stream, _, _, pixels) => stream.Write(pixels)) { DebugMode = debug, AlwaysCopies = copies };
                    Host.PrepareWindow();
                    Host.BindWindow(Window);
                    SDL_SetLogPriorities(SDL_LogPriority.SDL_LOG_PRIORITY_WARN); // the host sets that of the GPU part
                    Device = (SdlGpuGfxDevice)Host.CreateDevice(Window, width, height, null);
                    Native = Host.Device;
#if CUO_DEVTOOLS
                    Device.Log = null; // Messages are errors, and a pipeline built during play is none
#endif

                    return;
                }

                Native = SDL_CreateGPUDevice(formats, debug, driver);
                if (Native == IntPtr.Zero) throw new InvalidOperationException(SDL_GetError());

                Device = new SdlGpuGfxDevice(new SdlGpuApi { Shaders = formats }, Native, width, height);
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        public IntPtr Native { get; }
        public SdlGpuGfxDevice Device { get; }

        /// <summary>Null without a window.</summary>
        public SdlGpuHost Host { get; }
        public IntPtr Window { get; }

        public void Dispose()
        {
            if (Host != null)
            {
                Host.Dispose();
            }
            else
            {
                Device?.Dispose();
                if (Native != IntPtr.Zero) SDL_DestroyGPUDevice(Native);
            }

            if (Window != IntPtr.Zero) SDL_DestroyWindow(Window);
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            SDL_ResetLogPriorities();
            SDL_SetLogOutputFunction(_oldLog, _oldData);
            SDL_SetAssertionHandler(null, IntPtr.Zero);
        }
    }
}
