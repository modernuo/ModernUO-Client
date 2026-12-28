// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics.Fna;
using ClassicUO.Host;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using static SDL3.SDL;
using static SDL3.SDL.SDL_EventType;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>The pump on SDL's real queue, each test in a child process: against FNA's pump, and behind the client's own event
    /// filter. On SDL's dummy video driver, which knows no "resizable"; where that counts on Windows' own, with hidden windows.</summary>
    public sealed class EventPumpSdlTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class NativeFactAttribute : FactAttribute
        {
            public NativeFactAttribute(bool windows = false) => Skip = windows && !OperatingSystem.IsWindows() ? "Windows only"
                : FnaLibraries.TryLoadFna3d(out _) ? null : "the FNA3D native library is not next to the tests";
        }

        [NativeFact]
        public void The_Same_Events_Give_The_Same_Calls_In_The_Same_Order_As_Fnas() => RunChild(nameof(CompareWithFna));

        [NativeFact(windows: true)]
        public void Only_Fna_Drops_The_Resize_Of_A_Window_Without_Focus() => RunChild(nameof(ResizeWithoutFocus), "windows");

        [NativeFact]
        public void Dropped_By_The_Filter_Means_Not_Seen() => RunChild(nameof(DropInTheFilter));

        [NativeFact]
        public void Exposed_Marks_A_Change_In_The_Filter() => RunChild(nameof(ExposedMarksAChange));

        [NativeFact]
        public void A_Display_Change_That_The_Filter_Lets_Through_Is_Passed_On() => RunChild(nameof(DisplayChangeInPassThrough));

        [NativeFact]
        public void Press_And_Release_In_One_Pump_Arrive_In_Order() => RunChild(nameof(PressAndRelease));

        [NativeFact]
        public void A_Pump_Of_The_Real_Queue_Allocates_Nothing() => RunChild(nameof(AllocateNothing));

        private static void RunChild(string method, string videoDriver = "dummy")
        {
            string output = ChildProcess.Run(typeof(EventPumpSdlTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = videoDriver,
                ["SDL_VIDEODRIVER"] = videoDriver,
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = "none",
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, TimeSpan.FromMinutes(1));

            Assert.Contains($"{method} done", output);
        }

        // both sides write into it: what the filter sees, and what the pump makes of it
        private sealed class Recorder : IHostedGame, IPumpTarget
        {
            public readonly List<string> Calls = new();
            private bool _active;

            public void ActiveChanged(bool active)
            {
                if (_active != active) // FNA's Game compares; with our pump the host does
                {
                    _active = active;
                    Calls.Add(active ? "active" : "inactive");
                }
            }

            public void WindowResized() => Calls.Add("resized");
            public void DisplayChanged() => Calls.Add("display");

            public void Screensaver(bool allowed)
            {
                if (allowed)
                {
                    SDL_EnableScreenSaver();
                }
                else
                {
                    SDL_DisableScreenSaver();
                }
            }

            void IHostedGame.Initialize() { }
            void IHostedGame.Load() { }
            void IHostedGame.Update(in FrameTime time) { }
            bool IHostedGame.BeginFrame() => false;
            void IHostedGame.Draw(in FrameTime time) { }
            void IHostedGame.EndFrame() { }
            void IHostedGame.Wait() { }
            void IHostedGame.Exiting() { }
            void IHostedGame.Unload() { }
        }

        private static readonly SDL_EventType[][] Pumps =
        {
            [SDL_EVENT_WINDOW_FOCUS_GAINED],
            [SDL_EVENT_WINDOW_FOCUS_GAINED],
            [SDL_EVENT_WINDOW_MOUSE_LEAVE],
            [SDL_EVENT_WINDOW_MOUSE_ENTER],
            [SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_WINDOW_FOCUS_GAINED, SDL_EVENT_WINDOW_FOCUS_LOST],
            [SDL_EVENT_WINDOW_FOCUS_GAINED, SDL_EVENT_WINDOW_MOUSE_LEAVE],
            [SDL_EVENT_KEY_DOWN, SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_KEY_UP, SDL_EVENT_MOUSE_BUTTON_DOWN, SDL_EVENT_MOUSE_WHEEL],
            [SDL_EVENT_WINDOW_MOVED, SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED, SDL_EVENT_WINDOW_MINIMIZED, SDL_EVENT_WINDOW_RESTORED],
            [SDL_EVENT_WINDOW_CLOSE_REQUESTED, SDL_EVENT_DROP_FILE, SDL_EVENT_CLIPBOARD_UPDATE],
            [],
            [SDL_EVENT_WINDOW_FOCUS_GAINED, SDL_EVENT_QUIT, SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_KEY_DOWN],
            [SDL_EVENT_WINDOW_FOCUS_GAINED]
        };

        /// <summary>In the child.</summary>
        internal static void CompareWithFna()
        {
            FnaHost.StartPlatform();
            Assert.Equal("dummy", SDL_GetCurrentVideoDriver());
            WindowParityTests.PrintFna3dsLog();
            string[] fnas, ours;
            var recorder = new Recorder();

            using (var host = new FnaGameHost(recorder, false, false))
            {
                HostWindow window = ((IGameHost)host).Window;
                fnas = Walk(recorder, window, FnasPump(host));
            }

            recorder = new Recorder();

            using (var window = new SdlHostWindow(new SdlWindowApi(), 0, false))
            {
                ours = Walk(recorder, window, new EventPump(new SdlEvents(window), recorder).Pump);
            }

            Console.WriteLine(string.Join(Environment.NewLine, ours));
            Assert.Equal(fnas, ours);
            Assert.Contains(ours, line => line.Contains("filter KEY_UP, filter MOUSE_BUTTON_DOWN, filter MOUSE_WHEEL, inactive"));
            Assert.Contains(ours, line => line.Contains("go on False, left 2"));
            Assert.Contains(ours, line => line.Contains("screensaver True"));
            Assert.Contains(ours, line => line.Contains("screensaver False"));
            Console.WriteLine($"{nameof(CompareWithFna)} done");
        }

        /// <summary>In the child.</summary>
        internal static void ResizeWithoutFocus()
        {
            FnaHost.StartPlatform();
            WindowParityTests.PrintFna3dsLog();
            var recorder = new Recorder();

            using (var host = new FnaGameHost(recorder, false, false))
            {
                HostWindow window = ((IGameHost)host).Window;
                window.ClientSizeChanged += recorder.WindowResized;
                Assert.Equal(new[] { "resizable: ", "fixed: " }, Resize(recorder, window, FnasPump(host)));
            }

            using (var window = new SdlHostWindow(new SdlWindowApi(), 0, false))
            {
                Assert.Equal(new[] { "resizable: resized", "fixed: " },
                    Resize(recorder, window, new EventPump(new SdlEvents(window), recorder).Pump));
            }

            Console.WriteLine($"{nameof(ResizeWithoutFocus)} done");
        }

        private static Func<bool> FnasPump(FnaGameHost host)
        {
            Type game = typeof(Microsoft.Xna.Framework.Game);
            var poll = (Delegate)game.Assembly.GetType("Microsoft.Xna.Framework.FNAPlatform", true).GetField("PollEvents").GetValue(null);
            FieldInfo running = game.GetField("RunApplication", Fields);
            Assert.NotNull(running);

            return () =>
            {
                running.SetValue(host, true);
                poll.DynamicInvoke(host, null, new bool[16], false);

                return (bool)running.GetValue(host);
            };
        }

        private static unsafe string[] Walk(Recorder recorder, HostWindow window, Func<bool> pump)
        {
            SDL_EventFilter filter = (_, e) =>
            {
                recorder.Calls.Add($"filter {((SDL_EventType)e->type).ToString()["SDL_EVENT_".Length..]}");

                return true;
            };
            SDL_FlushEvents(0, uint.MaxValue); // those of the window's start
            SDL_SetEventFilter(filter, IntPtr.Zero);

            string[] lines = Pumps.Select(events =>
            {
                recorder.Calls.Clear();

                foreach (SDL_EventType type in events)
                {
                    Push(type, window);
                }

                bool goOn = pump();
                int left = SDL_PeepEvents(null, 0, SDL_EventAction.SDL_PEEKEVENT, (uint)SDL_EVENT_FIRST, (uint)SDL_EVENT_LAST);

                return $"{string.Join(", ", recorder.Calls)}; go on {goOn}, left {left}, screensaver {(bool)SDL_ScreenSaverEnabled()}";
            }).ToArray();

            SDL_SetEventFilter(null, IntPtr.Zero);
            GC.KeepAlive(filter);

            return lines;
        }

        private static string[] Resize(Recorder recorder, HostWindow window, Func<bool> pump) => new[] { true, false }.Select(resizable =>
        {
            window.AllowUserResizing = resizable;
            Assert.Equal(resizable, window.AllowUserResizing);
            Assert.Equal((SDL_WindowFlags)0, SDL_GetWindowFlags(window.Handle) & (SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS | SDL_WindowFlags.SDL_WINDOW_MOUSE_FOCUS));
            pump();
            recorder.Calls.Clear();
            Push(SDL_EVENT_WINDOW_RESIZED, window);
            pump();

            return $"{(resizable ? "resizable" : "fixed")}: {string.Join(", ", recorder.Calls)}";
        }).ToArray();

        private static void Push(SDL_EventType type, HostWindow window)
        {
            SDL_Event e = default;
            e.type = (uint)type;

            if (type is >= SDL_EVENT_WINDOW_FIRST and <= SDL_EVENT_WINDOW_LAST)
            {
                e.window.windowID = SDL_GetWindowID(window.Handle);
            }
            else if (type is SDL_EVENT_KEY_DOWN or SDL_EVENT_KEY_UP)
            {
                e.key.key = (uint)SDL_Keycode.SDLK_A;
                e.key.scancode = SDL_Scancode.SDL_SCANCODE_A;
            }
            else if (type == SDL_EVENT_MOUSE_BUTTON_DOWN)
            {
                e.button.button = 1;
            }

            SDL_PushEvent(ref e); // calls the filter, as SDL does for an event of its own
        }

        // what the dummy driver cannot say
        private sealed class Resizable : ISdlEvents
        {
            private readonly ISdlEvents _sdl;
            public Resizable(ISdlEvents sdl) => _sdl = sdl;
            public bool Poll(out SDL_Event e) => _sdl.Poll(out e);

            public bool WindowResizable
            {
                get
                {
                    _ = _sdl.WindowResizable; // asked all the same, for the allocations

                    return true;
                }
            }

            public bool WindowHasSize => _sdl.WindowHasSize;
            public bool IsMine(uint windowId) => _sdl.IsMine(windowId);
        }

        private sealed class Keys : Scene
        {
            public readonly List<string> Seen = new();
            internal override void OnKeyDown(SDL_KeyboardEvent e) => Seen.Add($"down {(char)e.key}");
            internal override void OnKeyUp(SDL_KeyboardEvent e) => Seen.Add($"up {(char)e.key}");
        }

        // the real controller, whose filter stands before a pump of ours
        private static void WithTheClient(Action<GameController, Recorder, EventPump> test)
        {
            FnaHost.StartPlatform();
            WindowParityTests.PrintFna3dsLog();
            Settings.GlobalSettings = new Settings();
            using var controller = new GameController();
            var filter = typeof(GameController).GetMethod("HandleSdlEvent", Fields).CreateDelegate<SDL_EventFilter>(controller);
            SDL_FlushEvents(0, uint.MaxValue);
            SDL_SetEventFilter(filter, IntPtr.Zero);
            var recorder = new Recorder();

            test(controller, recorder, new EventPump(new Resizable(new SdlEvents(controller.Window)), recorder));

            SDL_SetEventFilter(null, IntPtr.Zero);
            GC.KeepAlive(filter);
        }

        /// <summary>In the child.</summary>
        internal static void DropInTheFilter() => WithTheClient((controller, recorder, pump) =>
        {
            void Pump(params SDL_EventType[] events)
            {
                recorder.Calls.Clear();

                foreach (SDL_EventType type in events)
                {
                    Push(type, controller.Window);
                }

                Assert.True(pump.Pump());
            }

            Pump(SDL_EVENT_WINDOW_RESIZED);
            Assert.Equal(new[] { "resized" }, recorder.Calls);

            GpuDeviceLost.Report("test", "device lost");
            Pump(SDL_EVENT_WINDOW_RESIZED, SDL_EVENT_WINDOW_DISPLAY_CHANGED, SDL_EVENT_WINDOW_FOCUS_GAINED);
            Assert.Equal(new[] { "active" }, recorder.Calls);
            GpuDeviceLost.ResetForTests();

            Pump(SDL_EVENT_WINDOW_DISPLAY_CHANGED); // the display guard does this one itself, after the displays settle
            Assert.Empty(recorder.Calls);

            Pump(SDL_EVENT_DISPLAY_ADDED, SDL_EVENT_WINDOW_RESIZED, SDL_EVENT_WINDOW_FOCUS_LOST); // and drops resizes until then
            Assert.Equal(new[] { "inactive" }, recorder.Calls);

            Console.WriteLine($"{nameof(DropInTheFilter)} done");
        });

        /// <summary>In the child.</summary>
        internal static void ExposedMarksAChange() => WithTheClient((controller, recorder, pump) =>
        {
            FieldInfo pending = typeof(GameController).GetField("_changePending", Fields);
            Assert.NotNull(pending);
            pending.SetValue(controller, false);

            Push(SDL_EVENT_WINDOW_EXPOSED, controller.Window);
            Assert.True(pump.Pump());

            Assert.True((bool)pending.GetValue(controller)); // this is what draws the picture again, in FNA's frame's place
            Assert.Empty(recorder.Calls);
            Console.WriteLine($"{nameof(ExposedMarksAChange)} done");
        });

        /// <summary>In the child.</summary>
        internal static void DisplayChangeInPassThrough() => WithTheClient((controller, recorder, pump) =>
        {
            // display events that did not stop for as long as they may hold: from then on the filter lets them through
            FieldInfo field = typeof(GameController).GetField("_displaySettle", Fields);
            Assert.NotNull(field);
            var settle = (DisplaySettle)field.GetValue(controller);
            long now = Environment.TickCount64;
            settle.NoteChange(now - DisplaySettle.MaxHoldMs, displaySet: true);
            settle.NoteChange(now, displaySet: true);
            Assert.Equal(DisplaySettleStep.Capped, settle.Poll(now));

            Push(SDL_EVENT_WINDOW_DISPLAY_CHANGED, controller.Window);
            Assert.True(pump.Pump());

            Assert.Equal(new[] { "display" }, recorder.Calls);
            Console.WriteLine($"{nameof(DisplayChangeInPassThrough)} done");
        });

        /// <summary>In the child.</summary>
        internal static void PressAndRelease() => WithTheClient((controller, _, pump) =>
        {
            var scene = new Keys();
            controller.SetSceneForTests(scene);
            Push(SDL_EVENT_KEY_DOWN, controller.Window);
            Push(SDL_EVENT_KEY_UP, controller.Window);
            Push(SDL_EVENT_KEY_DOWN, controller.Window);

            Assert.True(pump.Pump());

            Assert.Equal(new[] { "down a", "up a", "down a" }, scene.Seen); // each once: the pump does not repeat them
            Assert.False(SDL_HasEvents((uint)SDL_EVENT_FIRST, (uint)SDL_EVENT_LAST)); // Linux's waiter would not wait
            controller.SetSceneForTests(null);
            Console.WriteLine($"{nameof(PressAndRelease)} done");
        });

        /// <summary>In the child.</summary>
        internal static void AllocateNothing()
        {
            FnaHost.StartPlatform();
            using var window = new SdlHostWindow(new SdlWindowApi(), 0, false);
            var target = new Counter();
            var pump = new EventPump(new Resizable(new SdlEvents(window)), target);

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    Push(SDL_EVENT_WINDOW_FOCUS_LOST, window);
                    Push(SDL_EVENT_WINDOW_RESIZED, window);
                    Push(SDL_EVENT_KEY_DOWN, window);
                    pump.Pump();
                }
            }, operationsPerBatch: 100);

            Assert.True(target.Resizes >= 100);
            Console.WriteLine($"{nameof(AllocateNothing)} done");
        }

        private sealed class Counter : IPumpTarget
        {
            public int Resizes;
            public void ActiveChanged(bool active) { }
            public void WindowResized() => Resizes++;
            public void DisplayChanged() { }
            public void Screensaver(bool allowed) { }
        }
    }
}
