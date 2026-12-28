// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using ClassicUO.Configuration;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.Gles;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Renderer;
using ClassicUO.Host;
using ClassicUO.Loop;
using ClassicUO.Network;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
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

        /// <summary>The way of a lost FNA device: nothing more is drawn, the title says so, and closing the window saves and ends
        /// without the device's teardown. Also when a start that failed is waiting to be told: the loss was the reason.</summary>
        [Theory]
        [InlineData(nameof(LostContext))]
        [InlineData(nameof(LostContextInTheStart))]
        [InlineData(nameof(LostContextOutsideAFrame))]
        public void TheClientCloses_WithSettingsSaved(string how)
        {
            string output = RunChild(how);
            Assert.Contains("saves: Exiting True 1", output);
            Assert.Contains("GL_GUILTY_CONTEXT_RESET", output);
            int swapsAfterTheLoss = how == nameof(LostContext) ? 1 : 0; // lost in a frame: its Present swaps before it asks
            Assert.Contains($"turns after the loss: 3, swaps {swapsAfterTheLoss}, OpenGL calls: none", output);
            Assert.Contains($"title: {DeviceLostRule.DisconnectedTitle}", output);

            // only here was one waiting at the loss
            if (how == nameof(LostContextOutsideAFrame))
            {
                Assert.Contains("screenshot waiting: False", output);
            }
        }

        /// <summary>A loss after the last question, which no present asks for any more: in the last frame before the window is
        /// closed, and while nothing is drawn. No texture, no context is released then.</summary>
        [Theory]
        [InlineData(nameof(LostContextInTheLastFrame), "")]
        [InlineData(nameof(LostContextInTheLastFrameWithoutNotices), "")]
        [InlineData(nameof(LostContextWhileNothingIsDrawn), "taken after 1000 ms")]
        [InlineData(nameof(LostContextWhileNothingIsDrawnWithoutNotices), "taken after 5000 ms")]
        public void ALossThatNoPresentAsksFor_IsTaken_BeforeAnythingIsReleased(string how, string taken)
        {
            string output = RunChild(how);
            Assert.Contains(taken, output);
            Assert.Contains("swaps after the loss: 0, OpenGL calls: none, context destroyed: False", output);
            Assert.Contains("saves: Exiting True 1", output);
        }

        [Fact]
        public void AnEndWithoutExiting_AsksForALossToo() => RunChild(nameof(LostContextBeforeUnload));

        [Fact]
        public void TheEndOfAScene_AsksForALossFirst() => RunChild(nameof(LostContextBeforeAnotherScene));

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

        // SDL's dummy driver has no OpenGL: a PC whose driver offers nothing. FNA needs a driver that makes do without a real
        // window, which is D3D11 only; the way back itself is tested everywhere (GlesHostTests)
        [WindowsFact]
        public void NoEs3_StartsFna_AndTellsThePlayer()
        {
            string output = RunChild(nameof(NoEs3), driver: "D3D11");
            Assert.Contains("graphics_backend gles refused: ", output);
            Assert.Contains("graphics backend: FNA", output);
        }

        internal static void NoEs3()
        {
            GameController controller = StartWith(new Settings { GraphicsBackend = "gles", OwnWindow = true, WorldRendererSetting = "compatibility" }, out var host);
            Assert.IsType<FnaHost>(host.Graphics);
            Assert.NotNull(controller.FnaGraphicsHost);
            SDL_free(SDL_GetWindows(out int windows));
            Assert.Equal(1, windows); // the attempt's is gone
            Assert.True(SDL_GetWindowFlags(controller.Window.Handle).HasFlag(SDL_WindowFlags.SDL_WINDOW_HIDDEN));
            Assert.Null(SDL_GetHint(SDL_HINT_OPENGL_ES_DRIVER));
            Assert.Equal("1", SDL_GetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS)); // FNA's; the end of a window sets 0

            List<string> told = Told();
            Assert.Contains("OpenGL ES", Assert.Single(told));
            Assert.DoesNotContain("SDL", told[0]);
            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(NoEs3)} done");
        }

        // ---- on our OpenGL ES host, with a recorded window system and OpenGL ----

        private static (GameController, GlesHostTests.System_) CreateGles(RecordedSdl sdl, int maxTexture = 16384) =>
            CreateGles(sdl, new Content(), maxTexture);

        private static (GameController, GlesHostTests.System_) CreateGles(RecordedSdl sdl, Content content, int maxTexture = 16384, bool notices = true)
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false };
            Settings.CustomSettingsFilepath = Path.Combine(AppContext.BaseDirectory, $"own-window-{Environment.ProcessId}.json");
            CUOEnviroment.NoMessageBox = true;
            var system = new GlesHostTests.System_();
            system.Gl.MaxTexture = system.Gl.MaxRenderbuffer = maxTexture; // read when the device is made
            system.Extensions = notices ? system.Extensions : "";
            var controller = new GameController(_ => new SdlGameHost(content, sdl, () => new GlesHost(system, false, null, Images.SavePng), false));
            content.Game = controller;
            ClassicUO.Client.UseForTests(controller);

            return (controller, system);
        }

        // as GameController.Load leaves it, without a pack
        private static void Background(GameController controller)
        {
            SolidColorTextureCache.Initialize(controller.Gfx);
            Get<RenderTargets>(controller, "_renderTargets").InitializeBackground(() => controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8));
        }

        private static void DrawFrame(GameController controller)
        {
            ((IHostedGame)controller).Draw(default);
            ((IHostedGame)controller).EndFrame();
        }

        private static string[] Screenshots()
        {
            string folder = Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", "Screenshots");

            return Directory.Exists(folder) ? Directory.GetFiles(folder, $"screenshot_*_{Environment.ProcessId}.png") : Array.Empty<string>();
        }

        // OpenGL ES leaves the back buffer undefined after a swap
        [Fact]
        public void AScreenshot_IsReadBeforeTheSwap_NotAfterIt() => RunChild(nameof(ScreenshotOrder));

        internal static void ScreenshotOrder()
        {
            var (controller, system) = CreateGles(new RecordedSdl());
            ((IHostedGame)controller).Initialize();
            Background(controller);
            DrawFrame(controller);
            system.Gl.Calls.Clear();

            controller.TakeScreenshot(); // as PrintScreen or DevBench: between a swap and the next draw
            Assert.DoesNotContain(system.Gl.Calls, c => c.StartsWith("read:"));
            Assert.Empty(Screenshots());
            Assert.True(Get<bool>(controller, "_changePending")); // a client that draws only on change draws for it

            DrawFrame(controller);
            int read = system.Gl.Calls.FindIndex(c => c.StartsWith("read:fb0 ")), swap = system.Gl.Calls.IndexOf("swap");
            Assert.True(read >= 0 && read < swap, $"read at {read}, swap at {swap}");
            File.Delete(Assert.Single(Screenshots()));

            system.Gl.Calls.Clear();
            DrawFrame(controller);
            Assert.DoesNotContain(system.Gl.Calls, c => c.StartsWith("read:")); // once
            Console.WriteLine($"{nameof(ScreenshotOrder)} done");
        }

        // the back buffer is the window's texture there, which cannot be read: the client must say that it will
        [Fact]
        public void AScreenshot_OnSdlGpu_IsAnnounced() => RunChild(nameof(AnnouncedScreenshot));

        internal static void AnnouncedScreenshot()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new SdlWindowApi(), gpu, new List<string>());
            gpu.WindowPixels = (800, 480);
            ((IHostedGame)controller).Initialize();
            Background(controller);
            DrawFrame(controller);
            gpu.Take();
            DrawFrame(controller);
            Assert.DoesNotContain(gpu.Take(), c => c.StartsWith("blit")); // an ordinary frame is a direct one
            controller.TakeScreenshot();
            DrawFrame(controller);
            File.Delete(Assert.Single(Screenshots()));
            Assert.Contains(gpu.Take(), c => c.StartsWith("blit"));
            DrawFrame(controller);
            Assert.DoesNotContain(gpu.Take(), c => c.StartsWith("blit"));
            Console.WriteLine($"{nameof(AnnouncedScreenshot)} done");
        }

        // PopInStats asks in the scene's drawing, GeometryProbe after the composite
        [Fact]
        public void AWorldShot_AskedForWhileDrawing_IsNotLost()
        {
            string output = RunChild(nameof(LateWorldShots));
            Assert.Contains("asked early", output);
            Assert.Contains("asked late", output);
            Assert.DoesNotContain("asked in vain", output);
            Assert.Contains("World shot not saved", output);
        }

        private sealed class AskingScene : ClassicUO.Game.Scenes.Scene
        {
            public Action Asks;

            public override bool Draw(UltimaBatcher2D batcher, RenderTargets renderTargets)
            {
                Action asks = Asks;
                Asks = null;
                asks?.Invoke();

                return true;
            }
        }

        internal static void LateWorldShots()
        {
            string folder = Directory.CreateTempSubdirectory().FullName, early = Path.Combine(folder, "early.png"), late = Path.Combine(folder, "late.png");
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new SdlWindowApi(), gpu, new List<string>());
            Log.Start(LogTypes.All);
            gpu.WindowPixels = (800, 480);
            ((IHostedGame)controller).Initialize();
            Background(controller);
            var scene = new AskingScene();
            scene.Camera.Bounds = new Rectangle(0, 0, 320, 200);
            scene.Load();
            controller.SetSceneForTests(scene);
            DrawFrame(controller);

            scene.Asks = () => controller.RequestWorldShot(early, "asked early"); // nothing is on the back buffer yet
            DrawFrame(controller);
            Assert.True(File.Exists(early));
            Assert.False(controller.WorldShotPending);

            scene.Asks = () =>
            {
                controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                controller.Batcher.Begin(); // as the text of the death screen: the frame has the window's texture now
                controller.Batcher.Draw(SolidColorTextureCache.GetTexture(Color.White), new Rectangle(0, 0, 8, 8), Vector3.UnitZ, 0f);
                controller.Batcher.End();
                controller.RequestWorldShot(late, "asked late");
            };
            Set(controller, "_changePending", false);
            DrawFrame(controller);
            Assert.False(File.Exists(late));
            Assert.True(controller.WorldShotPending); // kept
            Assert.True(Get<bool>(controller, "_changePending")); // and the next frame comes, also on change only
            string other = Path.Combine(folder, "other.png");
            controller.RequestWorldShot(other); // DevBench, between the frames: it does not take the other's place
            DrawFrame(controller);
            Assert.True(File.Exists(late));
            Assert.True(File.Exists(other));
            Assert.False(controller.WorldShotPending);

            // a shot that cannot be made says so, and does not say that it was
            controller.RequestWorldShot(Path.Combine(folder, "none.png"), "asked in vain");
            gpu.FailSubmits = true;
            DrawFrame(controller);
            Assert.False(controller.WorldShotPending);
            controller.SetSceneForTests(null);
            Directory.Delete(folder, true);
            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(LateWorldShots)} done");
        }

        [Fact]
        public void AFullSizeView_OfAWindowAboveTheLimit_FillsIt() => RunChild(nameof(FullSizeAboveTheLimit));

        internal static void FullSizeAboveTheLimit()
        {
            var sdl = new RecordedSdl();
            var (controller, _) = CreateGles(sdl, maxTexture: 4096);
            ((IHostedGame)controller).Initialize();
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam(); // the gump art of the view's button
            typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile)).SetValue(null, new Profile());
            var world = new ClassicUO.Game.World();
            var scene = new ClassicUO.Game.Scenes.GameScene(world);
            controller.SetSceneForTests(scene);
            var view = new ClassicUO.Game.UI.Gumps.WorldViewportGump(world, scene);
            ClassicUO.Client.UseForTests(controller);

            void FullSize(int width, int height)
            {
                sdl.Points = (width, height);
                Call(controller, "WindowOnClientSizeChanged"); // the back buffer follows the window
                view.ResizeGameWindow(new Point(width, height));
                view.SetGameWindowPosition(new Point(-5, -5));
                controller.RefreshGeometry();
            }

            FullSize(5120, 2880);
            Assert.Equal(new Rectangle(0, 0, 4096, 2304), scene.Camera.Bounds);
            Assert.Equal((4096, 2304), (controller.ClientBounds.Width, controller.ClientBounds.Height)); // what Options takes
            Assert.Equal((4096, 2304), (controller.Geometry.WorldWidth, controller.Geometry.WorldHeight));
            Assert.Equal(new Rectangle(0, 0, 5120, 2880), controller.Geometry.WorldOnScreen);
            Assert.Equal(new Point(4095, 2303), controller.Geometry.WindowToUi(5119, 2879));
            Assert.Equal(new Point(2048, 1152), controller.Geometry.WindowToUi(2560, 1440));

            // below the limit: as ever
            FullSize(2561, 1441);
            Assert.Equal(new Rectangle(0, 0, 2561, 1441), scene.Camera.Bounds);
            Assert.Equal(new Rectangle(0, 0, 2561, 1441), controller.Geometry.WorldOnScreen);
            Console.WriteLine($"{nameof(FullSizeAboveTheLimit)} done");
        }

        // a gump may be 4096 wide: with less it would fail only when it is opened
        [Fact]
        public void ADevice_TooSmallForTheLargestGump_IsRefusedAtTheStart() => RunChild(nameof(SmallDevice));

        internal static void SmallDevice()
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false };
            CUOEnviroment.NoMessageBox = true;
            var sdl = new RecordedSdl();
            var small = new GlesHostTests.System_();
            small.Gl.MaxTexture = 2048;
            string refused = null;

            var controller = new GameController(game => new SdlGameHost(game, sdl, () => new GlesHost(small, false, null), false, startAgain: (_, reason) =>
            {
                refused = reason;
                Assert.Equal($"destroy {RecordedSdl.Handle}", sdl.Calls[^1]); // the next one gets its own window

                var enough = new GlesHostTests.System_(); // the fake made last is the one that is called
                enough.Gl.MaxTexture = 4096;

                return new GlesHost(enough, false, null);
            }));

            Assert.Contains("2048", refused);
            Assert.Equal(4096, controller.Gfx.MaxTextureSize);
            Console.WriteLine($"{nameof(SmallDevice)} done");
        }

        // a lost context makes buffers and takes writes as if nothing were wrong
        [Fact]
        public void AContextLostWhileTheBatcherIsMade_IsRefused() => RunChild(nameof(LostWithTheBatcher));

        internal static void LostWithTheBatcher()
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false };
            CUOEnviroment.NoMessageBox = true;
            var good = new GlesHostTests.System_();
            good.Gl.LostIn = "glGenBuffers";
            good.Gl.LostInCall = int.MaxValue;
            new GameController(game => new SdlGameHost(game, new RecordedSdl(), () => new GlesHost(good, false, null), false));
            int calls = int.MaxValue - good.Gl.LostInCall;

            var bad = new GlesHostTests.System_();
            (bad.Gl.LostIn, bad.Gl.LostInCall) = ("glGenBuffers", calls); // the last one: the batcher's
            string refused = null;
            var controller = new GameController(game => new SdlGameHost(game, new RecordedSdl(), () => new GlesHost(bad, false, null), false, startAgain: (_, reason) =>
            {
                refused = reason;

                return new GlesHost(new GlesHostTests.System_(), false, null);
            }));

            Assert.Contains("lost", refused);
            Assert.False(controller.Gfx.IsLost);
            Console.WriteLine($"{nameof(LostWithTheBatcher)} done");
        }

        // what the player types or drags: larger than the device's targets, the camera would show more than is drawn
        [Fact]
        public void AView_IsNoLargerThanTheDevicesTargets() => RunChild(nameof(ViewAboveTheLimit));

        internal static void ViewAboveTheLimit()
        {
            var (controller, _) = CreateGles(new RecordedSdl(), maxTexture: 4096);
            ((IHostedGame)controller).Initialize();
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
            var profile = new Profile { GameWindowSize = new Point(6000, 5000) };
            typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile)).SetValue(null, profile);
            var world = new ClassicUO.Game.World();
            var scene = new ClassicUO.Game.Scenes.GameScene(world);
            var view = new ClassicUO.Game.UI.Gumps.WorldViewportGump(world, scene);
            ClassicUO.Client.UseForTests(controller);
            var limit = new Point(4096, 4096);

            scene.ApplyProfileViewport(profile);
            Assert.Equal(limit, new Point(scene.Camera.Bounds.Width, scene.Camera.Bounds.Height));
            Assert.Equal(limit, view.ResizeViewport(new Point(6000, 5000)));
            view.SetViewportSize(new Point(7000, 4200));
            Assert.Equal(limit, new Point(scene.Camera.Bounds.Width, scene.Camera.Bounds.Height));
            Console.WriteLine($"{nameof(ViewAboveTheLimit)} done");
        }

        // a client that draws only on change would leave the old picture until something else changes
        [Fact]
        public void AFrameThatWasNotShown_IsDrawnAgain() => RunChild(nameof(FailedPresents));

        internal static void FailedPresents()
        {
            var (gles, system) = CreateGles(new RecordedSdl());
            Check(gles, fails => system.SwapFails = fails);

            var gpu = new FakeSdlGpu();
            Check(CreateSdlGpu(new SdlWindowApi(), gpu, new List<string>()), fails => gpu.FailSwapchain = fails);
            Console.WriteLine($"{nameof(FailedPresents)} done");

            static void Check(GameController controller, Action<bool> fail)
            {
                ((IHostedGame)controller).Initialize();
                Background(controller);
                DrawFrame(controller);
                Set(controller, "_changePending", false);
                Kept(controller, true);
                fail(true);
                ((IHostedGame)controller).EndFrame();
                Assert.True(Get<bool>(controller, "_changePending"));
                Assert.Equal((false, false, false), Kept(controller, null)); // drawn again with the frame
                Kept(controller, true);
                fail(false);
                controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default); // the picture that was lost, again
                Set(controller, "_changePending", false);
                ((IHostedGame)controller).EndFrame();
                Assert.False(Get<bool>(controller, "_changePending"));
                Assert.Equal((true, true, true), Kept(controller, null));
            }

            // the recordings of the UI and the baked border
            static (bool Gumps, bool Final, bool Border) Kept(GameController controller, bool? set)
            {
                const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object cache = typeof(GameController).GetField("_uiCache", Fields)!.GetValue(controller)!;
                object targets = typeof(GameController).GetField("_renderTargets", Fields)!.GetValue(controller)!;
                object bake = ((RenderTargets)targets).BorderBakeState;

                return (One(cache.GetType().GetField("Gumps")!.GetValue(cache)!, "Valid"), One(cache.GetType().GetField("Final")!.GetValue(cache)!, "Valid"), One(bake, "_valid"));

                bool One(object owner, string name)
                {
                    if (owner.GetType().GetField(name, Fields) is { } field)
                    {
                        if (set is { } value) field.SetValue(owner, value);

                        return (bool)field.GetValue(owner)!;
                    }

                    PropertyInfo property = owner.GetType().GetProperty(name, Fields)!;
                    if (set is { } on) property.SetValue(owner, on);

                    return (bool)property.GetValue(owner)!;
                }
            }
        }

        // the driver refused vsync, so no present blocks: the display's rate is the only limit
        [Fact]
        public void ARefusedVSync_LeavesTheDisplayRate() => RunChild(nameof(RefusedVSync));

        internal static void RefusedVSync()
        {
            var (controller, system) = CreateGles(new RecordedSdl());
            ((IHostedGame)controller).Initialize();
            Settings.GlobalSettings.PresentAtDisplayRate = true;
            Settings.GlobalSettings.FPS = 0;
            Settings.GlobalSettings.VsyncPresentOnChange = false;
            Set(controller, "_displayProbeAt", long.MaxValue); // the fake window is on no display
            Set(controller, "_displayPeriod", System.Diagnostics.Stopwatch.Frequency / 60);

            controller.GraphicsHost.SetVSync(true);
            Assert.False(Capped());
            controller.GraphicsHost.SetVSync(false);
            Assert.True(Capped());
            system.IntervalRefused = true;
            controller.GraphicsHost.SetVSync(true);
            Assert.Equal((true, false), (controller.GraphicsHost.VSync, controller.GraphicsHost.VSyncInForce));
            Assert.True(Capped());
            Console.WriteLine($"{nameof(RefusedVSync)} done");

            bool Capped()
            {
                typeof(GameController).GetMethod("DisplayDrawDue", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, [false, false]);

                return Get<bool>(controller, "_displayCapActive");
            }
        }

        // refused by the other settings, before any window: the player hears of it once
        [WindowsFact]
        public void GlesWithoutOwnWindow_StartsFna_AndTellsThePlayerOnce() =>
            Assert.Contains("own_window", RunChild(nameof(GlesWithoutOwnWindow), driver: "D3D11"));

        internal static void GlesWithoutOwnWindow() => RefusedStart(nameof(GlesWithoutOwnWindow),
            new Settings { GraphicsBackend = "gles", OwnWindow = false, WorldRendererSetting = "compatibility" }, typeof(FnaGameHost), "own_window");

        [WindowsFact]
        public void GlesWithAnAutoRenderer_StartsFna_AndTellsThePlayerOnce() => RunChild(nameof(GlesWithAuto), driver: "D3D11");

        internal static void GlesWithAuto() => RefusedStart(nameof(GlesWithAuto),
            new Settings { GraphicsBackend = "gles", OwnWindow = true, WorldRendererSetting = "auto" }, typeof(SdlGameHost), "world_renderer");

        private static void RefusedStart(string name, Settings settings, Type expected, string reason)
        {
            using (GameController controller = StartWith(settings, out var host))
            {
                Assert.IsType(expected, host);
                Assert.IsType<FnaHost>(host.Graphics);
                List<string> told = Told();
                Assert.Contains(reason, Assert.Single(told));
            }

            Assert.True(Log.Flush());
            Console.WriteLine($"{name} done");
        }

        // ---- SDL_GPU and auto ----

        private static readonly BackendStep[] _all = [new(GraphicsBackend.Gles), new(GraphicsBackend.SdlGpu, "direct3d12"), new(GraphicsBackend.SdlGpu, "vulkan")];

        // Our three backends on fakes, each refused at another step; in a process of its own for RendererStartup's state.
        private static SdlGameHost StartOnFakes(string setting, BackendStep[] steps, RecordedSdl sdl, GlesHostTests.System_ gles, Dictionary<string, FakeSdlGpu> gpus, bool debug = false,
            string world = "compatibility")
        {
            Settings.GlobalSettings = new Settings { GraphicsBackend = setting, OwnWindow = true, WorldRendererSetting = world };
            Log.Start(LogTypes.All);
            RendererStartup.ChooseBackend(true);

            GfxHost Make(BackendStep step, out string driver, out string reason)
            {
                if (step.Backend == GraphicsBackend.Gles)
                {
                    return GlesHost.TryProbe(gles, out driver, out reason) ? new GlesHost(gles, true, null) : null;
                }

                driver = "";
                FakeSdlGpu gpu = gpus[step.Driver];

                return SdlGpuHost.TryProbe(gpu, step.Driver, false, out reason) ? new SdlGpuHost(gpu, step.Driver, true, true) { DebugMode = debug } : null;
            }

            var start = new BackendStart(steps, Make, () => new FnaHost(new FakeFnaHostDevice(), false, false), debug);

            return new SdlGameHost(null, sdl, start.Next, false, startAgain: start.Again);
        }


        private static Dictionary<string, FakeSdlGpu> Gpus() => new() { ["direct3d12"] = new FakeSdlGpu("direct3d12"), ["vulkan"] = new FakeSdlGpu(),
            ["metal"] = new FakeSdlGpu("metal") { Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL } };

        [Fact]
        public void Auto_TriesInOrder_AndNamesEachRefusal()
        {
            string output = RunChild(nameof(AutoInOrder));
            int es = output.IndexOf("graphics_backend gles refused: "), d3d12 = output.IndexOf("graphics_backend sdlgpu refused: Direct3D 12: "), vulkan = output.IndexOf("graphics_backend sdlgpu refused: Vulkan: ");
            Assert.True(es >= 0 && es < d3d12 && d3d12 < vulkan, output);
            Assert.Contains("no OpenGL here", output);
            Assert.Contains("; trying Direct3D 12", output);
            Assert.Contains("no direct3d12 here (driver: Card, SDL_GPU direct3d12); trying Vulkan", output); // SDL's words, adapter and driver
            Assert.Contains("no vulkan here; starting on FNA", output);
        }

        internal static void AutoInOrder()
        {
            var gles = new GlesHostTests.System_ { Fails = "context", Error = "no OpenGL here" };
            Dictionary<string, FakeSdlGpu> gpus = Gpus();
            (gpus["direct3d12"].FailClaim, gpus["direct3d12"].Reason) = (true, "no direct3d12 here");
            (gpus["vulkan"].FailDevice, gpus["vulkan"].Reason) = (true, "no vulkan here");
            SdlGameHost host = StartOnFakes("auto", _all, new RecordedSdl(), gles, gpus);
            Assert.IsType<FnaHost>(host.Graphics);
            Assert.Null(RendererStartup.BackendNotice); // the player asked for none of them

            // the first one that starts is taken, and the later ones are not asked
            gpus = Gpus();
            host = StartOnFakes("auto", _all, new RecordedSdl(), gles, gpus);
            Assert.Equal("SDL_GPU direct3d12", host.Graphics.DriverName);
            Assert.True(host.Graphics.VSync);
            Assert.Equal(PresentModeKind.Mailbox, host.Graphics.PresentMode);
            Assert.Empty(gpus["vulkan"].Calls);
            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(AutoInOrder)} done");
        }

        [Fact]
        public void AGpuRendererThatCannotStart_NamesFnaAsAWayOut_OnlyOnOurDevice()
        {
            Assert.Contains("\"graphics_backend\" to \"fna\"", GpuDeviceLost.WorldSetupText("no pack", true));
            Assert.DoesNotContain("graphics_backend", GpuDeviceLost.WorldSetupText("no pack", false));
            Assert.All(new[] { true, false }, own => Assert.Contains("Reason: no pack", GpuDeviceLost.WorldSetupText("no pack", own)));
        }

        [Fact]
        public void OurDevice_CarriesTheGpuWorld() => RunChild(nameof(GpuWorldOnOurs));

        internal static void GpuWorldOnOurs()
        {
            foreach ((string world, string driver, string error, string summary) in new[]
                     {
                         ("gpu", "vulkan", null, "gpu: Gpu (SDL_GPU vulkan, Card)"), ("auto", "direct3d12", null, "auto: Gpu (SDL_GPU direct3d12, Card)"),
                         ("auto", "vulkan", "no pack", "auto: Legacy (no pack; SDL_GPU vulkan, Card)"), ("gpu", "metal", null, "gpu: Gpu (SDL_GPU metal, Card)")
                     })
            {
                SdlGameHost host = StartOnFakes("sdlgpu", [new(GraphicsBackend.SdlGpu, driver)], new RecordedSdl(), null, Gpus(), world: world);
                RendererStartup.BeforeDevice();
                RendererStartup.AfterDevice(host.Graphics, () => error);
                Assert.Equal(summary, RendererStartup.Summary);
                Assert.Equal(error == null, RendererStartup.GpuAvailable);
                Assert.Equal(error == null ? "gpu" : "legacy", Settings.GlobalSettings.WorldRenderer);
                host.Dispose();
            }

            Console.WriteLine($"{nameof(GpuWorldOnOurs)} done");
        }

        [Fact]
        public void SoftwareAdapter_IsNamedInTheLog()
        {
            string output = RunChild(nameof(SoftwareAdapter));
            Assert.Equal(3, output.Split("software graphics adapter: Microsoft Basic Render Driver").Length); // for both that have it, and not for the card
        }

        internal static void SoftwareAdapter()
        {
            foreach ((string world, string adapter) in new[] { ("compatibility", "Microsoft Basic Render Driver"), ("auto", "Microsoft Basic Render Driver"), ("auto", "Card") })
            {
                Dictionary<string, FakeSdlGpu> gpus = Gpus();
                gpus["direct3d12"].AdapterName = adapter;
                SdlGameHost host = StartOnFakes("sdlgpu", [new(GraphicsBackend.SdlGpu, "direct3d12")], new RecordedSdl(), null, gpus, world: world);
                RendererStartup.BeforeDevice();
                RendererStartup.AfterDevice(host.Graphics, () => null);
                Assert.Equal(adapter == "Card", RendererStartup.GpuAvailable);
                host.Dispose();
            }

            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(SoftwareAdapter)} done");
        }

        [Fact]
        public void AFailedStart_LeavesNoWindowAndNoDevice() => RunChild(nameof(FailedSteps));

        internal static void FailedSteps()
        {
            foreach (string what in new[] { "probe", "window", "device", "claim", "shaders", "memory", "pipeline" })
            {
                var sdl = new RecordedSdl { FailuresLeft = what == "window" ? 1 : 0 };
                Dictionary<string, FakeSdlGpu> gpus = Gpus();
                FakeSdlGpu bad = gpus["direct3d12"];

                switch (what)
                {
                    case "probe": bad.FailDevice = true; break;
                    case "device": bad.GivesDriver = "vulkan"; break;
                    case "claim": bad.FailClaim = true; break;
                    case "memory": bad.FailTransferBuffers = true; break;
                    case "shaders": bad.NoPipelineFor = _ => true; break;
                    case "pipeline": bad.NoPipelineFor = p => bad.Pipelines.Count > 3; break;
                }

                SdlGameHost host = StartOnFakes("sdlgpu", _all[1..], sdl, null, gpus);
                Assert.Equal((what, "SDL_GPU vulkan"), (what, host.Graphics.DriverName));
                Assert.Equal((what, 0, 0), (what, bad.Alive, bad.Windows.Count));
                Assert.Empty(bad.Errors);
                int made = sdl.Calls.FindAll(c => c.StartsWith("create")).Count, gone = sdl.Calls.FindAll(c => c.StartsWith("destroy")).Count;
                Assert.Equal((what, what == "probe" ? 1 : 2, what is "probe" or "window" ? 0 : 1), (what, made, gone)); // a refused window is none
                Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("hint"));
                Assert.Null(RendererStartup.BackendNotice); // what was asked for runs
                host.Dispose();
                Assert.Equal((what, 0), (what, gpus["vulkan"].Alive));
            }

