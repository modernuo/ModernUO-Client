// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ClassicUO.Graphics.SdlGpu;
using SDL3;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>A real SDL_GPU device without a window, for the tests and the pixel check. One thread, one at a time.</summary>
    internal sealed unsafe class SdlGpuContext : IDisposable
    {
        internal const SDL_GPUShaderFormat Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;

        // Of the Direct3D 12 debug layer, and no error of the caller:
        private static readonly string[] _harmless =
        {
            "WinPixEventRuntime.dll is not available", // names for a debugger
            "The clear values do not match those passed to resource creation", // a clear could be faster
            "D3D12 WARNING: Live ", "D3D12 WARNING: \tLive " // at the end, what a test did not dispose; FakeSdlGpu checks the device's own
        };

        private readonly SDL_LogOutputFunction _log, _oldLog;
        private readonly IntPtr _oldData;
        private readonly SDL_AssertionHandler _assert;

        /// <summary>Warnings and errors that SDL logged, those of the validation layers too, and its assertions, which would
        /// otherwise open a window.</summary>
        public readonly List<string> Messages = new();

        /// <summary>False: SDL found no validation layers for the debug mode; only its own checks and assertions work.</summary>
        public bool Validates { get; private set; } = true;

        /// <param name="debug">SDL's debug mode, with the validation layers of the driver if they are installed.</param>
        public SdlGpuContext(string driver, int width, int height, bool debug)
        {
            _log = (_, _, priority, message) =>
            {
                string text = Marshal.PtrToStringUTF8((IntPtr)message);

                if (text.Contains("Validation layers not found"))
                {
                    Validates = false;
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

                Native = SDL_CreateGPUDevice(Formats, debug, driver);
                if (Native == IntPtr.Zero) throw new InvalidOperationException(SDL_GetError());

                Device = new SdlGpuGfxDevice(new SdlGpuApi(), Native, width, height);
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        public IntPtr Native { get; }
        public SdlGpuGfxDevice Device { get; }

        public void Dispose()
        {
            Device?.Dispose();
            if (Native != IntPtr.Zero) SDL_DestroyGPUDevice(Native);
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            SDL_ResetLogPriorities();
            SDL_SetLogOutputFunction(_oldLog, _oldData);
            SDL_SetAssertionHandler(null, IntPtr.Zero);
        }
    }
}
