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
        private const uint DisplayChange = 0x7E, DpiChanged = 0x2E0, WindowPosChanged = 0x47;
        private const string RealDpisDiffer = "the displays really have different scales, so Windows sends messages of its own";

        private sealed class TwoDisplaysFactAttribute : WindowsFactAttribute
        {
            public TwoDisplaysFactAttribute() => Skip ??= !FindPair(out _, out _) ? "no two displays of 1900x1150 side by side"
                : _realDpisDiffer ? RealDpisDiffer : null;
        }

        private class WindowsFactAttribute : FactAttribute
        {
            public WindowsFactAttribute() => Skip = !OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64
                ? "Windows x64 only" : !FnaLibraries.TryLoadFna3d(out _) ? "the FNA3D native library is not next to the tests"
                : DisplayIsSmall() ? "the client clamps to the display, and 1200x900 with frame and taskbar need 1240x1040" : null;

            // the first display, in its own pixels whatever this process knows of DPI
            private static bool DisplayIsSmall()
            {
                const int DesktopHeight = 117, DesktopWidth = 118;
                IntPtr screen = GetDC(IntPtr.Zero);
                bool small = GetDeviceCaps(screen, DesktopWidth) < 1240 || GetDeviceCaps(screen, DesktopHeight) < 1040;
                ReleaseDC(IntPtr.Zero, screen);

                return small;
            }
        }

        [WindowsFact]
        public void The_Size_Follows_The_Scale_Once_With_Our_Window() => RunChild(nameof(Ours));

        [WindowsFact]
        public void The_Size_Follows_The_Scale_Once_With_Fnas_Window() => RunChild(nameof(Fnas));

        [TwoDisplaysFact]
        public void A_Window_Between_Two_Displays_Keeps_The_Size_It_Was_Given_With_Our_Window() => RunChild(nameof(OursBetween));

        [TwoDisplaysFact]
        public void A_Window_Between_Two_Displays_Keeps_The_Size_It_Was_Given_With_Fnas_Window() => RunChild(nameof(FnasBetween));

        private static void RunChild(string method) => Assert.Contains("scale changes done",
            ChildProcess.Run(typeof(WindowScaleChangeTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = "windows",
                ["SDL_VIDEODRIVER"] = "windows",
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = "none",
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, TimeSpan.FromMinutes(1)));

        internal static void Ours() => Walk(OurHost);
        internal static void Fnas() => Walk(FnasHost);
        internal static void OursBetween() => Between(OurHost);
        internal static void FnasBetween() => Between(FnasHost);

        private static IGameHost OurHost(IHostedGame game, FakeFnaHostDevice device) =>
            new SdlGameHost(game, new SdlWindowApi(), () => new FnaHost(device, false, false), false);

        private static IGameHost FnasHost(IHostedGame game, FakeFnaHostDevice device) => new FnaWindowHost(new FnaHost(device, false, false));

        // D: Windows tells SDL of the displays, and SDL sends its scale event. W: Windows tells the window its new DPI
        private static readonly string[] Orders =
        {
            "DW", "WD",
            "DuW", "WuD", "WupD", // u: an Update between the two, p: the system moves the window a little
            "Due", // e: 1.5 s without a display event, and the window is never told
            "Dw", "wD", // w: the same, and SDL leaves the size alone, as before 3.4.22
            "D", // another system: there is no DPI of Windows
            "M", "mM" // to a second display, if the machine has one. M: with the new DPI, as a drag. m: before it
        };

        // the controller on a hidden window, with Windows' DPI functions replaced
        private static (GameController, FakeFnaHostDevice, IntPtr Window, IntPtr Hwnd) Start(Func<IHostedGame, FakeFnaHostDevice, IGameHost> create)
        {
            ReadDisplays(); // the real DPIs, before the functions are replaced
            _displayDpi = _otherDpi = _windowDpi = 96;
            _replaced = true;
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

            return (controller, device, window, hwnd);
        }

        private static void Walk(Func<IHostedGame, FakeFnaHostDevice, IGameHost> create)
        {
            (GameController controller, FakeFnaHostDevice device, IntPtr window, IntPtr hwnd) = Start(create);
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
                    if (order.Contains('M') && (!second || _realDpisDiffer))
                    {
                        Console.WriteLine($"{kind} {order}: skipped, {(second ? RealDpisDiffer : "one display only")}");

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
                                PassThrough(controller);
                            }

                            if (order.Contains('M'))
                            {
                                _otherDpi = to;
                                SendMessageW(hwnd, DisplayChange, 32, null); // SDL reads the second display's scale
                                Settle(controller, passThrough);

                                if (passThrough)
                                {
                                    PassThrough(controller);
                                }
                            }

                            foreach (char step in order)
                            {
                                if (step == 'D')
                                {
                                    SetDisplayDpi(hwnd, to);
                                }
                                else if (step == 'u')
                                {
                                    Update(controller);
                                }
                                else if (step == 'e')
                                {
                                    Assert.Equal((At(width, from), At(height, from)), Size(window)); // held until here
                                    Set(Get(controller, "_displaySettle"), "_lastChangeMs", Environment.TickCount64 - DisplaySettle.SettleMs);
                                }
                                else if (step == 'p')
                                {
                                    Assert.NotEqual(0, SetWindowPos(hwnd, IntPtr.Zero, first.x + 40, first.y + 40, 0, 0, 0x15));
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

        /// <summary>Windows gives a window the DPI of the display most of it is on, SDL later, at four fifths.</summary>
        private static void Between(Func<IHostedGame, FakeFnaHostDevice, IGameHost> create)
        {
            (GameController controller, FakeFnaHostDevice device, IntPtr window, IntPtr hwnd) = Start(create);
            Assert.True(FindPair(out var left, out var right));
            _firstDisplay = MonitorFromPoint((uint)(left.Usable.x + 50) | (long)(left.Usable.y + 50) << 32, 2);
            FollowDisplays(hwnd);
            int edge = right.Whole.x, top = left.Usable.y + 60;
            var wrong = new List<string>();

            void Begin(uint from, uint to, int width, int height, int x)
            {
                SDL_SetWindowBordered(window, true);
                controller.Window.AllowUserResizing = true;
                SDL_SetWindowMinimumSize(window, 1, 1);
                SDL_SetWindowPosition(window, left.Usable.x + 50, top);
                (_displayDpi, _otherDpi) = (from, to);
                _windowDpi = from;
                SendMessageW(hwnd, DisplayChange, 32, null);
                Settle(controller, false);
                SDL_SetWindowMinimumSize(window, 1, 1);
                controller.SetWindowSize(width, height);
                SDL_SetWindowPosition(window, x, top);
                Settle(controller, false);
                Assert.Equal(((width, height), from), (Size(window), _windowDpi));
            }

            void Check(string what, uint from, uint to, (int, int) wanted, (int, int)? place = null)
            {
                Settle(controller, false);
                SDL_GetWindowPosition(window, out int x, out int y);
                string line = $"{what} {from * 100 / 96}|{to * 100 / 96}: {Size(window)} at {(x, y)}, back buffer {(device.BackBufferWidth, device.BackBufferHeight)}";
                Console.WriteLine(line);

                if (Size(window) != wanted || (device.BackBufferWidth, device.BackBufferHeight) != wanted || (place ?? (x, y)) != (x, y))
                {
                    wrong.Add($"{line}; wanted {wanted}{(place is { } p ? $" at {p}" : "")}");
                }
            }

            foreach ((uint from, uint to) in new[] { (96u, 144u), (144u, 96u) })
            {
                (int, int) Scaled(int width, int height) => ((int)Math.Round((float)width * to / from), (int)Math.Round((float)height * to / from));

                // the login window at the right edge of its display: with the game's size most of it would be on the next one
                Begin(from, to, 640, 480, edge - 660);
                controller.SetWindowSize(1800, 1000);
                Check("login to game", from, to, (1800, 1000),
                    (left.Usable.x + (left.Usable.w - 1800) / 2, left.Usable.y + (left.Usable.h - 1000) / 2));

                Begin(from, to, 800, 600, edge - 820);
                controller.SetWindowBorderless(true);
                Check("borderless", from, to, (left.Whole.w, left.Whole.h), (left.Whole.x, left.Whole.y));
                controller.SetWindowBorderless(false);

                // the display's scale changes under a borderless window; then the border comes back
                Begin(from, to, 800, 600, left.Usable.x + 50);
                controller.SetWindowBorderless(true);
                Settle(controller, false);
                _displayDpi = to;
                SendMessageW(hwnd, DisplayChange, 32, null);
                SetWindowDpi(hwnd, from, to);
                Check("borderless, then a new scale", from, to, (left.Whole.w, left.Whole.h), (left.Whole.x, left.Whole.y));
                controller.SetWindowBorderless(false);
                Check("the border back", from, to, ((int)Math.Round(800f * to / from), (int)Math.Round(600f * to / from)));

                // The border comes back on a window that lay across both displays. Borderless filled the one with its centre, so with
                // more of it on the next display it has that one's scale by then
                foreach (bool mostlyNext in new[] { true, false })
                {
                    Begin(from, to, 800, 600, edge - 900);
                    Drag(hwnd, edge - (mostlyNext ? 320 : 480), top);
                    Update(controller);
                    SDL_GetWindowPosition(window, out int betweenX, out int betweenY);
                    controller.SetWindowBorderless(true);
                    SDL_Rect filled = mostlyNext ? right.Whole : left.Whole;
                    Check($"borderless between, {(mostlyNext ? "most" : "less")} on the next", from, to, (filled.w, filled.h), (filled.x, filled.y));
                    controller.SetWindowBorderless(false);
                    Check("the border back between", from, to, mostlyNext ? Scaled(800, 600) : (800, 600), (betweenX, betweenY));
                    Drag(hwnd, edge + 100, top);
                    Check("then on to the next", from, to, Scaled(800, 600));
                }

                // a window that nearly fills its display, and more than that at the larger scale
                (int w, int h) = (left.Whole.w * 25 / 32, left.Whole.h * 5 / 6);
                Begin(from, to, w, h, left.Usable.x + 50);
                controller.SetWindowBorderless(true);
                Settle(controller, false);
                _displayDpi = to;
                SendMessageW(hwnd, DisplayChange, 32, null);
                SetWindowDpi(hwnd, from, to);
                Settle(controller, false);
                controller.SetWindowBorderless(false);
                Assert.True(SDL_GetWindowBordersSize(window, out int frameTop, out int frameLeft, out int frameBottom, out int frameRight));
                Check("the border back, large", from, to, (
                    Math.Min((int)Math.Round((float)w * to / from), left.Usable.w - frameLeft - frameRight),
                    Math.Min((int)Math.Round((float)h * to / from), left.Usable.h - frameTop - frameBottom)));

                foreach (bool back in new[] { true, false })
                {
                    Begin(from, to, 800, 600, edge - 900);
                    Drag(hwnd, edge - 320, top); // 60 % on the next display
                    Update(controller);
                    Assert.Equal((to, from / 96f), (_windowDpi, controller.Window.DisplayScale));
                    int* r = stackalloc int[4];
                    GetWindowRect(hwnd, r);
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, r[2] - r[0] + 60, r[3] - r[1] + 30, 0x16); // by the player, at the corner
                    Assert.Equal((860, 630), Size(window));
                    Update(controller);
                    Drag(hwnd, back ? edge - 1000 : edge + 100, top);
                    Settle(controller, false);

                    if (back)
                    {
                        (_displayDpi, _otherDpi) = (to, from); // the scale of its display is changed
                        SendMessageW(hwnd, DisplayChange, 32, null);
                        SetWindowDpi(hwnd, from, to);
                    }

                    Check(back ? "resized between, back, then a new scale" : "resized between, on to the next", from, to,
                        ((int)Math.Round(860f * to / from), (int)Math.Round(630f * to / from)));
                }
            }

            SDL_SetEventFilter(null, IntPtr.Zero);
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
            Console.WriteLine("scale changes done");
        }

        /// <summary>Two displays side by side, as Windows knows them, so also in a process that does not run SDL.</summary>
        private static bool FindPair(out (SDL_Rect Whole, SDL_Rect Usable) left, out (SDL_Rect Whole, SDL_Rect Usable) right)
        {
            ReadDisplays();

            foreach (var l in _displays)
            {
                foreach (var r in _displays)
                {
                    if (l.Whole.x + l.Whole.w == r.Whole.x && Math.Abs(l.Whole.y - r.Whole.y) < 100
                        && Math.Min(l.Usable.w, r.Usable.w) >= 1900 && Math.Min(l.Usable.h, r.Usable.h) >= 1150)
                    {
                        (left, right) = (l, r);

                        return true;
                    }
                }
            }

            left = right = default;

            return false;
        }

        private static void ReadDisplays()
        {
            nint before = SetThreadDpiAwarenessContext(-4); // per monitor: the displays' own pixels and scales
            _displays.Clear();
            delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr, int> read = &ReadDisplay;
            EnumDisplayMonitors(IntPtr.Zero, null, read, IntPtr.Zero);
            SetThreadDpiAwarenessContext(before);
        }

        // while the player drags, Windows asks SDL for the size at the new DPI, and SDL answers with the same client area
        private static void Drag(IntPtr hwnd, int x, int y)
        {
            _dragged = true;
            Assert.NotEqual(0, SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15)); // no size, no focus
            _dragged = false;
        }

        // from here on the window gets the DPI of the display most of it is on, and is told, inside the move or resize
        private static void FollowDisplays(IntPtr hwnd)
        {
            delegate* unmanaged<IntPtr, uint, nuint, nint, nint> procedure = &Procedure;
            _procedure = SetWindowLongPtrW(hwnd, -4, (IntPtr)procedure);
            Assert.NotEqual(IntPtr.Zero, _procedure);
        }

        [UnmanagedCallersOnly]
        private static nint Procedure(IntPtr window, uint message, nuint wParam, nint lParam)
        {
            nint result = CallWindowProcW(_procedure, window, message, wParam, lParam);

            if (message == WindowPosChanged)
            {
                uint from = _windowDpi, to = MonitorFromWindow(window, 2) == _firstDisplay ? _displayDpi : _otherDpi;

                if (from != to)
                {
                    SetWindowDpi(window, _dragged ? to : from, to);
                }
            }

            return result;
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

            Update(controller);
            Assert.False(((DisplaySettle)settle).Changing);
            Set(settle, "_passThrough", 0);
            Set(settle, "_lastSettleMs", long.MinValue / 2);
        }

        // as if display events had been coming for 8 s, the last one now
        private static void PassThrough(GameController controller)
        {
            Set(Get(controller, "_displaySettle"), "_passThrough", 1);
            Set(Get(controller, "_displaySettle"), "_lastChangeMs", Environment.TickCount64);
        }

        private static void Update(GameController controller) =>
            typeof(GameController).GetMethod("DisplayGuardUpdate", Fields).Invoke(controller, null);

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
        private static IntPtr _firstDisplay, _procedure;
        private static bool _dragged, _realDpisDiffer, _replaced;
        private static uint _realDpi;
        private static readonly List<(SDL_Rect Whole, SDL_Rect Usable)> _displays = new();

        [UnmanagedCallersOnly]
        private static int ReadDisplay(IntPtr monitor, IntPtr context, int* rect, IntPtr data)
        {
            int* info = stackalloc int[10]; // MONITORINFO: its size, the display, the work area, flags
            info[0] = 40;
            GetMonitorInfoW(monitor, info);
            _displays.Add((Rect(info + 1), Rect(info + 5)));

            if (!_replaced)
            {
                uint x, y;
                GetDpiForMonitor(monitor, 0, &x, &y);
                _realDpisDiffer |= _realDpi != 0 && _realDpi != x;
                _realDpi = x;
            }

            return 1;
        }

        private static SDL_Rect Rect(int* r) => new() { x = r[0], y = r[1], w = r[2] - r[0], h = r[3] - r[1] };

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
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        private static extern int EnumDisplayMonitors(IntPtr context, void* clip, delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr, int> each, IntPtr data);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, uint* x, uint* y);

        [DllImport("user32.dll")]
        private static extern nint SetThreadDpiAwarenessContext(nint context);

        [DllImport("user32.dll")]
        private static extern int GetMonitorInfoW(IntPtr monitor, int* info);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll")]
        private static extern nint CallWindowProcW(IntPtr procedure, IntPtr window, uint message, nuint wParam, nint lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr context);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr context, int index);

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
                    window.RequestSize(pixelWidth, pixelHeight);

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
