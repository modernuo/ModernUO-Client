// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Configuration;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Host;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>
    /// A change of the display scale on the real SDL and the real controller, with FNA's window and with ours: the window's size
    /// has to follow it once, whether SDL resizes the window itself (resizable ones since 3.4.22) or not. In a child process, on
    /// windows that are never shown. Nothing of the PC is changed: in the child only, Windows' DPI functions answer a DPI of the
    /// test, and the window gets Windows' messages from it.
    /// </summary>
    public sealed unsafe class WindowScaleChangeTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private const uint DisplayChange = 0x7E, DpiChanged = 0x2E0;

        private sealed class WindowsFactAttribute : FactAttribute
        {
            public WindowsFactAttribute() => Skip = !OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64
                ? "Windows x64 only" : FnaDllMap.TryLoadFna3d(out _) ? null : "the FNA3D native library is not next to the tests";
        }

        [WindowsFact]
        public void The_Size_Follows_The_Scale_Once_With_Our_Window() => RunChild(nameof(Ours));

        [WindowsFact]
        public void The_Size_Follows_The_Scale_Once_With_Fnas_Window() => RunChild(nameof(Fnas));

        private static void RunChild(string method) => Assert.Contains("scale changes done",
            ChildProcess.Run(typeof(WindowScaleChangeTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = "windows",
                ["SDL_VIDEODRIVER"] = "windows",
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = "none",
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, TimeSpan.FromMinutes(1)));

        internal static void Ours() => Walk((game, device) => new SdlGameHost(game, new SdlWindowApi(), () => new FnaHost(device, false, false), false));

        internal static void Fnas() => Walk((_, device) => new FnaWindowHost(new FnaHost(device, false, false)));

        // D: Windows tells SDL of the displays, and SDL sends its scale event. W: Windows tells the window its new DPI
        private static readonly string[] Orders =
        {
            "DW", "WD",
            "Dw", "wD", // w: the same, and SDL leaves the size alone, as before 3.4.22
            "D", // another system: there is no DPI of Windows
            "M", "mM" // to a second display, if the machine has one. M: with the new DPI, as a drag. m: before it
        };

        private static void Walk(Func<IHostedGame, FakeFnaHostDevice, IGameHost> create)
        {
            _displayDpi = _otherDpi = _windowDpi = 96;
            Replace("shcore.dll", "GetDpiForMonitor", (delegate* unmanaged<IntPtr, int, uint*, uint*, int>)&DpiForMonitor);
            Replace("user32.dll", "GetDpiForWindow", (delegate* unmanaged<IntPtr, uint>)&DpiForWindow);
            Replace("user32.dll", "AdjustWindowRectExForDpi", (delegate* unmanaged<int*, uint, int, uint, uint, int>)&Frame);

            FnaHost.StartPlatform();
            WindowParityTests.PrintFna3dsLog();
            Assert.Equal("windows", SDL_GetCurrentVideoDriver());
            Console.WriteLine(SDL_GetRevision());
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false };
            CUOEnviroment.NoMessageBox = true;
            var device = new FakeFnaHostDevice { WindowFlags = 0 };
            var controller = new GameController(game => create(game, device));
            ClassicUO.Client.UseForTests(controller);
            ((IHostedGame)controller).Initialize();
            IntPtr window = controller.Window.Handle;
            IntPtr hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, IntPtr.Zero);
            var wrong = new List<string>();
            uint* displays = (uint*)SDL_GetDisplays(out int count);
            SDL_Rect other = default;
            bool second = count > 1 && SDL_GetDisplayUsableBounds(displays[1], out other);
            Assert.True(SDL_GetDisplayUsableBounds(displays[0], out SDL_Rect first));
            _firstDisplay = MonitorFromPoint((uint)(first.x + 50) | (long)(first.y + 50) << 32, 2);

            foreach (string kind in new[] { "game", "login", "borderless", "maximised" })
            {
                foreach (string order in Orders)
                {
                    if (order.Contains('M') && !second)
                    {
                        Console.WriteLine($"{kind} {order}: one display only");

                        continue;
                    }

                    foreach (bool passThrough in new[] { false, true })
                    {
                        foreach ((uint from, uint to) in new[] { (96u, 144u), (144u, 96u), (120u, 96u) })
                        {
                            // to the first scale, as another change
                            SDL_RestoreWindow(window);
                            SDL_SetWindowBordered(window, true);
                            SDL_SetWindowPosition(window, first.x + 50, first.y + 50);
                            _otherDpi = from;
                            _windowDpi = order == "D" ? 0 : from;
                            SetDisplayDpi(hwnd, from);
                            Settle(controller, false);

                            (int width, int height) = kind == "login" ? (640, 480) : (800, 600);
                            controller.Window.AllowUserResizing = kind != "login";
                            SDL_SetWindowMinimumSize(window, At(640, from), At(480, from));
                            SDL_SetWindowBordered(window, kind != "borderless");
                            controller.SetWindowSize(At(width, from), At(height, from));

                            if (kind == "maximised")
                            {
                                SDL_MaximizeWindow(window); // a hidden window only keeps the flag
                            }

                            Assert.Equal((At(width, from), At(height, from)), Size(window));

                            if (passThrough)
                            {
                                Set(Get(controller, "_displaySettle"), "_passThrough", 1);
                            }

                            if (order.Contains('M'))
                            {
                                _otherDpi = to;
                                SendMessageW(hwnd, DisplayChange, 32, null); // SDL reads the second display's scale
                                Settle(controller, passThrough);

                                if (passThrough)
                                {
                                    Set(Get(controller, "_displaySettle"), "_passThrough", 1);
                                }
                            }

                            foreach (char step in order)
                            {
                                if (step == 'D')
                                {
                                    SetDisplayDpi(hwnd, to);
                                }
                                else if (step == 'm')
                                {
                                    Assert.NotEqual(0, SetWindowPos(hwnd, IntPtr.Zero, other.x + 50, other.y + 50, 0, 0, 0x15)); // no size, no focus
                                }
                                else if (step == 'M')
                                {
                                    SetWindowDpi(hwnd, from, to, (other.x + 50, other.y + 50));
                                    Assert.Equal(displays[1], SDL_GetDisplayForWindow(window));
                                }
                                else if (step == 'W')
                                {
                                    SetWindowDpi(hwnd, from, to);
                                }
                                else
                                {
                                    _windowDpi = to;
                                }
                            }

                            (int, int) bySdl = Size(window);
                            Settle(controller, passThrough);
                            SDL_GetWindowMinimumSize(window, out int minWidth, out int minHeight);
                            string line = $"{kind} {from * 100 / 96}->{to * 100 / 96} {order}{(passThrough ? " pass-through" : "")}: SDL {bySdl}, "
                                + $"then {Size(window)}, back buffer {(device.BackBufferWidth, device.BackBufferHeight)}, minimum {(minWidth, minHeight)}";
                            Console.WriteLine(line);
                            (int, int) wanted = (At(width, to), At(height, to));

                            if (Size(window) != wanted || (device.BackBufferWidth, device.BackBufferHeight) != wanted
                                || (minWidth, minHeight) != (At(640, to), At(480, to)))
                            {
                                wrong.Add($"{line}; wanted {wanted}");
                            }

                            Assert.True((SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0);
                        }
                    }
                }
            }

            SDL_free((IntPtr)displays);
            SDL_SetEventFilter(null, IntPtr.Zero);
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
            Console.WriteLine("scale changes done");
        }

        private static int At(int size, uint dpi) => (int)(size * dpi / 96);

        private static (int, int) Size(IntPtr window)
        {
            SDL_GetWindowSize(window, out int width, out int height);

            return (width, height);
        }

        // as if the displays had been quiet for the time of the settle
        private static void Settle(GameController controller, bool passThrough)
        {
            object settle = Get(controller, "_displaySettle");

            if (!passThrough)
            {
                Set(settle, "_lastChangeMs", Environment.TickCount64 - DisplaySettle.SettleMs);
            }

            typeof(GameController).GetMethod("DisplayGuardUpdate", Fields).Invoke(controller, null);
            Assert.False(((DisplaySettle)settle).Changing);
            Set(settle, "_passThrough", 0);
            Set(settle, "_lastSettleMs", long.MinValue / 2);
        }

        private static object Get(object target, string field) => target.GetType().GetField(field, Fields).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Fields).SetValue(target, value);

        private static void SetDisplayDpi(IntPtr hwnd, uint dpi)
        {
            _displayDpi = _otherDpi = dpi;
            SendMessageW(hwnd, DisplayChange, 32, null);
        }

        // with the rectangle Windows suggests: the whole window, scaled
        private static void SetWindowDpi(IntPtr hwnd, uint from, uint to, (int X, int Y)? at = null)
        {
            int* r = stackalloc int[4];
            Assert.NotEqual(0, GetWindowRect(hwnd, r));
            (int width, int height) = ((int)((r[2] - r[0]) * to / from), (int)((r[3] - r[1]) * to / from));
            (r[0], r[1]) = at ?? (r[0], r[1]);
            (r[2], r[3]) = (r[0] + width, r[1] + height);
            _windowDpi = to;
            SendMessageW(hwnd, DpiChanged, to | to << 16, r);
        }

        private static uint _displayDpi, _otherDpi, _windowDpi;
        private static IntPtr _firstDisplay;

        [UnmanagedCallersOnly]
        private static int DpiForMonitor(IntPtr monitor, int type, uint* x, uint* y)
        {
            *x = *y = monitor == _firstDisplay ? _displayDpi : _otherDpi;

            return 0;
        }

        [UnmanagedCallersOnly]
        private static uint DpiForWindow(IntPtr window) => _windowDpi;

        // the frame the window really has, which knows nothing of the DPI here
        [UnmanagedCallersOnly]
        private static int Frame(int* rect, uint style, int menu, uint exStyle, uint dpi) => AdjustWindowRectEx(rect, style, menu, exStyle);

        // a jump at the start of the function, in this process only
        private static void Replace(string library, string name, void* by)
        {
            byte* code = (byte*)NativeLibrary.GetExport(NativeLibrary.Load(library), name);
            Assert.NotEqual(0, VirtualProtect(code, 12, 0x40, out uint old));
            *(ushort*)code = 0xB848; // mov rax, by
            Unsafe.WriteUnaligned(code + 2, (ulong)by);
            *(ushort*)(code + 10) = 0xE0FF; // jmp rax
            VirtualProtect(code, 12, old, out _);
        }

        [DllImport("kernel32.dll")]
        private static extern int VirtualProtect(void* address, nuint size, uint protection, out uint old);

        [DllImport("user32.dll")]
        private static extern nint SendMessageW(IntPtr window, uint message, nuint wParam, void* lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(long point, uint flags);

        [DllImport("user32.dll")]
        private static extern int SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern int GetWindowRect(IntPtr window, int* rect);

        [DllImport("user32.dll")]
        private static extern int AdjustWindowRectEx(int* rect, uint style, int menu, uint exStyle);

        /// <summary>FNA's window as the old host has it, resized as FNA's manager does, without the device it would need.</summary>
        private sealed class FnaWindowHost : IGameHost
        {
            private readonly FnaGameHost _host = new(null, false, false);

            public FnaWindowHost(GfxHost graphics)
            {
                Graphics = graphics;
                Window = new Managed(((IGameHost)_host).Window, ((Microsoft.Xna.Framework.Game)_host).Window);
            }

            public HostWindow Window { get; }
            public GfxHost Graphics { get; }
            public bool OwnsWindow => false;
            public bool HighDpi => false;
            public bool IsActive => false;
            public bool IsMouseVisible { get; set; }
            public void Run() => throw new NotSupportedException();
            public bool RunFrame() => throw new NotSupportedException();
            public void SuppressDraw() { }
            public void ServeSound() { }
            public void StartTextInput() { }
            public void Exit() { }
            public void Dispose() => _host.Dispose();

            private sealed class Managed(HostWindow window, GameWindow fna) : HostWindow
            {
                public override IntPtr Handle => window.Handle;
                public override Rectangle ClientBounds => window.ClientBounds;
                public override float DisplayScale => window.DisplayScale;
                public override float PixelDensity => window.PixelDensity;
                public override string Title { get => window.Title; set => window.Title = value; }
                public override bool AllowUserResizing { get => window.AllowUserResizing; set => window.AllowUserResizing = value; }
                public override void GetBackBufferSize(out int width, out int height) => window.GetBackBufferSize(out width, out height);

                public override void RequestSize(int pixelWidth, int pixelHeight)
                {
                    // the manager has the adapter of the window's display by then
                    fna.BeginScreenDeviceChange(false);
                    fna.EndScreenDeviceChange($@"\\.\DISPLAY{Index(SDL_GetDisplayForWindow(Handle)) + 1}", pixelWidth, pixelHeight);
                }

                private static int Index(uint display)
                {
                    uint* displays = (uint*)SDL_GetDisplays(out int count);
                    int index = new Span<uint>(displays, count).IndexOf(display);
                    SDL_free((IntPtr)displays);

                    return index;
                }
            }
        }
    }
}
