// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics.Fna;
using ClassicUO.Host;
using ClassicUO.Loop;
using ClassicUO.Network;
using ClassicUO.Network.Socket;
using ClassicUO.Utility;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using SDL3;
using Xunit;
using static ClassicUO.UnitTests.Graphics.GpuDevice;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// The order in which a host calls the client, and where the client waits: FNA's game, and our own window and loop, which
    /// have to do the same but for the differences each test names. The real controller on a real device and a
    /// window that only the test of Run shows; only the content (it needs a pack) and the picture are left out, and the waiter
    /// writes its waits down and returns. The lists were recorded from the controller when it still was FNA's game itself.
    /// </summary>
    /// <remarks>"sleep" is the legacy loop's, "send" a packet reaching the socket. Run shows the window, off the screen and
    /// without the focus. A client without the driver session (FocusRule) never draws in a hidden window, so in the build
    /// without dev tools the tests whose ticks draw show it too.</remarks>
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
                else if (method.Name == nameof(IDisposable.Dispose) && Real is FnaWindowDevice)
                {
                    Log.Add("device gone"); // FNA's goes with its manager
                }

                return method.Invoke(Real, args);
            }
        }

        // stands between the host and the controller, and passes the calls on
        private sealed class Client : IHostedGame
        {
            public readonly List<string> Log = new();
            public readonly GameController Controller;
            public string Fail;
            public bool Exits;
            public Action Loading, Updated, Presenting, Presented, Waiting;

            public Client(GameController controller) => Controller = controller;

            private IHostedGame Game => Controller;

            private void Note(string call)
            {
                Log.Add(call);

                if (Fail == call)
                {
                    throw new InvalidOperationException(call);
                }
            }

            public void Initialize()
            {
                Note("Initialize");
                Game.Initialize();
            }

            public void Load()
            {
                Note("Load");
                Loading(); // Initialize has set the frame rate
            }

            public void Update(in FrameTime time)
            {
                Log.Add("Update");
                Game.Update(time);

                if (Exits)
                {
                    Controller.Exit();
                }

                Updated?.Invoke();
            }

            public bool BeginFrame()
            {
                bool draws = Game.BeginFrame();
                Log.Add($"BeginFrame {draws}");

                return draws;
            }

            public void Draw(in FrameTime time) => Log.Add("Draw");

            public void EndFrame()
            {
                Log.Add("EndFrame");
                Presenting?.Invoke();
                Game.EndFrame();
                Presented?.Invoke();
            }

            public void Wait()
            {
                Waiting?.Invoke();
                Game.Wait();
            }

            public void ActiveChanged(bool active) => Game.ActiveChanged(active);
            public void DisplayChanged() => Game.DisplayChanged();

            public void Exiting()
            {
                Log.Add("Exiting");
                Game.Exiting();
            }

            public void Unload()
            {
                bool window = SDL.SDL_GetWindowID(Controller.Window.Handle) != 0, device = Controller.GraphicsHost.HasDevice;
                Log.Add($"Unload, window {window}, device {device}");
                Game.Unload();
                Log.Add($"settings saved {File.Exists(Settings.CustomSettingsFilepath)}");
            }
        }

        // a connected socket that writes down the id of what reaches it
        private sealed class Wire : SocketWrapper
        {
            public List<string> Log;
            public override bool IsConnected => true;
            public override EndPoint LocalEndPoint => null;
            public override void Connect(Uri uri) { }
            public override void Send(byte[] buffer, int offset, int count) => Log.Add($"send {buffer[offset]:X2}");
            public override void Send(ReadOnlySpan<byte> data) => Log.Add($"send {data[0]:X2}");
            public override int Read(byte[] buffer) => 0;
            public override void Disconnect() { }
            public override void Dispose() { }
        }

        private static void Set(GameController client, string field, object value) => typeof(GameController).GetField(field, Fields)!.SetValue(client, value);

        private sealed class Rig : IDisposable
        {
            private static readonly PropertyInfo StaticSocket = typeof(NetClient).GetProperty(nameof(NetClient.Socket))!;

            private readonly Settings _settings = Settings.GlobalSettings;
            private readonly string _path = Settings.CustomSettingsFilepath;
            private readonly object _setupError = Lost("_worldSetupError").GetValue(null);
            private readonly object _shuttingDown = Lost("_shuttingDown").GetValue(null);
            private readonly NetClient _socket = NetClient.Socket;
#if CUO_DEVTOOLS
            private readonly bool _driverSession = FocusRule.DriverSession;
#endif
            private readonly SDL.SDL_EventFilter _filter;
            private readonly IntPtr _window;
            public readonly Client Client;
            public readonly GameController Controller;
            private readonly bool _own;
            private IGameHost AnyHost => (IGameHost)typeof(GameController).GetField("_host", Fields)!.GetValue(Controller);
            private Microsoft.Xna.Framework.Game Host => (Microsoft.Xna.Framework.Game)AnyHost;
            private SdlGameHost OwnHost => (SdlGameHost)AnyHost;
            private bool _disposed;

            private static FieldInfo Lost(string field) => typeof(GpuDeviceLost).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!;

            public Rig(bool own, bool eventLoop = true)
            {
                _own = own;
                SDL.SDL_GetEventFilter(out _filter, out _);

                try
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
                    Controller = new GameController(own ? GameController.OwnHost : GameController.FnasHost);
                    Client = new Client(Controller) { Loading = () => Due(false) };
                    AnyHost.GetType().GetField("_game", Fields)!.SetValue(AnyHost, Client);
                    var net = new NetClient();
                    net.Load(ClientVersion.CV_7000, 0);
                    net.AttachSocket(new Wire { Log = Client.Log });
                    StaticSocket.SetValue(null, net);
                    Controller.BeforeLegacySleep = () => Client.Log.Add("sleep");
                    ClassicUO.Client.UseForTests(Controller);
                    _window = Controller.Window.Handle;

                    if (own)
                    {
                        typeof(SdlGameHost).GetField("_serveSound", Fields)!.SetValue(OwnHost, (Action)(() => Client.Log.Add("sound buffers")));
                    }
                    else
                    {
                        Host.Components.Add(new Framework { Log = Client.Log });
                    }

                    Set(Controller, "_waiterTried", true);

                    if (eventLoop)
                    {
                        Set(Controller, "_waiter", new Recorder { Log = Client.Log });
                        Set(Controller, "_waiterKind", LoopWaiterKind.Win32);
                    }
                }
                catch
                {
                    Dispose();

                    throw;
                }
            }

            /// <summary>The first tick, which starts the game.</summary>
            public string[] Start()
            {
                SDL.SDL_FlushEvents(0, uint.MaxValue);
                string[] start = Tick(draws: false);

                if (!_own)
                {
                    FieldInfo manager = typeof(Microsoft.Xna.Framework.Game).GetField("graphicsDeviceManager", Fields)!;
                    manager.SetValue(Host, new Manager { Log = Client.Log, Real = (IGraphicsDeviceManager)manager.GetValue(Host) });
                }

                FieldInfo device = typeof(FnaHost).GetField("_device", Fields)!;
                IFnaHostDevice proxy = DispatchProxy.Create<IFnaHostDevice, Device>();
                (((Device)proxy).Log, ((Device)proxy).Real) = (Client.Log, (IFnaHostDevice)device.GetValue(Controller.GraphicsHost));
                device.SetValue(Controller.GraphicsHost, proxy);

                return start;
            }

            // the frame limiter decides whether a tick draws, so no clock has a say
            private void Due(bool draws)
            {
                Set(Controller, "_intervalFixedUpdate", new[] { 1e6f, 1e6f });
                Set(Controller, "_totalElapsed", draws ? 1e6 : 0);
            }

            public string[] Tick(bool draws)
            {
                Due(draws);

                if (AnyHost.RunFrame())
                {
                    Client.Wait(); // as our Run does; FNA's host waits itself and says no
                }

                return Take();
            }

            public void ExitInTheNextUpdate() => InTheNextUpdate(Controller.Exit);

            /// <summary>A packet from a queued action, after Update's own network phase.</summary>
            public void SendInTheNextUpdate() => InTheNextUpdate(() => NetClient.Socket.Send(new byte[] { 0x73, 0 }));

            private void InTheNextUpdate(Action action)
            {
                Controller.EnqueueAction(0, action);
                Thread.Sleep(5); // the client's clock has to pass the time of the action
            }

            /// <summary>The next EndFrame finds a ping that was held for after the present.</summary>
            public void HoldAPing()
            {
                var world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
                SetField(world, "<Player>k__BackingField", RuntimeHelpers.GetUninitializedObject(typeof(PlayerMobile)));
                SetField(world, "<Map>k__BackingField", RuntimeHelpers.GetUninitializedObject(typeof(ClassicUO.Game.Map.Map)));
                var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
                SetField(scene, "_world", world);

                Client.Presenting = () =>
                {
                    Controller.SetSceneForTests(scene);
                    Set(Controller, "_pingAfterPresent", true);
                };
                Client.Presented = () =>
                {
                    Controller.SetSceneForTests(null);
                    Client.Presenting = Client.Presented = null;
                };
            }

            private static void SetField(object target, string field, object value) => target.GetType().GetField(field, Fields)!.SetValue(target, value);

            /// <summary>A display event, on which the client's filter holds the presents, until <see cref="SettleTheDisplays"/>:
            /// the hold's clock is put ahead, so a slow tick does not end it.</summary>
            public void ChangeADisplay()
            {
                var changed = new SDL.SDL_Event { type = (uint)SDL.SDL_EventType.SDL_EVENT_DISPLAY_CONTENT_SCALE_CHANGED };
                Assert.True(SDL.SDL_PushEvent(ref changed));

                object settle = typeof(GameController).GetField("_displaySettle", Fields)!.GetValue(Controller);
                long ahead = Environment.TickCount64 + 3_600_000;
                SetField(settle, "_lastChangeMs", ahead);
                SetField(settle, "_firstChangeMs", ahead);
            }

            /// <summary>Forgets the change, so the next tick does not wait for the displays to settle.</summary>
            public void SettleTheDisplays()
            {
                Set(Controller, "_displaySettle", new DisplaySettle());
                SDL.SDL_FlushEvents(0, uint.MaxValue);
            }

            /// <summary>For the next event pump: a part of the window has to be drawn again.</summary>
            public void Expose()
            {
                var exposed = new SDL.SDL_Event { type = (uint)SDL.SDL_EventType.SDL_EVENT_WINDOW_EXPOSED };
                exposed.window.windowID = SDL.SDL_GetWindowID(_window);
                Assert.True(SDL.SDL_PushEvent(ref exposed));
            }

            /// <summary>Lets the ticks after the first draw. A dev build draws in the hidden window, as a driver session does;
            /// the other one needs a shown window, which is put off the screen and takes no focus.</summary>
            public void AllowDraws()
            {
#if !CUO_DEVTOOLS
                SDL.SDL_SetHint("SDL_WINDOW_ACTIVATE_WHEN_SHOWN", "0");

                try
                {
                    Assert.True(SDL.SDL_SetWindowPosition(_window, -20000, -20000));
                    Assert.True(SDL.SDL_ShowWindow(_window));
                    SDL.SDL_SyncWindow(_window);
                    SDL.SDL_PumpEvents();
                    SDL.SDL_FlushEvents(0, uint.MaxValue); // what showing it brought
                }
                finally
                {
                    SDL.SDL_ResetHint("SDL_WINDOW_ACTIVATE_WHEN_SHOWN");
                }
#endif
            }

            /// <summary>The client's own Run, from the start to an Exit in its first Update.</summary>
            public string[] Run()
            {
                // Run shows the window: without taking the focus, and off the screen. It is moved after the device is made, for
                // which FNA may centre it, and before it is shown
                SDL.SDL_SetHint("SDL_WINDOW_ACTIVATE_WHEN_SHOWN", "0");

                try
                {
                    Client.Loading += () => Assert.True(SDL.SDL_SetWindowPosition(_window, -20000, -20000));
                    Client.Exits = true;
                    Controller.Run();
                }
                finally
                {
                    SDL.SDL_ResetHint("SDL_WINDOW_ACTIVATE_WHEN_SHOWN");
                }

                return Take();
            }

            /// <summary>The loop until it ends, from inside Run.</summary>
            public string[] Loop(bool draws)
            {
                Due(draws);

                if (_own)
                {
                    OwnHost.Loop();
                }
                else
                {
                    typeof(Microsoft.Xna.Framework.Game).GetMethod("RunLoop", Fields)!.Invoke(Host, null);
                }

                return Take();
            }

            /// <summary>What the host does for the window's focus events.</summary>
            public void Focus(bool active)
            {
                if (_own)
                {
                    ((IPumpTarget)OwnHost).ActiveChanged(active);
                }
                else
                {
                    typeof(Microsoft.Xna.Framework.Game).GetProperty("IsActive")!.SetValue(Host, active);
                }
            }

            /// <summary>What FNA does for a resize event while the window has the focus.</summary>
            public void Resized()
            {
                if (_own)
                {
                    ((IPumpTarget)OwnHost).WindowResized();
                }
                else
                {
                    typeof(GameWindow).GetMethod("OnClientSizeChanged", Fields)!.Invoke(Host.Window, null);
                }
            }

            /// <summary>The loop's real waiter in place of the one that only writes down.</summary>
            public LoopWaiter UseTheRealWaiter()
            {
                LoopWaiter waiter = LoopWaiterFactory.Create(LoopWaiterKind.Win32, _window);
                Set(Controller, "_waiter", waiter);

                return waiter;
            }

            public string[] Take()
            {
                string[] log = Client.Log.ToArray();
                Client.Log.Clear();

                return log;
            }

            public string[] End()
            {
                Controller.Dispose();
                Client.Log.Add($"window {SDL.SDL_GetWindowID(_window) != 0}");
                _disposed = true;

                return Take();
            }

            public void Dispose()
            {
                try
                {
                    if (!_disposed)
                    {
                        Controller?.Dispose();
                    }
                }
                finally
                {
                    SDL.SDL_SetEventFilter(_filter, IntPtr.Zero); // the client's belongs to the client
                    ClassicUO.Client.UseForTests(null);
                    StaticSocket.SetValue(null, _socket);
                    File.Delete(Settings.CustomSettingsFilepath);
                    Settings.CustomSettingsFilepath = _path;
#if CUO_DEVTOOLS
                    FocusRule.DriverSession = _driverSession;
#endif
                    Settings.GlobalSettings = _settings;
                    Lost("_shuttingDown").SetValue(null, _shuttingDown);
                    Lost("_worldSetupError").SetValue(null, _setupError);
                }
            }
        }

        private static readonly string[] Unloaded = { "Unload, window True, device True", "settings saved True" };

        // our device ends inside Unload, as the last step; FNA's after it, with its manager
        private static string[] Ended(bool own) => own
            ? new[] { Unloaded[0], "device gone", Unloaded[1], "window False" }
            : new[] { Unloaded[0], Unloaded[1], "device gone", "window False" };

        // ours does not wait after the last turn
        private static string[] UnlessOwn(bool own, params string[] calls) => own ? Array.FindAll(calls, c => c != "wait") : calls;

        [DrawingTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void The_Order_Of_A_Session(bool own) => OnWindowThread(() =>
        {
            // the game scene's static text needs fonts, which the content left out here would give it
            using (new GameSeam(profile: false))
            {
                RuntimeHelpers.RunClassConstructor(typeof(GameScene).TypeHandle);
            }

            using var rig = new Rig(own);

            Assert.Equal(new[] { "Initialize", "Load", "Update", "sound buffers", "wait" }, rig.Start());
            rig.AllowDraws();
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait" }, rig.Tick(draws: true));
            Assert.Equal(new[] { "Update", "sound buffers", "wait" }, rig.Tick(draws: false)); // suppressed
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait" }, rig.Tick(draws: true));

            // the queued packet is flushed after the sound has its buffers, and before the frame
            rig.SendInTheNextUpdate();
            Assert.Equal(new[] { "Update", "sound buffers", "send 73", "BeginFrame True", "Draw", "EndFrame", "present", "wait" },
                rig.Tick(draws: true));
            rig.SendInTheNextUpdate();
            Assert.Equal(new[] { "Update", "sound buffers", "send 73", "wait" }, rig.Tick(draws: false));

            rig.HoldAPing();
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "send 73", "wait" },
                rig.Tick(draws: true));

            // the displays change between Update and the frame
            rig.Client.Updated = rig.ChangeADisplay;
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame False" }, rig.Tick(draws: true)); // no wait
            rig.Client.Updated = null;
            rig.SettleTheDisplays();

            rig.ExitInTheNextUpdate();
            Assert.Equal(new[] { "Update", "sound buffers", "Exiting", "waiter gone" }, rig.Loop(draws: true));
            Assert.Equal(Ended(own), rig.End());
        });

        // the window was closed: the tick that sees it is finished, with its picture
        [DrawingTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Quit_Event_Finishes_The_Tick(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Start();
            rig.AllowDraws();
            var quit = new SDL.SDL_Event { type = (uint)SDL.SDL_EventType.SDL_EVENT_QUIT };
            Assert.True(SDL.SDL_PushEvent(ref quit));

            Assert.Equal(UnlessOwn(own, "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present", "wait", "Exiting", "waiter gone"),
                rig.Loop(draws: true));
        });

        // FNA draws from inside its event pump, before that tick's Update; our pump leaves it to the Update
        [DrawingTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Redraw_From_The_Event_Pump_Comes_Before_The_Update(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Start();
            rig.AllowDraws();
            rig.Tick(draws: true);

            rig.Expose();
            string[] redraw = own ? Array.Empty<string>() : new[] { "BeginFrame True", "Draw", "EndFrame", "present", "wait" };
            string[] refused = own ? Array.Empty<string>() : new[] { "BeginFrame False" };
            Assert.Equal(redraw.Concat(new[] { "Update", "sound buffers", "wait" }), rig.Tick(draws: false));

            // after a tick without a picture the client refuses it
            rig.Expose();
            Assert.Equal(refused.Concat(new[] { "Update", "sound buffers", "wait" }), rig.Tick(draws: false));

            // and while the displays change
            rig.Tick(draws: true);
            rig.ChangeADisplay();
            rig.Expose();
            Assert.Equal(refused.Concat(new[] { "Update", "sound buffers", "wait" }), rig.Tick(draws: true));
        });

        // the tests whose ticks draw: in a dev build in a hidden window, else in a shown one (Rig.AllowDraws)
        private sealed class DrawingTheoryAttribute : TheoryAttribute
        {
            public DrawingTheoryAttribute()
            {
                Skip = DeviceFactAttribute.SkipReason;
#if !CUO_DEVTOOLS
                Skip = PlatformSkip.Unless(OperatingSystem.IsWindows(), "Windows") ?? Skip;
#endif
            }
        }

        // elsewhere the window manager may not keep a window off the screen, and Wayland refuses to place one
        private sealed class WindowsDeviceTheoryAttribute : TheoryAttribute
        {
            public WindowsDeviceTheoryAttribute() => Skip = PlatformSkip.Unless(OperatingSystem.IsWindows(), "Windows") ?? DeviceFactAttribute.SkipReason;
        }

        [WindowsDeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void Run_Starts_The_Game_With_The_Focus_Before_The_First_Update(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Controller.Activated += (_, _) => rig.Client.Log.Add($"active {rig.Controller.IsActive}");

            Assert.Equal(UnlessOwn(own, "Initialize", "Load", "active True", "Update", "sound buffers", "wait", "Exiting", "waiter gone"), rig.Run());
        });

        // the wait is right behind the present, so a packet that comes just before it must not have to wait
        [WindowsDeviceTheory]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Wake_Just_Before_The_Wait_Ends_It_At_Once(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Start();
            LoopWaiter waiter = rig.UseTheRealWaiter();
            Assert.True(waiter.Ready);
            Settings.GlobalSettings.EventLoopIdleWait = false;
            Settings.GlobalSettings.EventLoopMaxWaitMs = 20_000;
            rig.Tick(draws: false); // what the start left behind
            rig.Client.Waiting = waiter.Wake;
            long start = Environment.TickCount64;

            rig.Tick(draws: false);

            Assert.InRange(Environment.TickCount64 - start, 0, 5_000);
        });

        [Fact]
        public void A_Controller_Without_A_Host_Does_Nothing_With_It()
        {
            GameController controller = GameController.CreateForTests(null);

            controller.IsMouseVisible = true;
            controller.Run();
            controller.Exit();
            controller.Dispose();

            Assert.False(controller.IsMouseVisible);
        }

        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void Exit_In_A_Tick_Without_A_Picture(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Start();
            rig.ExitInTheNextUpdate();

            Assert.Equal(UnlessOwn(own, "Update", "sound buffers", "wait", "Exiting", "waiter gone"), rig.Loop(draws: false));
        });

        [DrawingTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void The_Legacy_Loop_Never_Reaches_The_Waiter(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own, eventLoop: false);

            // the sleep is in Update, before the sound; with our host where the event loop waits
            string[] turn = own ? new[] { "Update", "sound buffers", "sleep" } : new[] { "Update", "sleep", "sound buffers" };
            Assert.Equal(new[] { "Initialize", "Load" }.Concat(turn), rig.Start());
            Assert.Equal(turn, rig.Tick(draws: false));
            rig.AllowDraws();
            Assert.Equal(new[] { "Update", "sound buffers", "BeginFrame True", "Draw", "EndFrame", "present" }, rig.Tick(draws: true));
            // the sleep that the last turn left out is not made up for
            rig.ExitInTheNextUpdate();
            Assert.Equal(own ? new[] { "Update", "sound buffers", "Exiting" } : new[] { "Update", "sleep", "sound buffers", "Exiting" },
                rig.Loop(draws: false));
        });

        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void The_Focus_Reaches_The_Client_When_It_Is_In_Force(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Controller.Activated += (sender, _) => rig.Client.Log.Add($"active {rig.Controller.IsActive} {sender == rig.Controller}");
            rig.Controller.Deactivated += (sender, _) => rig.Client.Log.Add($"inactive {rig.Controller.IsActive} {sender == rig.Controller}");

            rig.Focus(true);
            rig.Focus(true);
            rig.Focus(false);

            Assert.Equal(new[] { "active True True", "inactive False True" }, rig.Take());
        });

        // FNA's manager listens first, so the device has the size already when the client looks at the window
        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Resize_Fna_Passes_On_Reaches_The_Back_Buffer(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Start();
            IntPtr window = rig.Controller.Window.Handle;
            Assert.True(SDL.SDL_SetWindowSize(window, 700, 500));
            SDL.SDL_SyncWindow(window);

            rig.Resized();

            Assert.Equal((700, 500), (rig.Controller.Window.ClientBounds.Width, rig.Controller.Window.ClientBounds.Height));
            Assert.Equal((700, 500), (rig.Controller.GraphicsHost.BackBufferWidth, rig.Controller.GraphicsHost.BackBufferHeight));
            Assert.Equal((700, 500), (rig.Controller.GraphicsHost.RequestedWidth, rig.Controller.GraphicsHost.RequestedHeight));
        });

        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void The_Constructor_Prepares_The_Window(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            Assert.Equal($"ClassicUO - {CUOEnviroment.Version}", SDL.SDL_GetWindowTitle(rig.Controller.Window.Handle));
            Assert.True(rig.Controller.Window.AllowUserResizing);
            Assert.Equal(new Settings().RunMouseInASeparateThread, rig.Controller.IsMouseVisible);
            Assert.Equal((800, 480), (rig.Controller.Window.ClientBounds.Width, rig.Controller.Window.ClientBounds.Height));

            rig.Controller.Window.Title = "another";
            rig.Controller.Window.AllowUserResizing = false;

            Assert.Equal("another", SDL.SDL_GetWindowTitle(rig.Controller.Window.Handle));
            Assert.Equal("another", rig.Controller.Window.Title);
            Assert.False(rig.Controller.Window.AllowUserResizing);
            Assert.False((SDL.SDL_GetWindowFlags(rig.Controller.Window.Handle) & SDL.SDL_WindowFlags.SDL_WINDOW_RESIZABLE) != 0);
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
            public void DisplayChanged() { }
            public void Exiting() { }
            public void Unload() { }
        }

        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void The_Way_Between_Host_And_Game_Allocates_Nothing(bool own) => OnWindowThread(() =>
        {
            var game = new Idle();
            using IGameHost host = own ? new SdlGameHost(game, vsync: false, mailbox: false, highDpi: false) : new FnaGameHost(game, vsync: false, mailbox: false);
            game.Host = host;

            void Turn()
            {
                if (host.RunFrame())
                {
                    game.Wait();
                }
            }

            Turn();
            Turn();

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    Turn();
                }
            });

            Assert.Equal(game.Updates / 2, game.Draws);
            Assert.True(game.ClockAddsUp);
            Assert.Equal(game.Updates, game.Waits); // one per turn, drawn or suppressed
        });

        // no pack, for example: the settings are saved and what was made is released
        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Load_That_Fails_Is_Unloaded(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Client.Fail = "Load";

            Assert.Throws<InvalidOperationException>(() => rig.Tick(draws: false));
            Assert.Equal(new[] { "Initialize", "Load", Unloaded[0], Unloaded[1], "window False" }, rig.End());
        });

        [DeviceTheory]
        [InlineData(false)]
        [InlineData(true)]
        [Trait("Category", "GpuDevice")]
        public void A_Start_That_Fails_Before_The_Load_Is_Not_Unloaded(bool own) => OnWindowThread(() =>
        {
            using var rig = new Rig(own);
            rig.Client.Fail = "Initialize";

            Assert.Throws<InvalidOperationException>(() => rig.Tick(draws: false));
            Assert.Equal(new[] { "Initialize", "window False" }, rig.End());
        });
    }
}
