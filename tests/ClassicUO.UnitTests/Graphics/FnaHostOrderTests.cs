// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using ClassicUO.Configuration;
using ClassicUO.Graphics.Fna;
using ClassicUO.Host;
using ClassicUO.Loop;
using ClassicUO.Network;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using SDL3;
using Xunit;
using static ClassicUO.UnitTests.Graphics.GpuDevice;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// The order in which FNA's game calls the client, and where the client waits. The real controller on a real device and a
    /// window that is never shown; only the content (it needs a pack) and the picture are left out, and the waiter writes its
    /// waits down and returns. The lists were recorded from the controller when it still was FNA's game itself.
    /// </summary>
    /// <remarks>Not covered: Run up to the first tick, which shows the window. The legacy loop's sleep is inside Update. A
    /// client without the driver session (FocusRule) never draws in a hidden window, so ticks that draw need the dev tools.</remarks>
    [Collection(nameof(GpuDeviceCollection))]
    public sealed class FnaHostOrderTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class Recorder : LoopWaiter
        {
            public List<string> Log;
            public override bool Ready => true;
            public override bool HighResolution => true;
            public override string Name => "recorder";
            public override void BindNet(NetClient net) { }

            public override WakeReason Wait(double ms)
            {
                Log.Add("wait");

                return WakeReason.Timer;
            }

            public override void Wake() { }
            public override void ClearWake() { }
            public override void Dispose() => Log.Add("waiter gone");
        }

        // FNA updates its components and then its sound buffers in one call
        private sealed class Framework : IGameComponent, IUpdateable
        {
            public List<string> Log;
            public bool Enabled => true;
            public int UpdateOrder => 0;
            public event EventHandler<EventArgs> EnabledChanged { add { } remove { } }
            public event EventHandler<EventArgs> UpdateOrderChanged { add { } remove { } }
            public void Initialize() { }
            public void Update(GameTime gameTime) => Log.Add("sound buffers");
        }

        private sealed class Manager : IGraphicsDeviceManager, IDisposable
        {
            public List<string> Log;
            public IGraphicsDeviceManager Real;
            public void CreateDevice() => Real.CreateDevice();
            public bool BeginDraw() => Real.BeginDraw();

            public void EndDraw() => Real.EndDraw();

            public void Dispose()
            {
                ((IDisposable)Real).Dispose();
                Log.Add("device gone");
            }
        }

        public class Device : DispatchProxy
        {
            internal List<string> Log;
            internal IFnaHostDevice Real;

            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.Name == nameof(IFnaHostDevice.Present))
                {
                    Log.Add("present");
                }

                return method.Invoke(Real, args);
            }
        }

        // takes the host's calls instead of the controller, and passes them on
        private sealed class Client : GameController, IHostedGame
        {
            public readonly List<string> Log = new();
            public bool Refuse;
            public string Fail;
            public Action Loading;

            private void Note(string call)
            {
                Log.Add(call);

                if (Fail == call)
                {
                    throw new InvalidOperationException(call);
                }
            }

            void IHostedGame.Initialize()
            {
                Note("Initialize");
                Initialize();
            }

            void IHostedGame.Load()
            {
                Note("Load");
                Loading(); // Initialize has set the frame rate
            }

            void IHostedGame.Update(in FrameTime time)
            {
                Log.Add("Update");
                Update(time);

                if (Refuse)
                {
                    Set(this, "_suppressedDraw", true); // as a redraw that FNA asks for after a tick without a picture
                }
            }

            bool IHostedGame.BeginFrame()
            {
                bool draws = BeginFrame();
                Log.Add($"BeginFrame {draws}");

                return draws;
            }

            void IHostedGame.Draw(in FrameTime time) => Log.Add("Draw");

            void IHostedGame.EndFrame()
            {
                Log.Add("EndFrame");
                EndFrame();
            }

            void IHostedGame.Exiting()
            {
                Log.Add("Exiting");
                Exiting();
            }

            void IHostedGame.Unload()
            {
                bool window = SDL.SDL_GetWindowID(Window.Handle) != 0, device = GraphicsHost.HasDevice;
                Log.Add($"Unload, window {window}, device {device}");
                Unload();
                Log.Add($"settings saved {File.Exists(Settings.CustomSettingsFilepath)}");
            }
        }

        private static void Set(GameController client, string field, object value) => typeof(GameController).GetField(field, Fields)!.SetValue(client, value);

        private sealed class Rig : IDisposable
        {
            private readonly Settings _settings = Settings.GlobalSettings;
            private readonly string _path = Settings.CustomSettingsFilepath;
            private readonly object _setupError = Lost("_worldSetupError").GetValue(null);
            private readonly SDL.SDL_EventFilter _filter;
            private readonly IntPtr _window;
            public readonly Client Client;
            private Microsoft.Xna.Framework.Game Host => (Microsoft.Xna.Framework.Game)typeof(GameController).GetField("_host", Fields)!.GetValue(Client);
            private bool _disposed;

            private static FieldInfo Lost(string field) => typeof(GpuDeviceLost).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!;

            public Rig(bool eventLoop = true)
            {
                // tests of the GPU renderer leave a failed setup behind, on which a present shows a message box and ends the process
                Lost("_worldSetupError").SetValue(null, null);
                Lost("_shuttingDown").SetValue(null, true);
#if CUO_DEVTOOLS
                FocusRule.DriverSession = true;
#endif
                Settings.GlobalSettings = new Settings { PresentAtDisplayRate = false, VSync = false };
                Settings.CustomSettingsFilepath = Path.Combine(Path.GetTempPath(), $"cuo-host-order-{Environment.ProcessId}.json");
                File.Delete(Settings.CustomSettingsFilepath);
                SDL.SDL_GetEventFilter(out _filter, out _);
                Client = new Client { Loading = () => Due(false) };
                ClassicUO.Client.UseForTests(Client);
                _window = Client.Window.Handle;
                Host.Components.Add(new Framework { Log = Client.Log });
                Set(Client, "_waiterTried", true);

                if (eventLoop)
                {
                    Set(Client, "_waiter", new Recorder { Log = Client.Log });
                    Set(Client, "_waiterKind", LoopWaiterKind.Win32);
                }
            }

            /// <summary>The first tick, which starts the game.</summary>
            public string[] Start()
            {
                SDL.SDL_FlushEvents(0, uint.MaxValue);
                string[] start = Tick(draws: false);
                FieldInfo manager = typeof(Microsoft.Xna.Framework.Game).GetField("graphicsDeviceManager", Fields)!;
                manager.SetValue(Host, new Manager { Log = Client.Log, Real = (IGraphicsDeviceManager)manager.GetValue(Host) });
                FieldInfo device = typeof(FnaHost).GetField("_device", Fields)!;
                IFnaHostDevice proxy = DispatchProxy.Create<IFnaHostDevice, Device>();
                (((Device)proxy).Log, ((Device)proxy).Real) = (Client.Log, (IFnaHostDevice)device.GetValue(Client.GraphicsHost));
                device.SetValue(Client.GraphicsHost, proxy);

                return start;
            }

            // the frame limiter decides whether a tick draws, so no clock has a say
            private void Due(bool draws)
            {
                Set(Client, "_intervalFixedUpdate", new[] { 1e6f, 1e6f });
                Set(Client, "_totalElapsed", draws ? 1e6 : 0);
            }

            public string[] Tick(bool draws)
            {
                Due(draws);
                Host.RunOneFrame();

                return Take();
            }

            public void ExitInTheNextUpdate()
            {
                Client.EnqueueAction(0, Client.Exit);
                Thread.Sleep(5); // the client's clock has to pass the time of the action
            }

            /// <summary>FNA's loop until it ends, from inside Run.</summary>
            public string[] Loop(bool draws)
            {
                Due(draws);
                typeof(Microsoft.Xna.Framework.Game).GetMethod("RunLoop", Fields)!.Invoke(Host, null);

                return Take();
            }

            /// <summary>What FNA does for the window's focus events.</summary>
            public void Focus(bool active) => typeof(Microsoft.Xna.Framework.Game).GetProperty("IsActive")!.SetValue(Host, active);

            /// <summary>What FNA does for a resize event while the window has the focus.</summary>
            public void Resized() => typeof(GameWindow).GetMethod("OnClientSizeChanged", Fields)!.Invoke(Host.Window, null);

            public string[] Take()
            {
                string[] log = Client.Log.ToArray();
                Client.Log.Clear();

                return log;
            }

            public string[] End()
            {
                Client.Dispose();
                Client.Log.Add($"window {SDL.SDL_GetWindowID(_window) != 0}");
                _disposed = true;

                return Take();
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    Client.Dispose();
                }

                SDL.SDL_SetEventFilter(_filter, IntPtr.Zero); // the client's belongs to the client
                ClassicUO.Client.UseForTests(null);
                File.Delete(Settings.CustomSettingsFilepath);
                Settings.CustomSettingsFilepath = _path;
#if CUO_DEVTOOLS
                FocusRule.DriverSession = false;
#endif
                Settings.GlobalSettings = _settings;
                Lost("_shuttingDown").SetValue(null, false);
                Lost("_worldSetupError").SetValue(null, _setupError);
            }
        }

        private static readonly string[] Unloaded = { "Unload, window True, device True", "settings saved True" };