#if CUO_DEVTOOLS
            // in debug mode a Vulkan device after the one of Direct3D 12 can end the process, so the start ends here
            var last = new RecordedSdl();
            Dictionary<string, FakeSdlGpu> debug = Gpus();
            debug["direct3d12"].FailClaim = true;
            var error = Assert.Throws<WindowRefusedException>(() => StartOnFakes("sdlgpu", _all[1..], last, null, debug, debug: true));
            Assert.Contains("fake reason", error.Message);
            Assert.True(debug["direct3d12"].Debug);
            Assert.Equal(0, debug["direct3d12"].Alive);
            Assert.Empty(debug["vulkan"].Calls);
            Assert.Contains($"destroy {RecordedSdl.Handle}", last.Calls);
#endif
            Console.WriteLine($"{nameof(FailedSteps)} done");
        }

        [Fact]
        public void NothingStarts_TellsThePlayerWhatWasTried() => RunChild(nameof(NothingStarts));

        internal static void NothingStarts()
        {
            var sdl = new RecordedSdl { Fails = true };
            Dictionary<string, FakeSdlGpu> gpus = Gpus();
            (gpus["direct3d12"].FailDevice, gpus["direct3d12"].Reason) = (true, "no shader model");
            Exception error = Assert.ThrowsAny<InvalidOperationException>(() => StartOnFakes("auto", _all, sdl, new GlesHostTests.System_(), gpus));
            SdlGameHost.ShowMissingHardware(sdl, null, error);
            string told = Assert.Single(sdl.Calls, c => c.StartsWith("error"));
            Assert.Contains("suitable graphics device", told);
            Assert.Contains("OpenGL ES: SDL could not make the window: the reason", told);
            Assert.Contains("Direct3D 12: no SDL_GPU device with direct3d12: no shader model", told);
            Assert.Contains("Vulkan: SDL could not make the window: the reason", told);
            Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("destroy") || c == "show");
            Assert.Equal(0, gpus["direct3d12"].Alive + gpus["vulkan"].Alive);
            Console.WriteLine($"{nameof(NothingStarts)} done");
        }

        // SDL's dummy driver gives no window that a driver can draw on: the real start, down to FNA
        [WindowsFact]
        public void SdlGpuRefused_StartsFna_AndTellsThePlayerWhy()
        {
            string output = RunChild(nameof(SdlGpuRefused), driver: "D3D11");
            Assert.Contains("graphics_backend sdlgpu refused: Direct3D 12: ", output);
            Assert.Contains("graphics_backend sdlgpu refused: Vulkan: ", output);
            Assert.DoesNotContain("PixEventRuntime.dll:", output); // left by the start of the device, not the reason
            Assert.Contains("graphics backend: FNA", output);
        }

        internal static void SdlGpuRefused()
        {
            GameController controller = StartWith(new Settings { GraphicsBackend = "sdlgpu", OwnWindow = true, WorldRendererSetting = "compatibility" }, out var host);
            Assert.IsType<FnaHost>(host.Graphics);
            SDL_free(SDL_GetWindows(out int windows));
            Assert.Equal(1, windows);
            Assert.Null(SDL_GetHint("SDL_GPU_DRIVER"));
            Assert.Equal("1", SDL_GetHint(SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS));

            List<string> told = Told();
            Assert.Contains("Direct3D 12: ", Assert.Single(told));
            Assert.Contains("Vulkan: ", told[0]);
            Assert.Contains("\"graphics_backend\" to \"fna\"", told[0]);
            Assert.NotNull(controller.FnaGraphicsHost);
            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(SdlGpuRefused)} done");
        }

        [WindowsFact]
        public void AutoWithTheGpuRenderer_TriesVulkanFirst_AndOnlyTheLogSaysThatFnaStarts()
        {
            string output = RunChild(nameof(AutoWithTheGpuRenderer), driver: "D3D11");
            int vulkan = output.IndexOf("graphics_backend sdlgpu refused: Vulkan: "), d3d12 = output.IndexOf("graphics_backend sdlgpu refused: Direct3D 12: ");
            Assert.True(vulkan >= 0 && vulkan < d3d12, output);
            Assert.DoesNotContain("gles refused", output);
        }

        internal static void AutoWithTheGpuRenderer()
        {
            using (StartWith(new Settings { GraphicsBackend = "auto", OwnWindow = true, WorldRendererSetting = "gpu" }, out var host))
            {
                Assert.IsType<FnaHost>(host.Graphics);
                Assert.Null(RendererStartup.BackendNotice);
            }

            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(AutoWithTheGpuRenderer)} done");
        }

        // a resize without memory: no event asks again, so the client does, once a second
        [Fact]
        public void AResizeWithoutMemory_IsAskedAgain_OnceASecond() => RunChild(nameof(ResizeWithoutMemory));

        internal static void ResizeWithoutMemory()
        {
            var gpu = new FakeSdlGpu();
            var log = new List<string>();
            GameController controller = CreateSdlGpu(new SdlWindowApi(), gpu, log);
            ((IHostedGame)controller).Initialize();
            int asked = 0;
            bool full = true;
            gpu.NoMemoryFor = info =>
            {
                asked++;

                return full;
            };
            Assert.True(SDL_SetWindowSize(controller.Window.Handle, 1000, 700));
            Call(controller, "SyncBackBufferToWindow");
            GfxHost host = controller.GraphicsHost;
            Assert.Equal((800, 480, 1000, 700), (host.BackBufferWidth, host.BackBufferHeight, host.RequestedWidth, host.RequestedHeight));
            int each = asked;
            Assert.True(each > 0);

            // a frame before the retry: all goes by the size that the back buffer has
            full = false;
            Background(controller);
            DrawFrame(controller);
            full = true;
            DrawFrame(controller);
            var targets = Get<RenderTargets>(controller, "_renderTargets");
            Assert.Equal((800, 480), (controller.Geometry.BackBufferWidth, controller.Geometry.BackBufferHeight));
            Assert.Equal((controller.Geometry.UiWidth, controller.Geometry.UiHeight), (targets.UiRenderTarget.Width, targets.UiRenderTarget.Height));
            Assert.Equal(new Point(800, 480), (Point)typeof(GameController).GetMethod("DrawnSize", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(controller, [1000, 700]));
            asked = each;

            for (int ms = 0; ms < 3500; ms += 10)
            {
                Turn(ms);
            }

            Assert.Equal(each * 4, asked); // the resize and three more
            Assert.Single(log);
            full = false;
            Turn(3500);
            Assert.Equal(800, host.BackBufferWidth);
            Turn(4001);
            Assert.Equal((1000, 700), (host.BackBufferWidth, host.BackBufferHeight));
            Assert.Equal(1000, controller.Geometry.BackBufferWidth);
            Assert.True(Get<bool>(controller, "_changePending"));
            Assert.False(controller.BackBufferRetryDue(TimeSpan.FromMinutes(1)));
            Console.WriteLine($"{nameof(ResizeWithoutMemory)} done");

            // as Update
            void Turn(int ms)
            {
                if (controller.BackBufferRetryDue(TimeSpan.FromMilliseconds(ms)))
                {
                    Call(controller, "SyncBackBufferToWindow");
                }
            }
        }

        // the back buffer keeps its size, so the full-size view and what Options takes for it go by that size too
        [Fact]
        public void AFullSizeView_FollowsTheBackBuffer_NotTheWindow() => RunChild(nameof(FullSizeWithoutMemory));

        internal static void FullSizeWithoutMemory()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new SdlWindowApi(), gpu, new List<string>());
            ((IHostedGame)controller).Initialize();
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam(); // the gump art of the view's button
            typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile)).SetValue(null, new Profile { GameWindowFullSize = true });
            var world = new ClassicUO.Game.World();
            var scene = new ClassicUO.Game.Scenes.GameScene(world);
            controller.SetSceneForTests(scene);
            typeof(GameController).GetProperty(nameof(GameController.UO)).SetValue(controller, seam.Game.UO);
            ClassicUO.Client.UseForTests(controller);
            ClassicUO.Game.Managers.UIManager.Add(new ClassicUO.Game.UI.Gumps.WorldViewportGump(world, scene));
            bool full = false;
            gpu.NoMemoryFor = _ => full;

            Assert.True(SDL_SetWindowSize(controller.Window.Handle, 900, 600));
            Call(controller, "SyncBackBufferToWindow");
            View(900, 600);

            full = true;
            Assert.True(SDL_SetWindowSize(controller.Window.Handle, 1000, 700));
            Call(controller, "SyncBackBufferToWindow");
            View(900, 600);
            controller.SetWindowBorderless(true); // asks for another size again
            Assert.NotEqual(900, controller.GraphicsHost.RequestedWidth);
            View(900, 600);

            full = false;
            Assert.True(SDL_SetWindowSize(controller.Window.Handle, 1100, 800));
            Call(controller, "SyncBackBufferToWindow");
            View(1100, 800);
            Console.WriteLine($"{nameof(FullSizeWithoutMemory)} done");

            void View(int width, int height)
            {
                controller.RefreshGeometry();
                Assert.Equal((width, height), (scene.Camera.Bounds.Width, scene.Camera.Bounds.Height));
                Assert.Equal((width, height), (controller.ClientBounds.Width, controller.ClientBounds.Height));
            }
        }

        // The window gives no texture for a while: the client goes on, and the log says it once. The frame is drawn all the same, so what
        // it says of the world and what the target has belong together.
        [Fact]
        public void AFailedPresent_DoesNotEndTheClient() => RunChild(nameof(FailedPresent));

        internal static void FailedPresent()
        {
            var gpu = new FakeSdlGpu();
            var log = new List<string>();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, log);
            ((IHostedGame)controller).Initialize();
            Background(controller);
            DrawFrame(controller);
            var targets = (RenderTargets)typeof(GameController).GetField("_renderTargets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller);
            GfxTarget world = controller.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            World(true, new Vector4(1, 0, 0, 1));
            gpu.FailSwapchain = true;
            World(false, new Vector4(0, 1, 0, 1));
            World(true, new Vector4(1, 0, 0, 1));

            void World(bool complete, Vector4 colour)
            {
                targets.HasCompleteWorld = complete;
                controller.Gfx.BeginPass(world, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(colour));
                controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                ((IHostedGame)controller).EndFrame();
                Assert.Equal((complete, gpu.FailSwapchain), (targets.HasCompleteWorld, controller.GraphicsHost.PresentFailed));
                var pixel = new byte[4];
                Assert.True(controller.Gfx.ReadPixels(world, new Rectangle(0, 0, 1, 1), pixel));
                Assert.Equal(new byte[] { (byte)(colour.X * 255), (byte)(colour.Y * 255), 0, 255 }, pixel);
            }

            for (int i = 0; i < 10; i++)
            {
                DrawFrame(controller);
            }

            Assert.Contains("could not show a frame", Assert.Single(log));
            gpu.FailSwapchain = false;
            gpu.Shown = null;
            DrawFrame(controller);
            Assert.NotNull(gpu.Shown);
            Assert.False(GpuDeviceLost.Surviving);
            Console.WriteLine($"{nameof(FailedPresent)} done");
        }

        /// <summary>A submit that fails without a word of a loss ends the drawing, not the session: exit code 0, not the 0xDEAD of an
        /// automated run.</summary>
        [Fact]
        public void Survives_WithTheConnectionOpen()
        {
            string output = RunChild(nameof(LostSdlGpu));
            Assert.Matches("lost by: a submit failed: fake reason", output);
            Assert.Contains("turns after the loss: 20, connected in each: True, the server still has it: True", output);
            Assert.Contains($"title: {DeviceLostRule.ConnectedTitle}", output);
        }

        [Fact]
        public void ClosingTheWindow_SavesAndEnds_WithoutTeardown()
        {
            string output = RunChild(nameof(LostSdlGpu));
            Assert.Contains("saves: Exiting True 1", output);
            Assert.Contains("SDL_GPU calls after the loss: none", output);
        }

        internal static void LostSdlGpu()
        {
            var sdl = new RecordedSdl();
            var gpu = new FakeSdlGpu();
            var content = new Content();
            GameController controller = CreateSdlGpu(sdl, gpu, new List<string>(), content);
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            NetClient.Socket.Connect("127.0.0.1", (ushort)((IPEndPoint)server.LocalEndpoint).Port);
            using Socket session = server.AcceptSocket();
            Assert.True(SpinWait.SpinUntil(() => NetClient.Socket.IsConnected, 10_000));
            int turns = 0, frames = 0;
            bool connected = true, open = false;
            string title = null;

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                string[] calls = [.. gpu.Calls, .. gpu.AfterLoss];
                Console.WriteLine($"lost by: {controller.Gfx?.LostReason}");
                Console.WriteLine($"turns after the loss: {turns}, connected in each: {connected}, the server still has it: {open}");
                Console.WriteLine($"SDL_GPU calls after the loss: {(calls.Length == 0 ? "none" : string.Join(", ", calls))}");
                Console.WriteLine($"title: {title}");
            };

            RunTheClient(nameof(LostSdlGpu), controller, content, () => !sdl.Calls.Contains($"destroy {RecordedSdl.Handle}"), (_, _) =>
            {
                GfxTexture page = null;
                content.Updated = () =>
                {
                    if (!GpuDeviceLost.Surviving)
                    {
                        Assert.True(++frames < 1000, "the loss was never taken");
                        page ??= controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
                        controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default); // the picture of the next present
                        gpu.FailSubmits = gpu.Shown != null;

                        return;
                    }

                    if (turns == 0)
                    {
                        gpu.Lost = true;
                        gpu.Take();
                    }

                    if (turns < 20)
                    {
                        turns++;

                        // what a session goes on with
                        page?.Dispose();
                        page = controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
                        controller.SetWindowSize(900 + turns, 600);
                        controller.SetVSync(turns % 2 == 0);
                        controller.TakeScreenshot();
                        connected &= NetClient.Socket.IsConnected;
                        title = controller.Window.Title;

                        if (turns == 20)
                        {
                            open = session.Connected && !(session.Poll(0, SelectMode.SelectRead) && session.Available == 0);
                            var quit = new SDL_Event { type = (uint)SDL_EventType.SDL_EVENT_QUIT }; // the player closes the window
                            Assert.True(SDL_PushEvent(ref quit));
                        }
                    }
                };
            });
        }

        // ---- device_recreate ----

        [Fact]
        public void ALostDevice_IsMadeAgain_InTheSameUpdate() => RunChild(nameof(RecreatedDevice));

        internal static void RecreatedDevice()
        {
            var sdl = new RecordedSdl();
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(sdl, gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            controller.SetWindowTitle("a title");
            string title = controller.Window.Title;
            Loses(controller, gpu);
            Turn(controller, 100);
            Assert.False(GpuDeviceLost.Surviving);
            Assert.False(GpuSuspend.Active);
            Assert.Equal((1, title, 78), (controller.Gfx.Losses, controller.Window.Title, controller.Window.Handle));
            Assert.True(Get<bool>(controller, "_firstPictureWaits"));
            Assert.InRange(Get<long>(controller, "_firstPictureUntil") - (long)System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalMilliseconds, 1, 5000); // from here on, whenever the first Draw is
            Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("title Graphics device lost")); // nobody hears of it
            gpu.Shown = null;
            Assert.True(((IHostedGame)controller).BeginFrame());
            controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            ((IHostedGame)controller).EndFrame();
            Assert.NotNull(gpu.Shown);
            Assert.False(GpuDeviceLost.IsLost);

            // three in a minute, then the message, and tries from time to time
            Loses(controller, gpu);
            Turn(controller, 111);
            Loses(controller, gpu);
            Turn(controller, 122);
            Assert.Equal(3, controller.Gfx.Losses);
            Loses(controller, gpu);
            gpu.Take();

            for (double at = 123; at < 160; at += 0.5)
            {
                Turn(controller, at);
            }

            Assert.True(GpuDeviceLost.Surviving);
            Assert.Empty(gpu.Take());
            Assert.Empty(gpu.AfterLoss);
            string told = Assert.Single(sdl.Calls, c => c.StartsWith("title Graphics device lost"));
            Assert.Contains("from time to time", told);
            Assert.Contains("restart the client", told);
            Turn(controller, 160);
            Assert.False(GpuDeviceLost.Surviving);
            Assert.Equal(title, controller.Window.Title);

            // eight in all, then none
            for (int i = 5; i <= 8; i++)
            {
                Loses(controller, gpu);
                Turn(controller, i * 100);
                Assert.Equal(i, controller.Gfx.Losses);
            }

            Loses(controller, gpu);
            gpu.Take();
            Turn(controller, 900);
            Turn(controller, 1000);
            Assert.Empty(gpu.Take());
            Assert.Contains("restart the client", controller.Window.Title);
            Assert.DoesNotContain("again", controller.Window.Title);
            Assert.Empty(gpu.AfterLoss);
            Assert.Empty(gpu.Errors);
            Console.WriteLine($"{nameof(RecreatedDevice)} done");
        }

        [Fact]
        public void WithoutDeviceRecreate_NothingIsTried() => RunChild(nameof(DeviceRecreateOff));

        internal static void DeviceRecreateOff()
        {
            Assert.False(new Settings().DeviceRecreate);
            var sdl = new RecordedSdl();
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(sdl, gpu, new List<string>());
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            gpu.Take();
            Turn(controller, 100);
            Turn(controller, 200);
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Equal(DeviceLostRule.DisconnectedTitle, controller.Window.Title);
            Assert.Single(sdl.Calls, c => c.StartsWith("create"));
            Assert.Empty(gpu.Take());
            Console.WriteLine($"{nameof(DeviceRecreateOff)} done");
        }

        [Fact]
        public void ARefusedDevice_IsTriedWithTheOtherDriver_InTheSameUpdate() => RunChild(nameof(OtherDriver));

        internal static void OtherDriver()
        {
            var gpu = new FakeSdlGpu { NoDeviceWith = { "direct3d12" } };
            var sdl = new RecordedSdl();
            GameController controller = CreateSdlGpu(sdl, gpu, new List<string>(), other: "direct3d12");
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            Turn(controller, 100);
            Loses(controller, gpu);
            gpu.Take();
            Turn(controller, 105); // soon after: the other one first, which refuses
            Assert.Equal(["device direct3d12", "device vulkan"], gpu.Take().Where(c => c.StartsWith("device")));
            Assert.Equal((2, "vulkan"), (controller.Gfx.Losses, controller.GraphicsHost.SdlGpuBackend));

            // none at all: both once, and the client goes on without a picture
            Loses(controller, gpu);
            gpu.NoDeviceWith.Add("vulkan");
            gpu.Take();
            Turn(controller, 200);
            Turn(controller, 229);
            Assert.Equal(2, gpu.Take().Count(c => c.StartsWith("device")));
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Contains("tries again", controller.Window.Title);
            Turn(controller, 230);
            Assert.Equal(2, gpu.Take().Count(c => c.StartsWith("device")));
            gpu.NoDeviceWith.Clear();
            Turn(controller, 260);
            Assert.False(GpuDeviceLost.Surviving);
            Assert.Empty(gpu.AfterLoss);
            Console.WriteLine($"{nameof(OtherDriver)} done");
        }

        // macOS: Metal, a pause, and Metal again, within the same limits as with two drivers
        [Fact]
        public void WithOneDriver_ItIsTriedAgainAfterAPause() => RunChild(nameof(OneDriver));

        internal static void OneDriver()
        {
            BackendStep[] steps = RendererSelection.Steps(GraphicsBackend.Auto, 0, windows: false, macOS: true, gpuWorld: true);
            var gpu = new FakeSdlGpu(steps[0].Driver) { Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL };
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>(), other: RendererSelection.OtherDriver(steps, steps[0]), driver: steps[0].Driver);
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            gpu.NoDeviceWith.Add("metal");
            gpu.Take();
            Turn(controller, 100);
            Turn(controller, 129);
            Assert.Equal(["device metal"], Asked()); // one try, not a second one at once
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Contains("tries again", controller.Window.Title);
            Turn(controller, 130);
            Assert.Equal(["device metal"], Asked());
            gpu.NoDeviceWith.Clear();
            Turn(controller, 160);
            Assert.Equal(["device metal"], Asked());
            Assert.False(GpuDeviceLost.Surviving);
            Assert.Equal("metal", controller.GraphicsHost.SdlGpuBackend);

            // three in a minute
            for (int made = 1; made < 3; made++)
            {
                Loses(controller, gpu);
                Turn(controller, 160 + made);
            }

            Loses(controller, gpu);
            gpu.Take();
            Turn(controller, 163);
            Turn(controller, 219);
            Assert.Empty(Asked());
            Turn(controller, 220);
            Assert.Equal(["device metal"], Asked());
            Assert.Empty(gpu.AfterLoss);
            Assert.Empty(gpu.Errors);
            Console.WriteLine($"{nameof(OneDriver)} done");

            IEnumerable<string> Asked() => gpu.Take().Where(c => c.StartsWith("device"));
        }

        // the pictures of an open world map have formats that not each driver has: they must not keep it from being taken
        [Theory]
        [InlineData(nameof(MapTilesAgain))]
        [InlineData(nameof(MapImageAgain))]
        public void AnOpenWorldMap_ComesBackOnADriverWithoutItsFormat(string child) => RunChild(child);

        internal static void MapTilesAgain() => MapAgain(nameof(MapTilesAgain), true);
        internal static void MapImageAgain() => MapAgain(nameof(MapImageAgain), false);

        private static void MapAgain(string name, bool tiles)
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            Settings.GlobalSettings.WorldMapTiles = tiles;
            ((IHostedGame)controller).Initialize();
            Call(controller, "ChooseTextureFormats");
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam(mapBlocks: 64);
            UltimaOnline uo = seam.Game.UO;
            uo.SetForTests(uo.Version, "7.0.13.0", uo.FileManager, null); // the cursor asks for a scene
            var world = new ClassicUO.Game.World();
            typeof(UltimaOnline).GetProperty(nameof(UltimaOnline.World)).SetValue(uo, world);
            typeof(GameController).GetProperty(nameof(GameController.UO)).SetValue(controller, uo);
            ClassicUO.Client.UseForTests(controller);
            world.WarmupDone = true;
            world.CreatePlayer(1);
            world.MapIndex = 0;
            NetClient.Socket.Load(ClassicUO.UnitTests.Network.Packets.PacketPipe.Version, 0); // the map asks it for the guild
            var map = new WorldMapGump(world);
            ClassicUO.Game.Managers.UIManager.Add(map);
            Assert.Equal(tiles ? GfxFormat.Bgr565 : GfxFormat.Bgra5551, Shown().Format);

            Loses(controller, gpu);
            gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM);
            gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM);
            Turn(controller, 100);
            Assert.False(GpuDeviceLost.Surviving);
            GfxTexture again = Shown();
            Assert.Equal(GfxFormat.Rgba8, again.Format);
            Assert.True(again.HasContent);

            // while no try is due they are gone too
            Loses(controller, gpu);
            gpu.FailDevice = true;
            Turn(controller, 200);
            Turn(controller, 201);
            Assert.True(GpuDeviceLost.Surviving && again.IsDisposed);
            Assert.Empty(gpu.AfterLoss);
            gpu.FailDevice = false;
            Turn(controller, 230);
            Assert.True(Shown().HasContent);
            Console.WriteLine($"{name} done");

            // the picture that the map draws, once it is there
            GfxTexture Shown()
            {
                GfxTexture shown = null;
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    AssetWake.BeginDraw(); // one upload of tiles for each frame
                    map.Update();
                    shown = tiles ? Tile() : ((WorldMapTextureOwner<GfxTexture>)typeof(WorldMapGump).GetField("_mapTexture", Fields).GetValue(map)).Texture;

                    return shown != null;
                }, 30_000));

                return shown;
            }

            GfxTexture Tile()
            {
                var layer = (ClassicUO.Game.UI.Gumps.WorldMapTiles.MapTileLayer)typeof(WorldMapGump).GetField("_tiles", Fields).GetValue(map);
                layer.Choose(new Point(100, 100), new Rectangle(0, 0, 200, 200), 1f, false, out _);

                foreach (var key in layer.Over)
                {
                    if (layer.TryGet(key, out GfxTexture texture)) return texture;
                }

                return null;
            }
        }

        [Fact]
        public void AGpuWorldThatCannotBeMade_RefusesTheDevice() => RunChild(nameof(NoWorldAgain));

        internal static void NoWorldAgain()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            Set(controller, "_gpuWorld", World(controller)); // it has no pack
            Loses(controller, gpu);
            Turn(controller, 100);
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Equal((0, 0), (controller.Gfx.Losses, gpu.Alive)); // the device was made, and let go
            Assert.False(GpuDeviceLost.WorldSetupFailed); // that would end the client
            Set(controller, "_gpuWorld", null);
            Turn(controller, 130);
            Assert.False(GpuDeviceLost.Surviving);
            Console.WriteLine($"{nameof(NoWorldAgain)} done");
        }

        // the native device is made twice in one try, and both count
        [Fact]
        public void RefusedDevices_CountForTheLimit() => RunChild(nameof(RefusedDevices));

        internal static void RefusedDevices()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>(), other: "direct3d12");
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            gpu.FailClaim = true;
            gpu.Take();
            Assert.Equal(["vulkan", "direct3d12"], Drivers(100));
            Assert.Empty(Drivers(129));
            Assert.Equal(["vulkan"], Drivers(130)); // the third
            Assert.Empty(Drivers(159));
            Assert.Equal(["direct3d12", "vulkan"], Drivers(160)); // first the one that had no turn
            Console.WriteLine($"{nameof(RefusedDevices)} done");

            List<string> Drivers(double at)
            {
                Turn(controller, at);

                return gpu.Take().Where(c => c.StartsWith("device ")).Select(c => c["device ".Length..]).ToList();
            }
        }

        // a loss while the first GPU world is made is no failure of the world
        [Theory]
        [InlineData(nameof(WorldStartForced))]
        [InlineData(nameof(WorldStartAuto))]
        [InlineData(nameof(WorldStartSwitchOff))]
        public void ALossInTheStartOfTheWorld(string child) => RunChild(child);

        internal static void WorldStartForced() => WorldStart(nameof(WorldStartForced), WorldRendererMode.Gpu, true);
        internal static void WorldStartAuto() => WorldStart(nameof(WorldStartAuto), WorldRendererMode.Auto, true);
        internal static void WorldStartSwitchOff() => WorldStart(nameof(WorldStartSwitchOff), WorldRendererMode.Gpu, false);

        private static void WorldStart(string name, WorldRendererMode mode, bool on)
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = on;
            ((IHostedGame)controller).Initialize();
            typeof(RendererStartup).GetField("_pre", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new PreDeviceDecision(mode, true, null, null, false));
            Set(controller, "_gpuWorld", World(controller)); // it has no pack, so on a good device it fails for a reason of its own
            Loses(controller, gpu);
            RendererStartup.AfterDevice(controller.GraphicsHost, typeof(GameController).GetMethod("CreateStartupGpuWorld", Fields).CreateDelegate<Func<string>>(controller));

            if (!on)
            {
                Assert.True(GpuDeviceLost.WorldSetupFailed);
                Console.WriteLine($"{name} done");

                return;
            }

            Assert.False(GpuDeviceLost.WorldSetupFailed);
            Assert.Equal("gpu", Settings.GlobalSettings.WorldRenderer);

            // lost again: it still waits
            gpu.FailDevice = true;
            Turn(controller, 100);
            Assert.False(GpuDeviceLost.WorldSetupFailed);
            Assert.NotNull(Get<ClassicUO.Game.Scenes.GpuWorldRenderer>(controller, "_gpuWorld"));

            // the start goes on with the new device, and a failure there means what it does at the start
            gpu.FailDevice = false;
            Turn(controller, 130);
            Assert.False(GpuDeviceLost.Surviving);
            Assert.Null(Get<ClassicUO.Game.Scenes.GpuWorldRenderer>(controller, "_gpuWorld"));
            Assert.Equal(mode == WorldRendererMode.Gpu, GpuDeviceLost.WorldSetupFailed);
            Assert.Equal("legacy", Settings.GlobalSettings.WorldRenderer);
            Console.WriteLine($"{name} done");
        }

        private static object World(GameController controller) =>
            typeof(ClassicUO.Game.Scenes.GpuWorldRenderer).GetConstructors(Fields | BindingFlags.Public)[0].Invoke([controller.GraphicsHost, null]);

        // the trace line of the start asks SDL itself: a handle of the fake would end the process
        [Fact]
        public void TheTraceOfTheStart_LeavesALostDeviceAlone() => RunChild(nameof(TraceAfterALoss));

        internal static void TraceAfterALoss()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            Assert.Contains("driver=vulkan", (string)typeof(GameController).GetMethod("DeviceText", Fields).Invoke(controller, null));
            Console.WriteLine($"{nameof(TraceAfterALoss)} done");
        }

        [Fact]
        public void EnteringTheLoss_EndsWhatWaits_Once() => RunChild(nameof(EnteringTheLoss));

        internal static void EnteringTheLoss()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            controller.TakeScreenshot();
            controller.RequestWorldShot("a world shot");
            Assert.True(controller.ScreenshotPending && controller.WorldShotPending);
            Loses(controller, gpu);
            Turn(controller, 100);
            Assert.False(GpuDeviceLost.Surviving);
            Assert.False(controller.ScreenshotPending || controller.WorldShotPending); // the picture would be the first one of the new device

            // while no try is due the world ends all the same
            Loses(controller, gpu);
            gpu.FailDevice = true;
            Turn(controller, 200);
            object world = World(controller);
            world.GetType().GetField("_failedFacet", Fields).SetValue(world, 7); // Dispose takes it back
            Set(controller, "_gpuWorld", world);
            gpu.FailDevice = false;
            Set(controller, "_recreateRule", Limited());
            Turn(controller, 201);
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Equal(-1, world.GetType().GetField("_failedFacet", Fields).GetValue(world));
            Console.WriteLine($"{nameof(EnteringTheLoss)} done");

            static DeviceRecreateRule Limited()
            {
                var rule = new DeviceRecreateRule(() => TimeSpan.FromSeconds(_now));
                for (int i = 0; i < 3; i++) rule.DeviceMade();
                rule.Tried(true);

                return rule;
            }
        }

        [Fact]
        public void AClosingClient_MakesNoDevice() => RunChild(nameof(ClosingClient));

        internal static void ClosingClient()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            Loses(controller, gpu);
            gpu.Take();
            Get<IGameHost>(controller, "_host").Exit();
            Turn(controller, 100);
            Assert.True(GpuDeviceLost.Surviving);
            Assert.Empty(gpu.Take());
            Console.WriteLine($"{nameof(ClosingClient)} done");
        }

        // events of the hidden window can come in after the hand-over
        [Fact]
        public void EventsOfTheOldWindow_AreIgnored() => RunChild(nameof(OldWindowEvents));

        internal static unsafe void OldWindowEvents()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            var filter = typeof(GameController).GetMethod("HandleSdlEvent", Fields).CreateDelegate<SDL_EventFilter>(controller);
            Assert.True(Event(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_ENTER, 77));
            Loses(controller, gpu);
            Turn(controller, 100);
            Assert.Equal(78, controller.Window.Handle);
            Assert.False(Event(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE, 77));
            Assert.False(Event(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, 77)); // so the pump does not see it
            Assert.True(ClassicUO.Input.Mouse.MouseInWindow);
            Assert.True(Event(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, 78));
            Assert.True(Event(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE, 78));
            Assert.False(ClassicUO.Input.Mouse.MouseInWindow);
            Console.WriteLine($"{nameof(OldWindowEvents)} done");

            bool Event(SDL_EventType type, uint window)
            {
                SDL_Event e = default;
                e.type = (uint)type;
                e.window.windowID = window;

                return filter(IntPtr.Zero, &e);
            }
        }

