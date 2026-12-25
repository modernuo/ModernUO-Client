// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
    /// <summary>The real controller on our host, with a recorded device: how it ends, also where it ends the process, and what
    /// it makes of sizes. In processes of their own, on SDL's dummy driver, so no window is seen.</summary>
    public sealed class OwnWindowClientTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        [Fact]
        public void Settings_Are_Saved_Once_While_The_Window_Exists_On_A_Normal_Quit() =>
            Assert.Contains("saves: Exiting, Unload True 1", RunChild(nameof(NormalQuit)));

        [Fact]
        public void Settings_Are_Saved_Once_While_The_Window_Exists_On_A_Quit_During_Loading() =>
            Assert.Contains("saves: Exiting, Unload True 1", RunChild(nameof(QuitWhileLoading)));

        [Fact]
        public void Settings_Are_Saved_Once_While_The_Window_Exists_On_A_Lost_Device() =>
            Assert.Contains("saves: Exiting True 1", RunChild(nameof(LostDevice)));

        // a forced GPU renderer that cannot start: the client ends itself in the first present
        [Fact]
        public void Settings_Are_Saved_Once_While_The_Window_Exists_On_A_Failed_Start() =>
            Assert.Contains("saves:  True 1", RunChild(nameof(FailedStart), GpuDeviceLost.WorldSetupExitCode));

        [Fact]
        public void One_Reset_For_Each_Size() => RunChild(nameof(Sizes));

        [Fact]
        public void A_Change_Of_The_Pixel_Density_Keeps_The_Windows_Size() => RunChild(nameof(Densities));

        [Fact]
        public void A_Fractional_Density_Keeps_The_Windows_Size_At_A_Large_Screen_Scale() => RunChild(nameof(FractionalDensities));

        // the client's own constructor, on the machine's video driver; no window is shown and no device made
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Setting_And_In_A_Dev_Build_The_Variable_Choose_The_Host() => Assert.Contains($"{nameof(HostChoice)} done",
            ChildProcess.Run(typeof(OwnWindowClientTests), nameof(HostChoice), new Dictionary<string, string>(), TimeSpan.FromMinutes(1)));

        internal static void HostChoice()
        {
            CUOEnviroment.NoMessageBox = true;
            Assert.False(new Settings().OwnWindow); // FNA's is the default

            foreach (string variable in new[] { null, "0", "1" })
            {
                foreach (bool setting in new[] { false, true })
                {
                    Environment.SetEnvironmentVariable("CUO_OWN_WINDOW", variable);
                    Settings.GlobalSettings = new Settings { OwnWindow = setting };
#if CUO_DEVTOOLS
                    bool own = variable == null ? setting : variable == "1";
#else
                    bool own = setting; // the variable is for dev builds
#endif
                    using var controller = new GameController();
                    Assert.True(Get<IGameHost>(controller, "_host") is SdlGameHost == own, $"variable {variable}, setting {setting}");
                    Assert.True(Get<IGameHost>(controller, "_host") is FnaGameHost != own, $"variable {variable}, setting {setting}");
                }
            }

            Console.WriteLine($"{nameof(HostChoice)} done");
        }

        private static string RunChild(string method, int exitCode = 0)
        {
            string output = ChildProcess.Run(typeof(OwnWindowClientTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = "dummy",
                ["SDL_VIDEODRIVER"] = "dummy",
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = "none",
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, TimeSpan.FromMinutes(1), exitCode);

            Assert.Contains($"{method} done", output);

            return output;
        }

        // passes everything on but the content, which needs a pack, and the picture
        private sealed class Content : IHostedGame
        {
            public IHostedGame Game;
            public Action Loading = () => { }, Updated = () => { };
            public readonly List<string> Ends = new();

            public void Initialize() => Game.Initialize();
            public void Load() => Loading();

            public void Update(in FrameTime time)
            {
                Game.Update(time);
                Updated();
            }

            public bool BeginFrame() => Game.BeginFrame();
            public void Draw(in FrameTime time) { }
            public void EndFrame() => Game.EndFrame();
            public void Wait() => Game.Wait();
            public void ActiveChanged(bool active) => Game.ActiveChanged(active);
            public void DisplayChanged() => Game.DisplayChanged();

            public void Exiting()
            {
                Ends.Add("Exiting");
                Game.Exiting();
            }

            public void Unload()
            {
                Ends.Add("Unload");
                Game.Unload();
            }
        }

        private static (GameController, Content, FakeFnaHostDevice) Create(ISdlWindowApi sdl = null, float screenScale = 1)
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false, ScreenScale = screenScale };
            Settings.CustomSettingsFilepath = Path.Combine(AppContext.BaseDirectory, $"own-window-{Environment.ProcessId}.json");
            CUOEnviroment.NoMessageBox = true;
            var device = new FakeFnaHostDevice { WindowFlags = 0 }; // the dummy driver has no OpenGL
            var content = new Content();
            var controller = new GameController(_ => new SdlGameHost(content, sdl ?? new SdlWindowApi(), () => new FnaHost(device, false, false), sdl != null));
            content.Game = controller;
            ClassicUO.Client.UseForTests(controller);

            return (controller, content, device);
        }

        // the client's own Run, from the start to the end of the process
        private static void RunTheClient(string name, Action<GameController, Content> prepare)
        {
            var (controller, content, _) = Create();
            string path = Settings.CustomSettingsFilepath;
            int saves = 0;
            bool window = false;
            Settings.Saving = () =>
            {
                saves++;
                window = SDL_GetWindowID(controller.Window.Handle) != 0;
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                Console.WriteLine($"saves: {string.Join(", ", content.Ends)} {window && File.Exists(path)} {saves}");
                Console.WriteLine($"{name} done");
                Console.Out.Flush();
                File.Delete(path);
            };
            prepare(controller, content);

            using (controller)
            {
                controller.Run();
            }
        }

        internal static void NormalQuit() => RunTheClient(nameof(NormalQuit), (_, content) => content.Updated = () =>
        {
            var quit = new SDL_Event { type = (uint)SDL_EventType.SDL_EVENT_QUIT };
            Assert.True(SDL_PushEvent(ref quit));
        });

        internal static void QuitWhileLoading() => RunTheClient(nameof(QuitWhileLoading), (controller, content) => content.Loading = controller.Exit);

        internal static void LostDevice() => RunTheClient(nameof(LostDevice), (controller, content) => content.Updated = () =>
        {
            if (GpuDeviceLost.Surviving)
            {
                controller.Exit(); // a turn later
            }

            GpuDeviceLost.Report("test", "device lost");
        });

        internal static void FailedStart() => RunTheClient(nameof(FailedStart), (_, content) => content.Loading = () => GpuDeviceLost.FailWorldSetup("test"));

        private static void Call(GameController controller, string method, params object[] arguments) =>
            typeof(GameController).GetMethod(method, Fields, Array.ConvertAll(arguments, a => a.GetType())).Invoke(controller, arguments);

        private static T Get<T>(GameController controller, string field) => (T)typeof(GameController).GetField(field, Fields).GetValue(controller);

        internal static void Sizes()
        {
            var (controller, _, device) = Create();
            var host = Get<IGameHost>(controller, "_host");
            ((IHostedGame)controller).Initialize();
            SDL_SetWindowBordered(controller.Window.Handle, true);
            device.Calls.Clear();

            // asked for by the client: the window's own report of it resets nothing more
            controller.SetWindowSize(1000, 700);
            Assert.Equal((1000, 700), (device.BackBufferWidth, device.BackBufferHeight));
            Assert.True(Get<bool>(controller, "_windowSizeDirty"));
            ((IPumpTarget)host).WindowResized();
            Call(controller, "SyncBackBufferToWindow");
            Assert.Equal(new[] { "apply" }, device.Take());

            // by the system, without the focus
            Assert.False(host.IsActive);
            Assert.True(SDL_SetWindowSize(controller.Window.Handle, 900, 650));
            ((IPumpTarget)host).WindowResized();
            ((IPumpTarget)host).WindowResized();
            Assert.Equal((900, 650), (device.BackBufferWidth, device.BackBufferHeight));
            Assert.Equal(new[] { "apply" }, device.Take());

            // a window that does not take the size: the next Update goes back to what it has
            Assert.True(SDL_SetWindowFullscreen(controller.Window.Handle, true));
            SDL_SyncWindow(controller.Window.Handle);
            SDL_GetWindowSizeInPixels(controller.Window.Handle, out int width, out int height);
            controller.SetWindowSize(640, 480);
            Call(controller, "SyncBackBufferToWindow");
            Assert.NotEqual((640, 480), (width, height));
            Assert.Equal((width, height), (device.BackBufferWidth, device.BackBufferHeight));
            device.Calls.Clear();

            // no size at all
            controller.SetWindowSize(0, 0);
            Call(controller, "WindowOnClientSizeChanged", 0, 0, false);
            Assert.Empty(device.Take());

            SDL_SetEventFilter(null, IntPtr.Zero);
            Console.WriteLine($"{nameof(Sizes)} done");
        }

        // the event; the rest when the displays are stable
        private static void ChangeScale(GameController controller, RecordedSdl sdl, float density, float content)
        {
            (sdl.Density, sdl.Content) = (density, content);
            Call(controller, "DeferDisplayScaleChange");
            Call(controller, "ApplyHeldDisplayWork");
        }

        // 641 points are 801.25 pixels at 1.25 and 961.5 at 1.5, so the measured density is not the display's
        internal static void FractionalDensities()
        {
            var sdl = new RecordedSdl();
            var (controller, _, device) = Create(sdl, screenScale: 2);
            ((IHostedGame)controller).Initialize();
            sdl.Points = (641, 480);

            ChangeScale(controller, sdl, 1.25f, 1);
            sdl.Calls.Clear();
            ChangeScale(controller, sdl, 1.5f, 1);

            Assert.Equal((641, 480), sdl.Points);
            Assert.Equal((962, 720), (device.BackBufferWidth, device.BackBufferHeight));
            Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("size") || c.StartsWith("position"));

            SDL_SetEventFilter(null, IntPtr.Zero);
            Console.WriteLine($"{nameof(FractionalDensities)} done");
        }

        internal static void Densities()
        {
            var sdl = new RecordedSdl();
            var (controller, _, device) = Create(sdl);
            ((IHostedGame)controller).Initialize();
            Assert.Equal((800, 480), (device.BackBufferWidth, device.BackBufferHeight));

            void Change(float density, float content)
            {
                (sdl.Density, sdl.Content) = (density, content);
                sdl.Calls.Clear();
                device.Calls.Clear();
                Call(controller, "DeferDisplayScaleChange"); // the event; the rest when the displays are stable
                Call(controller, "ApplyHeldDisplayWork");
            }

            // to a display with twice the pixels, and back: the points stay
            Change(2, 1);
            Assert.Equal((800, 480), sdl.Points);
            Assert.Equal((1600, 960), (device.BackBufferWidth, device.BackBufferHeight));
            Assert.Equal(new[] { "apply" }, device.Calls);
            Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("size") || c.StartsWith("position"));

            Change(1, 1);
            Assert.Equal((800, 480), sdl.Points);
            Assert.Equal((800, 480), (device.BackBufferWidth, device.BackBufferHeight));
            Assert.Equal(new[] { "apply" }, device.Calls);

            // Windows: the density stays 1, and the window grows with its content, as with FNA's
            Change(1, 1.5f);
            Assert.Equal((1200, 720), sdl.Points);
            Assert.Equal((1200, 720), (device.BackBufferWidth, device.BackBufferHeight));

            // both at once
            Change(2, 1);
            Assert.Equal((800, 480), sdl.Points);
            Assert.Equal((1600, 960), (device.BackBufferWidth, device.BackBufferHeight));

            SDL_SetEventFilter(null, IntPtr.Zero);
            Console.WriteLine($"{nameof(Densities)} done");
        }
    }
}
