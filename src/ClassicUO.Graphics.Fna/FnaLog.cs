// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Text;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>FNA's log and FNA3D's errors. They belong to the process, as FNA3D's own callbacks do.</summary>
    public static class FnaLog
    {
        /// <summary>
        /// FNALoggerEXT.LogInfo hook: FNA3D names the adapter it opened only in its own info log ("D3D11 Adapter:", "OpenGL
        /// Renderer:"); the line is kept for <see cref="FnaHost.AdapterName"/>.
        /// </summary>
        internal static volatile string Adapter;

        /// <summary>Before the game is made or <see cref="FnaHost.StartPlatform"/>, whose platform code hooks FNA3D's callbacks.</summary>
        /// <param name="error">Every error that <see cref="ListenForLostDevice"/> does not take. FNA throws after it returns, in
        /// a native callback, which NativeAOT turns into a fail-fast.</param>
        public static void Listen(Action<string> error)
        {
            FNALoggerEXT.LogError = error;
            FNALoggerEXT.LogInfo = Info;
        }

        /// <summary>After the game is made or <see cref="FnaHost.StartPlatform"/>. The handler gets a lost device that a native
        /// call reported and then returned from cleanly. It runs inside that call, on its thread: it may only record the
        /// loss.</summary>
        public static void ListenForLostDevice(Action<string> lost) => FnaErrorHook.Install(lost);

#if CUO_DEVTOOLS
        /// <summary>What FNA3D's D3D11 driver logs for a failed vertex buffer Map on a lost device.</summary>
        public const string LostInD3D11Map = "Could not map vertex buffer for writing! Error Code: The GPU device instance has been suspended. Use GetDeviceRemovedReason to determine the appropriate action. (0x887A0005)";

        /// <summary>What its SDL_GPU driver logs for a failed fence submit.</summary>
        public const string LostInSdlGpuSubmit = FnaErrorHook.SdlGpuSubmitFailed + "vkQueueSubmit VK_ERROR_DEVICE_LOST (simulated)";

        public static bool ListensForLostDevice => FnaErrorHook.Installed;

        /// <summary>Enters the installed error callback through its native entry point, as FNA3D does.</summary>
        public static unsafe void SimulateError(string message)
        {
            fixed (byte* p = Encoding.UTF8.GetBytes(message + "\0"))
            {
                ((delegate* unmanaged[Cdecl]<IntPtr, void>)FnaErrorHook.Error)((IntPtr)p);
            }
        }
#endif

        // every line goes to the console, as FNA does
        internal static void Info(string message)
        {
            if (message != null)
            {
                if (message.StartsWith("D3D11 Adapter: ", StringComparison.Ordinal))
                {
                    Adapter = message.Substring("D3D11 Adapter: ".Length);
                }
                else if (message.StartsWith("OpenGL Renderer: ", StringComparison.Ordinal))
                {
                    Adapter = message.Substring("OpenGL Renderer: ".Length);
                }
            }

            Console.WriteLine(message);
        }
    }
}