#if CUO_DEVTOOLS
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Order_Of_A_Session() => OnWindowThread(() =>
        {
            using var rig = new Rig();

            Assert.Equal(new[] { "Initialize", "Load", "Update", "sound buffers", "wait" }, rig.Start());
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait" }, rig.Tick(draws: true));
            Assert.Equal(new[] { "Update", "sound buffers", "wait" }, rig.Tick(draws: false)); // suppressed
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait" }, rig.Tick(draws: true));

            rig.Client.Refuse = true;
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame False" }, rig.Tick(draws: true)); // no wait
            rig.Client.Refuse = false;

            rig.ExitInTheNextUpdate();
            Assert.Equal(new[] { "Update", "sound buffers", "Exiting", "waiter gone" }, rig.Loop(draws: true));
            Assert.Equal(new[] { Unloaded[0], Unloaded[1], "device gone", "window False" }, rig.End());
        });

        // the window was closed: the tick that sees it is finished, with its picture
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Quit_Event_Finishes_The_Tick() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Start();
            var quit = new SDL.SDL_Event { type = (uint)SDL.SDL_EventType.SDL_EVENT_QUIT };
            Assert.True(SDL.SDL_PushEvent(ref quit));

            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait", "Exiting", "waiter gone" },
                rig.Loop(draws: true));
        });
