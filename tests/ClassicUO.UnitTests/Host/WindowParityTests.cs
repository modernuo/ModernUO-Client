// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Graphics.Fna;
using ClassicUO.Host;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>
    /// FNA's window behind the old host, and ours, through the same steps on the real SDL, in a child process. On SDL's dummy
    /// video driver, which needs no display and shows nothing, but knows no border and no "resizable"; for those also on
    /// Windows' own driver, with windows that are never shown. Pixel density 1 only. No graphics driver takes part, so neither
    /// window has flags of one.
    /// </summary>
    public sealed class WindowParityTests
    {
        private sealed class NativeFactAttribute : FactAttribute
        {
            public NativeFactAttribute(bool windows = false) => Skip = windows && !OperatingSystem.IsWindows() ? "Windows only"
                : FnaLibraries.TryLoadFna3d(out _) ? null : "the FNA3D native library is not next to the tests";
        }

        [NativeFact]
        public void The_Same_Steps_Give_The_Same_Window_As_Fnas() => RunChild(nameof(CompareOnDummy), "dummy");

        [NativeFact(windows: true)]
        public void The_Same_Steps_Give_The_Same_Hidden_Window_On_Windows() => RunChild(nameof(CompareHidden), "windows");

        private static void RunChild(string method, string videoDriver)
        {
            string output = ChildProcess.Run(typeof(WindowParityTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = videoDriver,
                ["SDL_VIDEODRIVER"] = videoDriver, // the old name, should the machine have it set
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = "none", // no such driver: FNA3D then gives no window flags
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, TimeSpan.FromMinutes(1));

            Assert.Contains("windows compared", output);
        }

        private sealed record Side(HostWindow Window, Action Show, Action<int, int> Request);

        // a hidden window first, then what shows it
        private static readonly (string Name, Action<Side> Do)[] HiddenSteps =
        {
            ("created", _ => { }),
            ("title", s => s.Window.Title = "ClassicUO - test"),
            ("empty title", s => s.Window.Title = ""),
            ("resizable", s => s.Window.AllowUserResizing = true),
            ("same size", s => s.Request(800, 480)),
            ("moved", s => SDL_SetWindowPosition(s.Window.Handle, 13, 17)),
            ("same size after a move", s => s.Request(800, 480)),
            ("smaller", s => s.Request(640, 400)),
            ("odd size", s => s.Request(641, 403)),
            ("moved again", s => SDL_SetWindowPosition(s.Window.Handle, -5, 30)),
            ("minimum size", s => SDL_SetWindowMinimumSize(s.Window.Handle, 700, 500)),
            ("below the minimum", s => s.Request(600, 300)),
            ("larger than the display", s => s.Request(3000, 2000)),
            // as the login scene: restore, then a size. A hidden window only keeps the flag (SDL puts the maximising off until it
            // is shown), and the dummy driver cannot maximise at all. A really maximised window would have to be shown
            ("maximised", s => SDL_MaximizeWindow(s.Window.Handle)),
            ("size when maximised", s => s.Request(760, 540)),
            ("restored", s => SDL_RestoreWindow(s.Window.Handle)),
            ("size when restored", s => s.Request(770, 530)),
            ("not resizable", s => s.Window.AllowUserResizing = false),
            ("size of a fixed window", s => s.Request(720, 520)),
            ("borderless", s => SDL_SetWindowBordered(s.Window.Handle, false)),
            ("size without border", s => s.Request(900, 600)),
            ("border back", s => SDL_SetWindowBordered(s.Window.Handle, true))
        };

        private static readonly (string Name, Action<Side> Do)[] ShownSteps =
        {
            ("shown", s => s.Show()),
            ("size when shown", s => s.Request(850, 550)),
            ("fullscreen from outside", s => SDL_SetWindowFullscreen(s.Window.Handle, true)),
            ("size in fullscreen", s => s.Request(800, 600)),
            ("out of fullscreen", s => SDL_SetWindowFullscreen(s.Window.Handle, false)),
            ("size after fullscreen", s => s.Request(810, 610))
        };

        /// <summary>In the child.</summary>
        internal static void CompareOnDummy() => Compare("dummy", HiddenSteps.Concat(ShownSteps).ToArray());

        /// <summary>In the child.</summary>
        internal static void CompareHidden()
        {
            string[] states = Compare("windows", HiddenSteps);

            Assert.Contains(states, state => state.Contains("resizable True"));
            Assert.Contains(states, state => state.Contains("borderless True"));
            Assert.Contains(states, state => state.Contains("maximised True"));
            Assert.All(states, state => Assert.Contains("hidden True", state));
        }

        private static string[] Compare(string videoDriver, (string, Action<Side>)[] steps)
        {
            FnaHost.StartPlatform();
            Assert.Equal(videoDriver, SDL_GetCurrentVideoDriver()); // before any window
            PrintFna3dsLog();

            string[] fnas = Fnas(steps);
            string[] ours = Ours(steps);
            Console.WriteLine(string.Join(Environment.NewLine, ours));

            Assert.Equal(steps.Length, ours.Length);
            Assert.Equal(fnas, ours);
            Assert.True(ours.Select(state => state.Split(": ")[1]).Distinct().Count() > steps.Length / 2, "the steps change too little");
            Console.WriteLine($"windows compared: {ours.Length} steps");

            return ours;
        }

        /// <summary>In a child without a graphics driver, after the start of the platform.</summary>
        internal static unsafe void PrintFna3dsLog()
        {
            // FNA throws on an error of FNA3D ("no driver"), through native code, which ends the process outside Windows
            Assert.True(FnaLibraries.TryLoadFna3d(out IntPtr fna3d));
            delegate* unmanaged[Cdecl]<IntPtr, void> print = &Print;
            ((delegate* unmanaged[Cdecl]<void*, void*, void*, void>)NativeLibrary.GetExport(fna3d, "FNA3D_HookLogFunctions"))(print, print, print);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Print(IntPtr message) => Console.WriteLine($"FNA3D: {Marshal.PtrToStringUTF8(message)}");

        private static string[] Fnas((string, Action<Side>)[] steps)
        {
            using var host = new FnaGameHost(null, false, false); // no callback comes before Run
            GameWindow fna = ((Microsoft.Xna.Framework.Game)host).Window;
            HostWindow window = ((IGameHost)host).Window;

            return Walk(new Side(window, () => SDL_ShowWindow(window.Handle), (width, height) =>
            {
                // what FNA's manager does for a new back buffer; it notes a fullscreen that came from outside
                fna.BeginScreenDeviceChange((SDL_GetWindowFlags(window.Handle) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0);
                fna.EndScreenDeviceChange(fna.ScreenDeviceName, width, height);
            }), steps);
        }

        private static string[] Ours((string, Action<Side>)[] steps)
        {
            SDL_EnableScreenSaver();
            SDL_ShowCursor(); // FNA's window turned both off
            using var window = new SdlHostWindow(new SdlWindowApi(), Flags(), false);

            return Walk(new Side(window, window.Show, window.RequestSize), steps);

            // the child has no driver on purpose: that is a refusal now, and the window needs no flags
            static ulong Flags()
            {
                try
                {
                    return new FnaHost(false, false).PrepareWindow();
                }
                catch (Exception e) when (FnaHost.MissingHardware(e) != null)
                {
                    return 0;
                }
            }
        }

        private static string[] Walk(Side side, (string Name, Action<Side> Do)[] steps) => steps.Select(step =>
        {
            step.Do(side);
            SDL_SyncWindow(side.Window.Handle);
            SDL_PumpEvents();

            return $"{step.Name}: {State(side.Window)}";
        }).ToArray();

        private static string State(HostWindow window)
        {
            IntPtr handle = window.Handle;
            SDL_GetWindowPosition(handle, out int x, out int y);
            SDL_GetWindowSize(handle, out int width, out int height);
            SDL_GetWindowMinimumSize(handle, out int minWidth, out int minHeight);
            window.GetBackBufferSize(out int backWidth, out int backHeight);
            SDL_WindowFlags flags = SDL_GetWindowFlags(handle);

            return $"{width}x{height} at {x},{y}, minimum {minWidth}x{minHeight}, flags {(ulong)flags:x}, " +
                $"title '{SDL_GetWindowTitle(handle)}' '{window.Title}', bounds {window.ClientBounds}, back buffer {backWidth}x{backHeight}, " +
                $"resizable {window.AllowUserResizing}, borderless {(flags & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) != 0}, " +
                $"maximised {(flags & SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0}, " +
                $"hidden {(flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0}, cursor {(bool)SDL_CursorVisible()}, screensaver {(bool)SDL_ScreenSaverEnabled()}";
        }
    }
}
