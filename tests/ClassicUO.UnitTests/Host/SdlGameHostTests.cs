// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Host;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using static SDL3.SDL;
using static SDL3.SDL.SDL_EventType;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>The order and the state of our loop, on a recorded SDL and a recorded device. With the real client and a real
    /// device it stands next to FNA's in <see cref="FnaHostOrderTests"/>.</summary>
    public sealed class SdlGameHostTests
    {
        private sealed class Rig : IHostedGame, ISdlEvents
        {
            public readonly RecordedSdl Sdl = new();
            public readonly FakeFnaHostDevice Device = new();
            public readonly SdlGameHost Host;
            public readonly Queue<SDL_EventType> Events = new();
            public Action InThePump, InTheLoad, InTheUpdate, InTheWait;
            public bool Draws = true, Refuses, Records = true;
            public string Fail;
            public long Now;
            public FrameTime Time;

            public Rig(bool highDpi = false, float density = 1, Func<GfxHost> graphics = null)
            {
                Sdl.Density = density;
                Host = new SdlGameHost(this, Sdl, () =>
                {
                    Note("platform");

                    return graphics?.Invoke() ?? new FnaHost(Device, false, false);
                }, highDpi, this, () =>
                {
                    Note("clock");

                    return Now;
                }, () => Note("sound"));
                Device.Calls = Sdl.Calls; // one list
            }

            public List<string> Log => Sdl.Calls;

            private void Note(string call)
            {
                if (Records)
                {
                    Log.Add(call);
                }

                if (Fail == call)
                {
                    throw new InvalidOperationException(call);
                }
            }

            public bool Poll(out SDL_Event e)
            {
                e = default;
                Action action = InThePump;
                InThePump = null;
                action?.Invoke(); // the client's filter runs in here

                if (!Events.TryDequeue(out SDL_EventType type))
                {
                    Note("pumped");

                    return false;
                }

                e.type = (uint)type;

                return true;
            }

            public bool WindowResizable => true;
            public bool WindowHasSize => true;
            public bool IsMine(uint windowId) => true;

            public void Initialize()
            {
                Note("Initialize");
                Host.Window.GetBackBufferSize(out int width, out int height);
                Host.Graphics.CreateDevice(Host.Window.Handle, width, height, new byte[1]);
            }

            public void Load()
            {
                Note("Load");
                InTheLoad?.Invoke();
            }

            public void Update(in FrameTime time)
            {
                Time = time;
                Note("Update");
                InTheUpdate?.Invoke();

                if (!Draws)
                {
                    Host.SuppressDraw();
                }

                Host.ServeSound();
            }

            public bool BeginFrame()
            {
                Note("BeginFrame");

                return !Refuses;
            }

            public void Draw(in FrameTime time)
            {
                Assert.True(Time == time);
                Note("Draw");

                if (Host.Graphics is SdlGpuHost)
                {
                    Host.Graphics.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default); // without a picture it shows nothing
                }
            }

            public void EndFrame()
            {
                if (Records)
                {
                    Host.Graphics.Present();
                }
            }

            public void Wait()
            {
                Note("Wait");
                InTheWait?.Invoke();
            }

            public void ActiveChanged(bool active) => Note($"active {active} {Host.IsActive}");
            public void DisplayChanged() => Note("display");
            public void Exiting() => Note("Exiting");
            public void Unload() => Note($"Unload, window {Host.Window.Handle}, device {Host.Graphics.HasDevice}");

            public string[] Take()
            {
                string[] log = Log.ToArray();
                Log.Clear();

                return log;
            }

            public Rig Started()
            {
                Host.RunFrame();
                Log.Clear();

                return this;
            }

            /// <summary>Run, which ends with the given turn.</summary>
            public string[] RunUntil(int turn, Action end)
            {
                int turns = 0;
                InTheUpdate = () =>
                {
                    if (++turns == turn)
                    {
                        end();
                    }

                    Assert.True(turns <= turn, "a turn after the end");
                };
                Log.Clear();
                Host.Run();

                return Take();
            }
        }

        private static readonly string[] Start = { "Initialize", "create 77 800x480", "gfx 1 True", "listen", "Load" };
        private static readonly string[] Shown = { "show", "active True True", "clock" };
        private static readonly string[] Drawn = { "clock", "pumped", "Update", "sound", "BeginFrame", "Draw", "present" };
        private static readonly string[] Suppressed = { "clock", "pumped", "Update", "sound" };

        private static string[] Join(params string[][] parts) => parts.SelectMany(p => p).ToArray();

        [Fact]
        public void The_Platform_Comes_Before_The_Window_And_Nothing_Is_Shown()
        {
            var rig = new Rig();

            Assert.Equal(new[] { "platform", "create 800x480", "no screensaver", "no cursor" }, rig.Take());
            Assert.True((rig.Sdl.Asked & (SDL_WindowFlags)2) != 0, "the driver's flags");
            Assert.False(rig.Host.IsActive);
        }

        [Fact]
        public void Run_Makes_The_Device_Then_Shows_The_Window_Then_Starts_The_Clock()
        {
            var rig = new Rig();

            string[] calls = rig.RunUntil(2, () => rig.Host.Exit());

            Assert.Equal(Join(Start, Shown, Drawn, new[] { "Wait" }, Suppressed, new[] { "Exiting" }), calls);
        }

        [Fact]
        public void The_Device_Gets_The_Windows_Pixels()
        {
            var rig = new Rig(highDpi: true, density: 2);

            Assert.True(rig.Host.HighDpi);
            Assert.Contains("create 77 1600x960", rig.RunUntil(1, () => rig.Host.Exit()));
        }

        [Fact]
        public void The_Load_Is_Not_In_The_First_Elapsed()
        {
            var rig = new Rig();
            rig.InTheLoad = () => rig.Now += 9_000_000;
            rig.RunUntil(1, () => rig.Host.Exit());

            Assert.Equal(default, rig.Time);
        }

        [Fact]
        public void Run_Frame_Never_Waits()
        {
            var rig = new Rig().Started();

            Assert.True(rig.Host.RunFrame());
            Assert.Equal(Drawn, rig.Take());

            rig.Draws = false;
            Assert.True(rig.Host.RunFrame());
            Assert.Equal(Suppressed, rig.Take());

            // the next Update decides anew
            rig.Draws = true;
            Assert.True(rig.Host.RunFrame());
            Assert.Equal(Drawn, rig.Take());

            rig.Refuses = true;
            Assert.False(rig.Host.RunFrame());
            Assert.Equal(Join(Suppressed, new[] { "BeginFrame" }), rig.Take());
        }

        [Fact]
        public void Wait_Comes_After_Present_And_Before_The_Pump()
        {
            var rig = new Rig();

            string[] calls = rig.RunUntil(4, () => rig.Host.Exit());

            Assert.Equal(3, calls.Count(c => c == "Wait"));

            for (int i = Array.IndexOf(calls, "Wait"); i >= 0; i = Array.IndexOf(calls, "Wait", i + 1))
            {
                Assert.Equal(("present", "clock", "pumped"), (calls[i - 1], calls[i + 1], calls[i + 2]));
            }
        }

        [Fact]
        public void Exit_In_Update_Draws_No_More()
        {
            var rig = new Rig();

            string[] calls = rig.RunUntil(1, () => rig.Host.Exit());

            Assert.Equal(Join(Start, Shown, Suppressed, new[] { "Exiting" }), calls); // and does not wait
        }

        // the login screen's quit button: the client's event filter runs the UI, and the pump then says true
        [Fact]
        public void Exit_From_The_Event_Filter_Gives_One_More_Update_And_No_Draw()
        {
            var rig = new Rig();
            rig.InThePump = rig.Host.Exit;

            string[] calls = rig.RunUntil(1, () => { });

            Assert.Equal(Join(Start, Shown, Suppressed, new[] { "Exiting" }), calls);
        }

        [Fact]
        public void Exit_From_The_Event_Filter_Before_A_Quit_Ends_The_Same_Way()
        {
            var rig = new Rig();
            rig.InThePump = rig.Host.Exit;
            rig.Events.Enqueue(SDL_EVENT_QUIT);

            Assert.DoesNotContain("Draw", rig.RunUntil(1, () => { }));
        }

        [Fact]
        public void Quit_Finishes_The_Turn_With_Its_Picture_And_Does_Not_Wait()
        {
            var rig = new Rig();
            rig.Events.Enqueue(SDL_EVENT_QUIT);
            rig.Events.Enqueue(SDL_EVENT_WINDOW_FOCUS_LOST); // behind it: nobody asks for it any more

            string[] calls = rig.RunUntil(1, () => { });

            Assert.Equal(Join(Start, Shown, Drawn.Where(c => c != "pumped").ToArray(), new[] { "Exiting" }), calls);
            Assert.Single(rig.Events);
        }

        // as with FNA: the window comes up, but there is no turn
        [Fact]
        public void Exit_While_Loading_Ends_Before_The_First_Turn()
        {
            var rig = new Rig();
            rig.InTheLoad = rig.Host.Exit;

            string[] calls = rig.RunUntil(0, () => { });

            Assert.Equal(Join(Start, Shown, new[] { "Exiting" }), calls);
        }

        [Fact]
        public void Exit_In_The_Wait_Ends_The_Loop()
        {
            var rig = new Rig();
            rig.InTheWait = rig.Host.Exit; // on macOS the wait pumps too, so the filter can run in it

            string[] calls = rig.RunUntil(1, () => { });

            Assert.Equal(Join(Start, Shown, Drawn, new[] { "Wait", "Exiting" }), calls);
        }

        [Fact]
        public void The_End_Unloads_Then_Releases_The_Device_Then_The_Window()
        {
            var rig = new Rig();
            rig.RunUntil(1, () => rig.Host.Exit());

            rig.Host.Dispose();
            rig.Host.Dispose();

            Assert.Equal(new[] { "Unload, window 77, device True", "listen off", "dispose", $"hint {SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS} 0", "destroy 77" },
                rig.Take());
        }

        // ---- with SDL_GPU ----

        [Fact]
        public void SdlGpu_TakesTheWindow_DrawsAndGivesItBack()
        {
            var gpu = new FakeSdlGpu();
            var rig = new Rig(graphics: () => new SdlGpuHost(gpu, "vulkan", true, false));
            Assert.Equal((SDL_WindowFlags)0, rig.Sdl.Asked & (SDL_WindowFlags.SDL_WINDOW_OPENGL | SDL_WindowFlags.SDL_WINDOW_VULKAN | SDL_WindowFlags.SDL_WINDOW_METAL));
            Assert.Equal(new[] { "device vulkan", $"claim {RecordedSdl.Handle}" }, gpu.Take().Take(2)); // with the window, before the game
            gpu.WindowPixels = (800, 480);

            rig.RunUntil(3, () => rig.Host.Exit());
            Assert.Equal((800, 480), (rig.Host.Graphics.BackBufferWidth, rig.Host.Graphics.BackBufferHeight));
            Assert.Equal(2, gpu.Take().Count(c => c.EndsWith(", present")));
            Assert.Equal(800 * 480 * 4, gpu.Shown.Length);

            rig.Host.Dispose();
            Assert.Equal("destroy device", gpu.Take()[^1]);
            Assert.Equal($"destroy {RecordedSdl.Handle}", rig.Take()[^1]);
            Assert.Empty(gpu.Windows);
            Assert.Equal(0, gpu.Alive);
            Assert.Empty(gpu.Errors);
        }

        [Fact]
        public void SdlGpu_AMinimisedWindow_KeepsTheLoopRunning()
        {
            var gpu = new FakeSdlGpu { Minimised = true };
            var rig = new Rig(graphics: () => new SdlGpuHost(gpu, "vulkan", true, false));
            rig.RunUntil(5, () =>
            {
                gpu.Minimised = false;
                rig.InTheUpdate = () => rig.Host.Exit();
            });
            Assert.Single(gpu.Take(), c => c.EndsWith(", present"));
            rig.Host.Dispose();
            Assert.Empty(gpu.Errors);
        }

        [Theory]
        [InlineData("Initialize", false)]
        [InlineData("Load", true)]
        public void A_Failed_Start_Releases_What_Was_Made(string where, bool unloads)
        {
            var rig = new Rig { Fail = where };
            Assert.Throws<InvalidOperationException>(() => rig.Host.Run());
            rig.Fail = null;
            rig.Log.Clear();

            rig.Host.Dispose();

            string[] calls = rig.Take();
            Assert.Equal(unloads, calls.Contains("Unload, window 77, device True"));
            Assert.Equal("destroy 77", calls[^1]);
            Assert.DoesNotContain("show", calls);
        }

        [Fact]
        public void Sound_Buffers_Are_Served_Every_Turn()
        {
            var rig = new Rig().Started();

            for (int i = 0; i < 6; i++)
            {
                (rig.Draws, rig.Refuses) = (i % 3 != 0, i % 3 == 1);
                rig.Host.RunFrame();
                Assert.Single(rig.Take(), "sound");
            }
        }

        [Fact]
        public void The_Focus_Is_Told_On_Change_Only()
        {
            var rig = new Rig();
            rig.Events.Enqueue(SDL_EVENT_WINDOW_FOCUS_GAINED); // SDL's for the window that was just shown
            string[] calls = rig.RunUntil(1, () => rig.Host.Exit());
            Assert.Single(calls, c => c.StartsWith("active"));

            var pump = (IPumpTarget)rig.Host;
            pump.ActiveChanged(false);
            pump.ActiveChanged(false);
            pump.ActiveChanged(true);

            Assert.Equal(new[] { "active False False", "active True True" }, rig.Take());
        }

        [Fact]
        public void Events_Reach_The_Window_The_Game_And_The_Screensaver()
        {
            var rig = new Rig().Started();
            rig.Host.Window.ClientSizeChanged += () => rig.Log.Add("resized");

            foreach (SDL_EventType type in new[] { SDL_EVENT_WINDOW_RESIZED, SDL_EVENT_WINDOW_DISPLAY_CHANGED, SDL_EVENT_WINDOW_MOUSE_LEAVE, SDL_EVENT_WINDOW_MOUSE_ENTER })
            {
                rig.Events.Enqueue(type);
            }

            rig.Host.RunFrame();

            Assert.Equal(Join(new[] { "clock", "resized", "display", "screensaver", "no screensaver" }, Drawn.Skip(1).ToArray()), rig.Take());
        }

        [Fact]
        public void The_Cursor_Is_Hidden_Until_The_Client_Shows_It()
        {
            var rig = new Rig();
            Assert.False(rig.Host.IsMouseVisible);
            rig.Log.Clear();

            rig.Host.IsMouseVisible = false;
            rig.Host.IsMouseVisible = true;
            rig.Host.IsMouseVisible = true;
            Assert.True(rig.Host.IsMouseVisible);
            rig.Host.IsMouseVisible = false;

            Assert.Equal(new[] { "cursor", "no cursor" }, rig.Take());
        }

        [Fact]
        public void Text_Input_Is_For_Our_Window()
        {
            var rig = new Rig();
            rig.Log.Clear();

            rig.Host.StartTextInput();

            Assert.Equal(new[] { "text input 77" }, rig.Take());
        }

        // FNA's own exceptions; their namespace is the backend's to name
        private static Exception Fnas(string name, string message) =>
            (Exception)Activator.CreateInstance(typeof(Microsoft.Xna.Framework.Game).Assembly.GetType("Microsoft.Xna.Framework." + name, true), message);

        [Fact]
        public void Missing_Graphics_Device_Shows_The_Message()
        {
            var rig = new Rig();
            rig.Log.Clear();
            string title = SdlHostWindow.DefaultTitle();

            SdlGameHost.ShowMissingHardware(rig.Sdl, rig.Host.Window, Fnas("Graphics.NoSuitableGraphicsDeviceException", "no driver"));
            SdlGameHost.ShowMissingHardware(rig.Sdl, rig.Host.Window, Fnas("Audio.NoAudioHardwareException", "no card"));
            SdlGameHost.ShowMissingHardware(rig.Sdl, rig.Host.Window, new InvalidOperationException("something else"));

            Assert.Equal(new[]
            {
                $"error 77 {title}: Could not find a suitable graphics device. More information:\n\nno driver",
                $"error 77 {title}: Could not find a suitable audio device.  Verify that a sound card is\ninstalled, and check the driver properties to make sure it is not disabled."
            }, rig.Take());
        }

        // SDL refuses the window when the driver's attributes are wrong
        [Fact]
        public void A_Refused_Window_Shows_The_Message_Too()
        {
            var sdl = new RecordedSdl { Fails = true };
            var refused = Assert.ThrowsAny<InvalidOperationException>(() => new SdlGameHost(null, sdl, () => new FnaHost(new FakeFnaHostDevice(), false, false), false));
            sdl.Calls.Clear();

            SdlGameHost.ShowMissingHardware(sdl, null, refused);

            Assert.Equal(new[] { $"error 0 {SdlHostWindow.DefaultTitle()}: Could not find a suitable graphics device. More information:\n\n{refused.Message}" }, sdl.Calls);
        }

        [Fact]
        public void A_Turn_Allocates_Nothing()
        {
            var rig = new Rig().Started();
            rig.Records = false;
            var pump = (IPumpTarget)rig.Host;
            rig.Host.Window.ClientSizeChanged += () => { };

            void Turns()
            {
                for (int i = 0; i < 20; i++)
                {
                    rig.Draws = i % 2 == 0;
                    rig.Now += 100;
                    pump.WindowResized();

                    if (rig.Host.RunFrame())
                    {
                        rig.Host.ServeSound();
                    }
                }
            }

            Turns();
            AllocationAssert.Zero(Turns);
        }
    }
}