#endif

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Exit_In_A_Tick_Without_A_Picture_Still_Waits() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Start();
            rig.ExitInTheNextUpdate();

            Assert.Equal(new[] { "Update", "sound buffers", "wait", "Exiting", "waiter gone" }, rig.Loop(draws: false));
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Legacy_Loop_Never_Reaches_The_Waiter() => OnWindowThread(() =>
        {
            using var rig = new Rig(eventLoop: false);

            Assert.Equal(new[] { "Initialize", "Load", "Update", "sound buffers" }, rig.Start());
            Assert.Equal(new[] { "Update", "sound buffers" }, rig.Tick(draws: false));
#if CUO_DEVTOOLS
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present" }, rig.Tick(draws: true));
#endif
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Focus_Reaches_The_Client_When_It_Is_In_Force() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Client.Activated += (sender, _) => rig.Client.Log.Add($"active {rig.Client.IsActive} {sender == rig.Client}");
            rig.Client.Deactivated += (sender, _) => rig.Client.Log.Add($"inactive {rig.Client.IsActive} {sender == rig.Client}");

            rig.Focus(true);
            rig.Focus(true);
            rig.Focus(false);

            Assert.Equal(new[] { "active True True", "inactive False True" }, rig.Take());
        });

        // FNA's manager listens first, so the device has the size already when the client looks at the window
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Resize_Fna_Passes_On_Reaches_The_Back_Buffer() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Start();
            IntPtr window = rig.Client.Window.Handle;
            Assert.True(SDL.SDL_SetWindowSize(window, 700, 500));
            SDL.SDL_SyncWindow(window);

            rig.Resized();

            Assert.Equal((700, 500), (rig.Client.Window.ClientBounds.Width, rig.Client.Window.ClientBounds.Height));
            Assert.Equal((700, 500), (rig.Client.GraphicsHost.BackBufferWidth, rig.Client.GraphicsHost.BackBufferHeight));
            Assert.Equal((700, 500), (rig.Client.GraphicsHost.RequestedWidth, rig.Client.GraphicsHost.RequestedHeight));
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Constructor_Prepares_The_Window() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            Assert.Equal($"ClassicUO - {CUOEnviroment.Version}", SDL.SDL_GetWindowTitle(rig.Client.Window.Handle));
            Assert.True(rig.Client.Window.AllowUserResizing);
            Assert.Equal(new Settings().RunMouseInASeparateThread, rig.Client.IsMouseVisible);
            Assert.Equal((800, 480), (rig.Client.Window.ClientBounds.Width, rig.Client.Window.ClientBounds.Height));

            rig.Client.Window.Title = "another";
            rig.Client.Window.AllowUserResizing = false;

            Assert.Equal("another", SDL.SDL_GetWindowTitle(rig.Client.Window.Handle));
            Assert.Equal("another", rig.Client.Window.Title);
            Assert.False(rig.Client.Window.AllowUserResizing);
            Assert.False((SDL.SDL_GetWindowFlags(rig.Client.Window.Handle) & SDL.SDL_WindowFlags.SDL_WINDOW_RESIZABLE) != 0);
        });

        private sealed class Idle : IHostedGame
        {
            public IGameHost Host;
            public int Updates, Draws, Waits;
            public TimeSpan Clock;
            public bool ClockAddsUp = true;

            public void Initialize() { }
            public void Load() { }

            public void Update(in FrameTime time)
            {
                ClockAddsUp &= Clock + time.Elapsed == time.Total;
                Clock = time.Total;
                Host.ServeSound();
                Host.Window.GetBackBufferSize(out _, out _);

                if (Updates++ % 2 == 0)
                {
                    Host.SuppressDraw();
                }
            }

            public bool BeginFrame() => true;
            public void Draw(in FrameTime time) => Draws++;
            public void EndFrame() { }
            public void Wait() => Waits++;
            public void ActiveChanged(bool active) { }
            public void Exiting() { }
            public void Unload() { }
        }

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void The_Way_Between_Host_And_Game_Allocates_Nothing() => OnWindowThread(() =>
        {
            var game = new Idle();
            using IGameHost host = new FnaGameHost(game, vsync: false, mailbox: false);
            game.Host = host;
            host.RunFrame();
            host.RunFrame();

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    host.RunFrame();
                }
            });

            Assert.Equal(game.Updates / 2, game.Draws);
            Assert.True(game.ClockAddsUp);
            Assert.Equal(game.Updates, game.Waits); // one per turn, drawn or suppressed
        });

        // no pack, for example: the settings are saved and what was made is released
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Load_That_Fails_Is_Unloaded() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Client.Fail = "Load";

            Assert.Throws<InvalidOperationException>(() => rig.Tick(draws: false));
            Assert.Equal(new[] { "Initialize", "Load", Unloaded[0], Unloaded[1], "window False" }, rig.End());
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Start_That_Fails_Before_The_Load_Is_Not_Unloaded() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            rig.Client.Fail = "Initialize";

            Assert.Throws<InvalidOperationException>(() => rig.Tick(draws: false));
            Assert.Equal(new[] { "Initialize", "window False" }, rig.End());
        });
    }
}