#if CUO_DEVTOOLS
        [Fact]
        public void AnAutomatedRun_EndsOnlyWhenNoDeviceIsMade() => RunChild(nameof(AutomatedRun), GpuDeviceLost.ExitCode);

        internal static void AutomatedRun()
        {
            var gpu = new FakeSdlGpu();
            GameController controller = CreateSdlGpu(new RecordedSdl(), gpu, new List<string>());
            Settings.GlobalSettings.DeviceRecreate = true;
            ((IHostedGame)controller).Initialize();
            FocusRule.DriverSession = true;
            Loses(controller, gpu);
            Turn(controller, 100);
            Assert.False(GpuDeviceLost.Surviving);
            Console.WriteLine($"{nameof(AutomatedRun)} done");
            Loses(controller, gpu);
            gpu.FailDevice = true;
            Turn(controller, 200);
            Assert.Fail("the run went on");
        }
#endif

        private static void Loses(GameController controller, FakeSdlGpu gpu)
        {
            gpu.FailSubmits = true;
            controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            ((IHostedGame)controller).EndFrame();
            Assert.True(controller.Gfx.IsLost);
        }

        private static double _now; // of the clock of the tries: that of the frames counts a long pause as half a second

        private static void Turn(GameController controller, double seconds)
        {
            _now = seconds;
            ((IHostedGame)controller).Update(new FrameTime(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(16)));
        }

        private static GameController CreateSdlGpu(ISdlWindowApi sdl, FakeSdlGpu gpu, List<string> log, Content content = null, string other = null, string driver = "vulkan")
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = true };
            Settings.CustomSettingsFilepath = Path.Combine(AppContext.BaseDirectory, $"own-window-{Environment.ProcessId}.json");
            CUOEnviroment.NoMessageBox = true;
            content ??= new Content();
            var controller = new GameController(_ => new SdlGameHost(content, sdl, () => new SdlGpuHost(gpu, driver, true, false, log.Add, Images.SavePng) { OtherDriver = other }, false));
            content.Game = controller;
            Set(controller, "_recreateRule", new DeviceRecreateRule(() => TimeSpan.FromSeconds(_now)));
            ClassicUO.Client.UseForTests(controller);

            return controller;
        }

        [SdlGpuDriverFact("direct3d12")]
        [Trait("Category", "GpuDevice")]
        public void Direct3D12_StartsTheClient_FollowsTheWindow_AndEnds() => StartsTheClient(nameof(Direct3D12Client), "SDL_GPU direct3d12");

        [SdlGpuDriverFact("vulkan")]
        [Trait("Category", "GpuDevice")]
        public void Vulkan_StartsTheClient_FollowsTheWindow_AndEnds() => StartsTheClient(nameof(VulkanClient), "SDL_GPU vulkan");

        // the batcher's buffers are the last that a start needs: another backend can still take over
        [Fact]
        public void ABatcherThatCannotBeMade_IsARefusalToo() => RunChild(nameof(NoBatcher));

        internal static void NoBatcher()
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = true };
            CUOEnviroment.NoMessageBox = true;
            FakeSdlGpu bad = new() { NoBufferFor = bytes => bytes > 1000 }, good = new();
            string refused = null;
            var log = new List<string>();
            var controller = new GameController(game => new SdlGameHost(game, new SdlWindowApi(), () => Host(bad), false, startAgain: (_, reason) =>
            {
                refused = reason;
                Assert.Equal(0, bad.Alive); // all of the first is gone
                Assert.Empty(bad.Windows);

                return Host(good);
            }));
            Assert.StartsWith("No buffer of ", refused);
            Assert.Same(controller.GraphicsHost.Gfx, controller.Gfx);
            Assert.False(controller.Gfx.IsDisposed);
            Assert.Empty(bad.Errors);
            Console.WriteLine($"{nameof(NoBatcher)} done");

            SdlGpuHost Host(FakeSdlGpu gpu) => new(gpu, "vulkan", true, false, log.Add, Images.SavePng);
        }

        // the start ends with MakeGraphics: refused work after it is a lost device, also before the first frame
        [Fact]
        public void WorkRefusedAfterTheStart_LetsNothingGo() => RunChild(nameof(RefusedAfterTheStart));

        internal static void RefusedAfterTheStart()
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = true };
            CUOEnviroment.NoMessageBox = true;
            var gpu = new FakeSdlGpu();
            var controller = new GameController(game => new SdlGameHost(game, new RecordedSdl(), () => new SdlGpuHost(gpu, "vulkan", true, false, null, Images.SavePng), false));
            var host = (SdlGpuHost)controller.GraphicsHost;
            gpu.FailAcquire = true;
            Assert.Equal(IntPtr.Zero, host.FrameCommands());
            Assert.True(host.Gfx.IsLost);
            host.Dispose();
            Assert.Empty(gpu.AfterLoss);
            Assert.NotEqual(0, gpu.Alive);
            Assert.True(host.HoldsWindow);
            Console.WriteLine($"{nameof(RefusedAfterTheStart)} done");
        }

        // SDL refuses work while the batcher is made. The next backend starts, on a window that nobody watches by its address
        [Theory]
        [InlineData(nameof(NoMap))]
        [InlineData(nameof(LostAtTheMap))]
        public void WorkRefusedAtTheStart_StartsTheNext(string child) => RunChild(child);

        internal static void NoMap() => RefusedWork(nameof(NoMap), "fake reason", false);
        internal static void LostAtTheMap() => RefusedWork(nameof(LostAtTheMap), "vkQueueSubmit VK_ERROR_DEVICE_LOST", true);

        private static void RefusedWork(string name, string text, bool named)
        {
            FnaHost.StartPlatform();
            Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = true };
            CUOEnviroment.NoMessageBox = true;
            FakeSdlGpu bad = new() { FailMap = true, Reason = text }, good = new();
            var sdl = new RecordedSdl();
            string refused = null;
            var controller = new GameController(game => new SdlGameHost(game, sdl, () => Host(bad), false, startAgain: (_, reason) =>
            {
                refused = reason;
                Assert.Equal((named, named), (bad.Alive != 0, bad.Windows.Count != 0));

                return Host(good);
            }));
            Assert.Contains(text, refused);
            Assert.Equal((2, named ? 0 : 1), (sdl.Calls.Count(c => c.StartsWith("create")), sdl.Calls.Count(c => c.StartsWith("destroy"))));
            Assert.False(controller.Gfx.IsLost);
            Assert.Empty(bad.Errors);

            // named by hand, with nothing after it: the reason goes to the message
            var alone = new FakeSdlGpu { FailMap = true, Reason = text };
            Assert.Contains(text, Assert.Throws<InvalidOperationException>(() => new GameController(game => new SdlGameHost(game, new RecordedSdl(), () => Host(alone), false))).Message);
            Console.WriteLine($"{name} done");

            static SdlGpuHost Host(FakeSdlGpu gpu) => new(gpu, "vulkan", true, false, null, Images.SavePng);
        }

        private static void StartsTheClient(string method, string driver)
        {
            string output = ChildProcess.Run(typeof(OwnWindowClientTests), method, new Dictionary<string, string>(), _deviceLimit);
            Assert.Contains($"{method} done", output);
            Assert.Contains($"graphics backend: {driver}, ", output);
            Assert.DoesNotContain("unknown adapter", output);
            Assert.Contains($"depth_model is not available with {driver}", output);
            Assert.DoesNotContain("land_surface_clip is not available", output);
            Assert.DoesNotContain("refused", output);
            Assert.DoesNotContain("lost a frame", output);
        }

        internal static void Direct3D12Client() => RunBackend(nameof(Direct3D12Client), new Settings { GraphicsBackend = "sdlgpu", VSync = true, VsyncMailbox = true, LandSurfaceClip = true });
        internal static void VulkanClient() => RunBackend(nameof(VulkanClient), new Settings { GraphicsBackend = "sdlgpu", ForceDriver = 2, VSync = false, LandSurfaceClip = true });

        // Without debug mode, as in a release: the step from Direct3D 12 to Vulkan in one process.
        [SdlGpuDriverFact("direct3d12", "vulkan")]
        [Trait("Category", "GpuDevice")]
        public void Vulkan_AfterDirect3D12_InOneProcess_EndsWell() => Assert.Contains($"{nameof(OneAfterTheOther)} done",
            ChildProcess.Run(typeof(OwnWindowClientTests), nameof(OneAfterTheOther), new Dictionary<string, string>(), _deviceLimit));

        internal static void OneAfterTheOther()
        {
            Assert.True(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO));

            foreach (string driver in new[] { "direct3d12", "vulkan", "direct3d12", "vulkan" })
            {
                IntPtr window = SDL_CreateWindow("", 64, 32, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
                var host = new SdlGpuHost(driver, true, false, text => Assert.Fail(text), Images.SavePng);
                host.PrepareWindow();
                host.BindWindow(window);
                host.CreateDevice(window, 64, 32, null);

                for (int i = 0; i < 5; i++)
                {
                    host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                    host.Present();
                }

                host.Dispose();
                SDL_DestroyWindow(window);
            }

            Console.WriteLine($"{nameof(OneAfterTheOther)} done");
        }

        // the client's own start as far as it goes without a pack, on this PC's driver; the window stays hidden
        [EsFact]
        [Trait("Category", "GpuDevice")]
        public void Gles_StartsTheClient_FollowsTheWindow_AndEnds()
        {
            string output = ChildProcess.Run(typeof(OwnWindowClientTests), nameof(GlesClient), new Dictionary<string, string>(), _deviceLimit);
            Assert.Contains($"{nameof(GlesClient)} done", output);
            Assert.Contains("graphics backend: OpenGL ES 3.", output);
            Assert.Contains("depth_model is not available with OpenGL ES 3.", output);
            Assert.DoesNotContain("OpenGL ES error", output);
            Assert.DoesNotContain("refused", output);
        }

        internal static void GlesClient() => RunBackend(nameof(GlesClient), new Settings { GraphicsBackend = "gles", VSync = false });

        private static void RunBackend(string name, Settings settings)
        {
            (settings.OwnWindow, settings.WorldRendererSetting, settings.DepthModel) = (true, "compatibility", true);
            GameController controller = StartWith(settings, out var host);
            Assert.Null(controller.FnaGraphicsHost);
            Assert.Equal(settings.VSync, host.Graphics.VSync);

            if (settings.VsyncMailbox)
            {
                Assert.Equal(PresentModeKind.Mailbox, controller.PresentMode); // Direct3D 12 always has it
                controller.SetVsyncMailbox(false);
                Assert.Equal(PresentModeKind.Vsync, controller.PresentMode);
            }

            ((IHostedGame)controller).Initialize();
            RendererStartup.BeforeDevice();
            RendererStartup.AfterDevice(host.Graphics, () => throw new InvalidOperationException("the GPU renderer has no device here"));
            Assert.StartsWith($"legacy: Legacy (forced by settings.json; {host.Graphics.DriverName}", RendererStartup.Summary);
            Assert.EndsWith($", {host.Graphics.DriverName}", RendererStartup.ActiveStatus);
            Assert.False(RendererStartup.GpuAvailable);
            controller.RefuseWithoutShaders();
            Assert.False(ClassicUO.Game.Scenes.DepthModel.On);
            GfxTexture left = controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8); // as a page of an atlas, which nobody releases before the end
            SDL_SetWindowSize(controller.Window.Handle, 900, 500);
            SDL_SyncWindow(controller.Window.Handle);
            Call(controller, "SyncBackBufferToWindow");
            controller.RefreshGeometry();
            SDL_GetWindowSizeInPixels(controller.Window.Handle, out int width, out int height);
            Assert.NotEqual(800, width);
            Assert.Equal((width, height), (controller.GraphicsHost.BackBufferWidth, controller.GraphicsHost.BackBufferHeight));
            Assert.Equal(new Rectangle(0, 0, width, height), controller.Geometry.BackBufferBounds);

            for (int i = 0; i < 3; i++)
            {
                controller.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                controller.Batcher.Begin();
                controller.Batcher.Draw(left, new Rectangle(0, 0, width, height), Vector3.UnitZ, 0f);
                controller.Batcher.End();
                host.Graphics.Present();
            }

            // a white square at the top left, drawn by the client's own Draw: the file holds the picture it was asked before
            Background(controller);
            var gump = new ClassicUO.Game.UI.Gumps.Gump(null, 0, 0) { X = 0, Y = 0, Width = 200, Height = 100 };
            gump.Add(new ClassicUO.Game.UI.Controls.ColorBox(200, 100, 0));
            ClassicUO.Game.Managers.UIManager.Add(gump);

            if (host.Graphics.KeepsBackBuffer)
            {
                DrawFrame(controller);
                controller.TakeScreenshot();
            }
            else
            {
                controller.TakeScreenshot();
                DrawFrame(controller);
            }

            string picture = Assert.Single(Screenshots());

            using (var file = File.OpenRead(picture))
            {
                var decoded = (RecordingGfxDevice.Texture)Images.LoadTexture(new RecordingGfxDevice(), file);
                Assert.Equal((width, height), (decoded.Width, decoded.Height));
                uint At(int x, int y) => BitConverter.ToUInt32(decoded.Pixels, (y * width + x) * 4);
                Assert.Equal(0xFFFFFFFFu, At(20, 20));
                Assert.Equal(0xFF000000u, At(20, height - 20)); // the top is the top
                Assert.Equal(0xFF000000u, At(width - 20, 20));
            }

            File.Delete(picture);
            controller.DisposeGraphics();
            left.Dispose();
            controller.Dispose();
            Assert.True(Log.Flush());
            Console.WriteLine($"{name} done");
        }

        // the default: no probe, and our backend is not even loaded
        [WindowsFact]
        public void Fna_LoadsNoneOfOurBackends() => Assert.DoesNotContain("refused", RunChild(nameof(FnaOnly), driver: "D3D11"));

        internal static void FnaOnly()
        {
            foreach (Settings settings in new[] { new Settings { OwnWindow = true }, new Settings { OwnWindow = true, GraphicsBackend = null } })
            {
                using GameController controller = StartWith(settings, out var host);
                Assert.IsType<FnaHost>(host.Graphics);
                Assert.Null(RendererStartup.BackendNotice);
                Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name is "ClassicUO.Graphics.Gles" or "ClassicUO.Graphics.SdlGpu");
            }

            Assert.True(Log.Flush());
            Console.WriteLine($"{nameof(FnaOnly)} done");
        }

        private sealed class WindowsFactAttribute : FactAttribute
        {
            public WindowsFactAttribute() => Skip = OperatingSystem.IsWindows() ? null : "D3D11 is Windows only";
        }

        /// <summary>A failure in a test must not put a window on somebody's screen (TestEnvironment.OpenNoMessageBox).</summary>
        [Fact]
        public void NoTest_OpensAMessageWindow()
        {
            Assert.True(GpuDeviceLost.NobodyWatches);
            RunChild(nameof(Unwatched));
        }

        internal static void Unwatched()
        {
            Assert.True(GpuDeviceLost.NobodyWatches); // set by nothing in the child
            Console.WriteLine($"{nameof(Unwatched)} done");
        }

        // What the player is told, asked for twice as GameController.Load does it once. Only here may somebody watch.
        private static List<string> Told()
        {
            var told = new List<string>();
            CUOEnviroment.NoMessageBox = false;

            try
            {
                RendererStartup.TellPlayer(told.Add);
                RendererStartup.TellPlayer(told.Add);
            }
            finally
            {
                CUOEnviroment.NoMessageBox = true;
            }

            return told;
        }

        private static GameController StartWith(Settings settings, out IGameHost host)
        {
            Settings.GlobalSettings = settings;
            Settings.CustomSettingsFilepath = Path.Combine(AppContext.BaseDirectory, $"own-window-{Environment.ProcessId}.json");
            CUOEnviroment.NoMessageBox = true;
            Log.Start(LogTypes.All);
            var controller = new GameController();
            host = Get<IGameHost>(controller, "_host");

            return controller;
        }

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

        // for a child that makes real devices: 6 to 12 s alone, over a minute on a very busy PC
        private static readonly TimeSpan _deviceLimit = TimeSpan.FromMinutes(3);

        private static string RunChild(string method, int exitCode = 0, string driver = "none")
        {
            string output = ChildProcess.Run(typeof(OwnWindowClientTests), method, new Dictionary<string, string>
            {
                ["SDL_VIDEO_DRIVER"] = "dummy",
                ["SDL_VIDEODRIVER"] = "dummy",
                ["SDL_AUDIO_DRIVER"] = "dummy",
                ["FNA3D_FORCE_DRIVER"] = driver,
                ["FNA_GRAPHICS_ENABLE_HIGHDPI"] = "0"
            }, driver == "none" ? TimeSpan.FromMinutes(1) : _deviceLimit, exitCode);

            Assert.Contains($"{method} done", output);

            return output;
        }

        // passes everything on but the content, which needs a pack, and the picture
        private sealed class Content : IHostedGame
        {
            public IHostedGame Game;
            public Action Initialized = () => { }, Loading = () => { }, Updated = () => { };
            public readonly List<string> Ends = new();

            public void Initialize()
            {
                Game.Initialize();
                Initialized();
            }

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
            RunTheClient(name, controller, content, () => SDL_GetWindowID(controller.Window.Handle) != 0, prepare);
        }

        private static void RunTheClient(string name, GameController controller, Content content, Func<bool> windowExists, Action<GameController, Content> prepare)
        {
            string path = Settings.CustomSettingsFilepath;
            int saves = 0;
            bool window = false;
            Settings.Saving = () =>
            {
                saves++;
                window = windowExists();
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

        internal static void LostContext() => LoseTheContext(nameof(LostContext), inTheStart: false);
        internal static void LostContextInTheStart() => LoseTheContext(nameof(LostContextInTheStart), inTheStart: true);

        // no frame is begun on a lost device, so no EndFrame hears of this one
        internal static void LostContextOutsideAFrame() => LoseTheContext(nameof(LostContextOutsideAFrame), inTheStart: false, outsideAFrame: true);

        private static void LoseTheContext(string name, bool inTheStart, bool outsideAFrame = false)
        {
            var sdl = new RecordedSdl();
            var content = new Content();
            var (controller, system) = CreateGles(sdl, content);
            Log.Start(LogTypes.All);
            int swaps = 0, turns = 0, unheard = 0;
            int Swapped() => system.Calls.FindAll(c => c == "swap").Count;
            long now = 0;
            content.Initialized = () => ((GlesGfxDevice)controller.Gfx).Milliseconds = () => now;

            // counted from the loss, so that a swap before the client hears of it is seen
            void Lose()
            {
                if (system.Gl.ResetStatus == 0)
                {
                    system.Gl.ResetStatus = 0x8253;
                    swaps = Swapped();
                    now += 1000; // the next present asks for a loss, but not yet for errors
                }
            }

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                Log.Flush();
                string calls = system.Gl.AfterLoss.Count == 0 ? "none" : string.Join(", ", system.Gl.AfterLoss);
                Console.WriteLine($"turns after the loss: {turns}, swaps {Swapped() - swaps}, OpenGL calls: {calls}");
                Console.WriteLine($"title: {controller.Window.Title}");
                Console.WriteLine($"screenshot waiting: {controller.ScreenshotPending}");
            };

            RunTheClient(name, controller, content, () => !sdl.Calls.Contains($"destroy {RecordedSdl.Handle}"), (_, _) =>
            {
                if (inTheStart)
                {
                    content.Loading = () =>
                    {
                        Lose();
                        GpuDeviceLost.FailWorldSetup("test");
                    };
                }

                GfxTexture page = null;
                content.Updated = () =>
                {
                    page ??= controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);

                    if (!GpuDeviceLost.Surviving)
                    {
                        if (outsideAFrame)
                        {
                            if (++unheard > 50)
                            {
                                controller.Exit(); // the loss was never taken
                            }
                            else if (unheard == 1)
                            {
                                controller.TakeScreenshot(); // it waits for a frame that will not come
                                Assert.True(controller.ScreenshotPending);
                                Lose();
                                controller.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true).Dispose();
                                Assert.True(controller.Gfx.IsLost);
                            }

                            return;
                        }

                        // after a first frame, so that the check for errors is not due
                        if (Swapped() > 0)
                        {
                            Lose(); // the present of this turn hears of it
                        }

                        return;
                    }

                    // what a session goes on with
                    page.Dispose();
                    page = null;
                    controller.SetWindowSize(900, 600);
                    controller.SetVSync(true);
                    controller.TakeScreenshot();

                    if (++turns == 2) // the turn in which the window is closed is finished
                    {
                        var quit = new SDL_Event { type = (uint)SDL_EventType.SDL_EVENT_QUIT }; // the player closes the window
                        Assert.True(SDL_PushEvent(ref quit));
                    }
                };
            });
        }

        internal static void LostContextInTheLastFrame() => LoseTheContextUnheard(nameof(LostContextInTheLastFrame), exitAtOnce: true, notices: true);
        internal static void LostContextInTheLastFrameWithoutNotices() => LoseTheContextUnheard(nameof(LostContextInTheLastFrameWithoutNotices), exitAtOnce: true, notices: false);
        internal static void LostContextWhileNothingIsDrawn() => LoseTheContextUnheard(nameof(LostContextWhileNothingIsDrawn), exitAtOnce: false, notices: true);
        internal static void LostContextWhileNothingIsDrawnWithoutNotices() =>
            LoseTheContextUnheard(nameof(LostContextWhileNothingIsDrawnWithoutNotices), exitAtOnce: false, notices: false);

        // two frames, the context is lost in the second one, and after it nothing is presented
        private static void LoseTheContextUnheard(string name, bool exitAtOnce, bool notices)
        {
            var sdl = new RecordedSdl();
            var content = new Content();
            var (controller, system) = CreateGles(sdl, content, notices: notices);
            var host = Get<IGameHost>(controller, "_host");
            Log.Start(LogTypes.All);
            long now = 0, lostAt = -1;
            int swaps = 0, asked = 0;
            int Swapped() => system.Calls.FindAll(c => c == "swap").Count;
            content.Initialized = () => ((GlesGfxDevice)controller.Gfx).Milliseconds = () =>
            {
                asked++;

                return now;
            };

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                Log.Flush();
                string calls = system.Gl.AfterLoss.Count == 0 ? "none" : string.Join(", ", system.Gl.AfterLoss);
                Console.WriteLine($"swaps after the loss: {Swapped() - swaps}, OpenGL calls: {calls}, context destroyed: {system.Calls.Contains("destroy context")}");
            };

            RunTheClient(name, controller, content, () => !sdl.Calls.Contains($"destroy {RecordedSdl.Handle}"), (_, _) => content.Updated = () =>
            {
                if (Swapped() < 2)
                {
                    now = Swapped() * 16; // the second frame asks for nothing
                    asked = 0;

                    return;
                }

                if (lostAt < 0)
                {
                    Assert.Equal(2, asked); // only Present looked at the clock, for the errors and for the loss
                    controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8); // that somebody would release
                    (lostAt, swaps) = (now, Swapped());

                    if (notices)
                    {
                        system.Gl.ResetStatus = 0x8253;
                        system.Gl.SilentLoss = true;
                    }
                    else
                    {
                        system.Gl.PendingErrors.Enqueue(Gl.CONTEXT_LOST);
                    }

                    if (exitAtOnce)
                    {
                        now++;
                        controller.Exit();

                        return;
                    }
                }

                if (GpuDeviceLost.Surviving || now > 20_000)
                {
                    // the questions before it were at 0 ms, the loss and the first update without a picture at 16
                    Console.WriteLine($"taken after {now - lostAt} ms");
                    controller.Exit();

                    return;
                }

                now += 100;
                host.SuppressDraw(); // as in a minimized window, or when nothing changes
            });
        }

        internal static void LostContextBeforeUnload()
        {
            var (controller, system) = CreateGles(new RecordedSdl());
            ((IHostedGame)controller).Initialize();
            ((GlesGfxDevice)controller.Gfx).Milliseconds = () => 0;
            GfxTexture art = controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            controller.GraphicsHost.Present();
            system.Gl.ResetStatus = 0x8253;
            GfxDevice device = controller.Gfx;
            int calls = system.Gl.Count;
            ((IHostedGame)controller).Unload(); // Exiting has not run, as after an exception
            File.Delete(Settings.CustomSettingsFilepath);
            Assert.True(device.IsLost);
            Assert.Equal(calls + 1, system.Gl.Count); // the question
            art.Dispose();
            Assert.Empty(system.Gl.AfterLoss);
            Console.WriteLine($"{nameof(LostContextBeforeUnload)} done");
        }

        private sealed class LastScene(Action disposed) : ClassicUO.Game.Scenes.Scene
        {
            public override void Dispose() => disposed();
        }

        internal static void LostContextBeforeAnotherScene()
        {
            var (controller, system) = CreateGles(new RecordedSdl());
            ((IHostedGame)controller).Initialize();
            ((GlesGfxDevice)controller.Gfx).Milliseconds = () => 0;
            GfxTexture art = controller.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            bool lost = false;
            controller.SetScene(new LastScene(() =>
            {
                lost = controller.Gfx.IsLost;
                art.Dispose();
            }));
            controller.GraphicsHost.Present();
            system.Gl.ResetStatus = 0x8253;
            controller.SetScene(null);
            Assert.True(lost);
            Assert.Empty(system.Gl.AfterLoss);
            Assert.False(GpuDeviceLost.IsLost); // the next update takes it
            Console.WriteLine($"{nameof(LostContextBeforeAnotherScene)} done");
        }

        internal static void FailedStart() => RunTheClient(nameof(FailedStart), (_, content) => content.Loading = () => GpuDeviceLost.FailWorldSetup("test"));

        private static void Call(GameController controller, string method, params object[] arguments) =>
            typeof(GameController).GetMethod(method, Fields, Array.ConvertAll(arguments, a => a.GetType())).Invoke(controller, arguments);

        private static void Set(GameController controller, string field, object value) => typeof(GameController).GetField(field, Fields).SetValue(controller, value);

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
