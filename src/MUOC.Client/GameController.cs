// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.Game.UI.Gumps;
using MUOC.Graphics;
using MUOC.Graphics.Fna;
using MUOC.Host;
using MUOC.Input;
using MUOC.Loop;
using MUOC.Network;
using MUOC.Network.Encryption;
using MUOC.Renderer;
using MUOC.Resources;
using MUOC.Utility;
using MUOC.Utility.Logging;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using static SDL3.SDL;

namespace MUOC
{
    internal unsafe partial class GameController : IHostedGame, IDisposable
    {
        private SDL_EventFilter _filter;

        private bool _ignoreNextTextInput;
        private readonly float[] _intervalFixedUpdate = new float[2];
        private double _totalElapsed, _currentFpsTime;
        private long _drawStartTs;
        private uint _totalFrames;
        private UltimaBatcher2D _uoSpriteBatch;
        private RenderTargets _renderTargets = new();
        private readonly RenderLists _renderLists = new();
        private bool _suppressedDraw;
        private bool _loggedWorldTexture;
        private GpuWorldRenderer _gpuWorld;
        private bool _gpuWorldFailed;
        private readonly List<(string Path, string Note)> _worldShots = new List<(string, string)>();
        private long _waitBeforeComposite;
        private string _screenshotPath; // a screenshot the next Draw saves (GfxHost.KeepsBackBuffer)
        private float _displayScale, _displayDensity;

        // null in a controller from CreateForTests
        private readonly IGameHost _host;

        public GameController() : this(ChooseHost())
        {
        }

        private static Func<IHostedGame, IGameHost> ChooseHost()
        {
            bool own = OwnWindow;
            BackendStep[] steps = RendererStartup.ChooseBackend(own);

            return own ? game => OwnHost(game, steps) : FnasHost;
        }

        internal static IGameHost FnasHost(IHostedGame game) =>
            new FnaGameHost(game, Settings.GlobalSettings.VSync, Settings.GlobalSettings.VsyncMailbox);

        internal static IGameHost OwnHost(IHostedGame game) => OwnHost(game, null);

        private static IGameHost OwnHost(IHostedGame game, BackendStep[] steps) =>
            new SdlGameHost(game, Settings.GlobalSettings.VSync, Settings.GlobalSettings.VsyncMailbox, FnaHost.HighDpi,
                static () => Client.Game?.Audio?.ServeOutput(), steps);

        internal GameController(Func<IHostedGame, IGameHost> createHost)
        {
            _host = createHost(this);
            GraphicsHost = _host.Graphics;
            Log.Info($"window host: {WindowHostName}");
            string notices = GraphicsHost.LossNotices is { } loss ? $"; loss notices: {loss}" : "";
            Log.Info($"graphics backend: {(GraphicsHost is FnaHost ? "FNA" : $"{GraphicsHost.DriverName}, {GraphicsHost.AdapterName ?? "unknown adapter"}{notices}")}");

            Window.ClientSizeChanged += WindowOnClientSizeChanged;
            Window.AllowUserResizing = true;
            Window.Title = $"ModernUO Client - {CUOEnviroment.Version}";
            IsMouseVisible = Settings.GlobalSettings.RunMouseInASeparateThread;
        }

        // own_window: read once, at the start
        private static bool OwnWindow
        {
            get
            {
#if MUOC_DEVTOOLS
                switch (Environment.GetEnvironmentVariable("MUOC_OWN_WINDOW"))
                {
                    case "1": return true;
                    case "0": return false;
                }
#endif
                return Settings.GlobalSettings.OwnWindow;
            }
        }

        private string WindowHostName => _host.OwnsWindow ? "own" : "FNA";

        /// <summary>Null in a controller from CreateForTests.</summary>
        public HostWindow Window => _host?.Window;

        /// <summary>The window has the focus.</summary>
        public bool IsActive => _host?.IsActive ?? false;

        /// <summary>The high pixel density was asked for, and the window has it.</summary>
        public bool HighDpi => _host?.HighDpi ?? false;

        public event EventHandler<EventArgs> Activated;
        public event EventHandler<EventArgs> Deactivated;

        public bool IsMouseVisible
        {
            get => _host?.IsMouseVisible ?? false;
            set
            {
                if (_host != null)
                {
                    _host.IsMouseVisible = value;
                }
            }
        }

        public void Run() => _host?.Run();

        /// <summary>Ends the loop after this tick, which draws no more.</summary>
        public void Exit() => _host?.Exit();

        public void Dispose() => _host?.Dispose();

        void IHostedGame.ActiveChanged(bool active) => (active ? Activated : Deactivated)?.Invoke(this, EventArgs.Empty);

        public Scene Scene { get; private set; }
        public AudioManager Audio { get; private set; }
        public UltimaOnline UO { get; private set; } = new UltimaOnline();

        /// <summary>The backend: its device, back buffer and present settings. Null in a controller from CreateForTests.</summary>
        internal GfxHost GraphicsHost { get; private set; }

        /// <summary>The same, for what the GPU renderer shares with FNA3D (until phase 5). Null with another backend.</summary>
        internal FnaHost FnaGraphicsHost => GraphicsHost as FnaHost;

        /// <summary>What everything draws with: the host's device.</summary>
        internal GfxDevice Gfx { get; private set; }
        internal UltimaBatcher2D Batcher => _uoSpriteBatch;

        public Rectangle ClientBounds
        {
            get
            {
                HostWindow window = Window;

                if (window == null)
                {
                    return _clientBoundsForTests; // a controller from CreateForTests has no window
                }

                if (_geometry.UiWidth == 0)
                {
                    RefreshGeometry();
                }

                // the UI target's size (RenderGeometry): the back buffer in UI units, rounded, not truncated
                return new Rectangle(_windowX, _windowY, _geometry.UiWidth, _geometry.UiHeight);
            }
        }

        public readonly uint[] FrameDelay = new uint[2];

        private readonly QueuedActions _queuedActions = new QueuedActions();

        public void EnqueueAction(uint time, Action action)
        {
            _queuedActions.Add(Time.Ticks + time, action);
        }

        // ---- event loop (evloop-1 arm A; baked in after quiet-1115) ----
#if MUOC_DEVTOOLS
        private static readonly int _fpsEnv = int.TryParse(Environment.GetEnvironmentVariable("MUOC_FPS"), out var fe) && fe > 0 ? fe : 0;
        // MUOC_LOOP_LEGACY=1: the legacy loop on Windows too, so its paths can be measured (they run off Windows and during a
        // late-wake backoff)
        private static readonly bool _forceLegacyLoop = Environment.GetEnvironmentVariable("MUOC_LOOP_LEGACY") == "1";
#endif

        private LoopWaiter _waiter;
        private LoopWaiterKind _waiterKind;
        private bool _waiterTried;

        private static bool EventLoopMacOS
        {
            get
            {
#if MUOC_DEVTOOLS
                string env = Environment.GetEnvironmentVariable("MUOC_EVENT_LOOP_MACOS");

                if (env == "1" || env == "0")
                {
                    return env == "1";
                }
#endif
                return Settings.GlobalSettings.EventLoopMacOS;
            }
        }

        private readonly LateWakeMonitor _lateWake = new LateWakeMonitor();
        private LoopMode _tickMode, _loggedMode = (LoopMode)(-1);
        private double _tickInterval;
        private bool _tickDrawSkipped;
        private long _updateStartTs, _lastDrainTs;
        private bool _queuedRan;

        private LoopMode DecideLoopMode()
        {
            if (!_waiterTried)
            {
                _waiterTried = true;
                _waiterKind = LoopWaiterFactory.Choose(OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), OperatingSystem.IsMacOS(),
                    Settings.GlobalSettings.EventLoopLinux, EventLoopMacOS);
                _waiter = LoopWaiterFactory.Create(_waiterKind, Window.Handle);

                if (_waiter is { Ready: true })
                {
                    Volatile.Write(ref NetClient.SendQueuedWake, _waiter.Wake);
                    AssetWake.SetWaiter(_waiter);
                }
            }

            if (_waiter != null && _waiter.Ready && _lateWake.Sample(Environment.TickCount64))
            {
                Log.Warn($"event loop: waits keep returning late; legacy loop for {_lateWake.CurrentBackoffMs} ms (backoff #{_lateWake.TotalBackoffs})");
            }

            var mode = LoopTiming.Decide(_waiterKind != LoopWaiterKind.None, _waiter?.Ready ?? false, _lateWake.IsSuspended(Environment.TickCount64));
#if MUOC_DEVTOOLS
            if (_forceLegacyLoop) mode = LoopMode.Legacy;
#endif

            if (mode != _loggedMode)
            {
                _loggedMode = mode;
                Log.Info($"main loop: {mode}{(mode == LoopMode.Event ? $" ({_waiter.Name})" : _waiterKind == LoopWaiterKind.None ? $" ({LoopWaiterFactory.NoWaiterReason(OperatingSystem.IsLinux(), OperatingSystem.IsMacOS())})" : " (event loop not available)")}");
                LoopStats.Mode = mode == LoopMode.Event ? "event" : "legacy";
            }

            return mode;
        }

        // ms until the earliest timer the loop knows of: a queued action or the player's next step
        private double MsUntilNextTimer(double msSinceUpdate)
        {
            double ms = LoopTiming.MsUntilTick(_queuedActions.TryEarliest(out uint due), due, Time.Ticks, msSinceUpdate);

            if (UO.World is { InGame: true, Player: { } player } && player.Walker.LastStepRequestTime > Time.Ticks)
            {
                // a step is allowed once Time.Ticks reaches LastStepRequestTime
                ms = Math.Min(ms, LoopTiming.MsUntilTick(true, player.Walker.LastStepRequestTime - 1, Time.Ticks, msSinceUpdate));
            }

            if (Scene is GameScene gameScene && UO.World is { InGame: true })
            {
                // event_loop_idle_wait: the scene sends the ping from Update when the loop does not, so its deadline is a timer too
                ms = Math.Min(ms, LoopTiming.MsUntilPing(_presentOnChange || Settings.GlobalSettings.EventLoopIdleWait, gameScene.PingDueTick, Time.Ticks, msSinceUpdate));
            }

            return ms;
        }

        // event_loop_idle_wait: the non-visual work Update polls, gathered right before the wait (LoopDue)
        private void CollectLoopDue()
        {
            LoopDue.Begin();

            if (Scene is GameScene gs && gs.IsLoaded && !gs.IsDestroyed)
            {
                gs.NoteLoopDue();
            }
            else
            {
                LoopDue.Now(LoopDueSource.NotInGame);
            }

            double music = Audio?.MsUntilMusicUpdate() ?? double.PositiveInfinity;

            if (music <= 0)
            {
                LoopDue.Now(LoopDueSource.Music);
            }
            else if (!double.IsPositiveInfinity(music))
            {
                LoopDue.At(Time.Ticks + (long)music, LoopDueSource.Music);
            }

            if ((UO.Arts?.PendingDecodes ?? 0) != 0 || (UO.Texmaps?.PendingDecodes ?? 0) != 0 || (UO.Gumps?.PendingDecodes ?? 0) != 0
                || (UO.Animations?.PendingDirections ?? 0) != 0)
            {
                LoopDue.Now(LoopDueSource.Assets);
            }

            if (DevBench.Enabled)
            {
                LoopDue.Now(LoopDueSource.Driver);
            }
#if MUOC_DEVTOOLS
            UO.World?.Ecs?.Driver?.NoteLoopDue();
#endif
        }

        // The wait between frames: at the end of a tick that does not draw or after the present. With FNA's host the legacy
        // loop's sleep is in Update.
        void IHostedGame.Wait()
        {
            if (_tickMode == LoopMode.Event)
            {
                EventLoopWait();
            }
            else if (_sleepInWait >= 0)
            {
                Sleep(_sleepInWait);
                _sleepInWait = -1;
            }
        }

        // our host, legacy loop: the ms this turn's Update left for Wait; negative: no sleep
        private int _sleepInWait = -1;

        private void EventLoopWait()
        {
            if (_presentOnChange)
            {
                // present-on-change: a reply that arrived during Update, Draw or Present is read now, not after the wait
                EventDrain();
                RefreshChange();
            }

            double since = Stopwatch.GetElapsedTime(_updateStartTs).TotalMilliseconds;
            double maxWait = Math.Max(1, Settings.GlobalSettings.EventLoopMaxWaitMs);
            double timers = MsUntilNextTimer(since);
            bool idleWait = Settings.GlobalSettings.EventLoopIdleWait, busy = false, byDue = false;

            if (idleWait)
            {
                CollectLoopDue();
                double due = LoopTiming.MsUntilLoopDue(LoopDue.NextTick, Time.Ticks, since, out bool stale);
                busy = stale || LoopDue.Busy != LoopDueSource.None;
                maxWait = LoopTiming.MaxWaitMs(true, busy, Settings.GlobalSettings.EventLoopMaxWaitMs, Settings.GlobalSettings.EventLoopIdleMaxWaitMs);
                byDue = due < timers && due < maxWait;
                timers = Math.Min(timers, due);
            }

            // the event loop with the display-rate cap always presents on change (Update), so the grid's own deadline is not needed
            double wait = LoopTiming.WaitMs(
                _presentOnChange ? MsUntilPresentOnChange() : LoopTiming.MsUntilDraw(_tickDrawSkipped, _tickInterval, _totalElapsed, since),
                timers,
                maxWait
            );
#if MUOC_DEVTOOLS
            if (LoopIdleCheck.On)
            {
                LoopIdleCheck.Wait(Stopwatch.GetTimestamp(), Math.Max(1, Settings.GlobalSettings.EventLoopMaxWaitMs), _queuedRan, wait, busy,
                    idleWait ? LoopDue.Busy : LoopDueSource.None, byDue && wait >= timers - LoopTiming.DrawSlackMs, wait >= maxWait, LoopDue.NextTick, LoopDue.NextSource);
                LoopIdleCheck.Woke(false);
            }

            if (MUOC.Game.UI.Gumps.WorldMapIdleCheck.On)
            {
                MUOC.Game.UI.Gumps.WorldMapIdleCheck.Planned(idleWait && byDue && wait >= timers - LoopTiming.DrawSlackMs && (LoopDue.NextSource & LoopDueSource.WorldMap) != 0);
            }
#endif

            if (wait <= 0)
            {
                if (LoopStats.On)
                {
                    LoopStats.NoteWait(WakeReason.None, 0, false, false);
                }

                return;
            }

            long start = Stopwatch.GetTimestamp();
            var reason = _waiter.Wait(wait);
            long end = Stopwatch.GetTimestamp();
#if MUOC_DEVTOOLS
            if (LoopIdleCheck.On) LoopIdleCheck.Woke(reason == WakeReason.Timer);
            if (MUOC.Game.UI.Gumps.WorldMapIdleCheck.On) MUOC.Game.UI.Gumps.WorldMapIdleCheck.Woke(reason == WakeReason.Timer);
#endif
#if MUOC_DEVTOOLS
            if (VsyncPresentCheck.On) VsyncPresentCheck.Wait();
#endif
            double waited = (end - start) * 1000.0 / Stopwatch.Frequency;
            bool timed = reason == WakeReason.Timer;
            bool late = timed && LateWakeMonitor.IsLate(waited - wait);

            if (timed)
            {
                _lateWake.RecordWait(late);
            }
            else if (reason != WakeReason.Wake)
            {
                // present-on-change: every net or input wake (and a failed wait) counts as a change (conservative). A Wake is a
                // queued send (NetClient.SendQueuedWake): it changes nothing on screen, and counting it drew a frame right after
                // every ping, so the reply landed during that Draw and waited a whole interval.
                _changePending = true;
            }

            FrameStats.Inc(FrameCounter.LoopWaits);
            FrameStats.NoteLoopWait(Math.Min(end - start, (long)(wait * Stopwatch.Frequency / 1000.0)));
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.LoopWait((int)reason, (long)(wait * Stopwatch.Frequency / 1000.0), start, end, late);
#endif

            if (LoopStats.On)
            {
                if (reason == WakeReason.Net)
                {
                    LoopStats.NoteNetWake(end, waited > 0.2);
                }
                else if (reason == WakeReason.Input)
                {
                    LoopStats.NoteWake(reason, end);
                }

                LoopStats.NoteWait(reason, (long)((waited - wait) * Stopwatch.Frequency / 1000.0), timed, late);
            }
        }

        void IHostedGame.MakeGraphics(HostWindow window, GfxHost graphics)
        {
            window.GetBackBufferSize(out int width, out int height);

            try
            {
                MakeGraphics(window, graphics, width, height);
            }
            catch
            {
                _uoSpriteBatch?.Dispose();
                _uoSpriteBatch = null;
                Gfx = null;

                throw;
            }
        }

        // with FNA in Initialize, with a backend of ours earlier: IHostedGame.MakeGraphics
        private void MakeGraphics(HostWindow window, GfxHost graphics, int width, int height)
        {
            Gfx = graphics.CreateDevice(window.Handle, width, height, Renderer.Resources.GetUOShader().ToArray());

            // here another backend can still start; later such a gump would fail when it is opened
            if (TooSmall(graphics) is { } refusal)
            {
                throw new InvalidOperationException(refusal);
            }

#if MUOC_DEVTOOLS
            GfxRecorder.Attach(Gfx, Log.Info);
#endif
            _uoSpriteBatch = new UltimaBatcher2D(Gfx);

            if (Gfx.IsLost)
            {
                throw new InvalidOperationException($"{graphics.DriverName} lost its context while it started: {Gfx.LostReason}"); // the buffers made after it hold nothing
            }
        }

        // null: its textures are large enough for every gump
        internal static string TooSmall(GfxHost graphics)
        {
            const int Needed = MUOC.Assets.GumpsLoader.MaxGumpSide;

            return graphics is FnaHost || graphics.Gfx.MaxTextureSize >= Needed ? null
                : $"{graphics.DriverName} takes textures up to {graphics.Gfx.MaxTextureSize} pixels a side; the client needs {Needed}";
        }

        void IHostedGame.Initialize()
        {
            int width, height;

            if (_host.OwnsWindow)
            {
                Window.GetBackBufferSize(out width, out height);
            }
            else
            {
                (width, height) = (GraphicsHost.BackBufferWidth, GraphicsHost.BackBufferHeight); // FNA has made its device
            }

            if (Gfx == null)
            {
                MakeGraphics(Window, GraphicsHost, width, height);
            }
            else if (width != GraphicsHost.RequestedWidth || height != GraphicsHost.RequestedHeight)
            {
                GraphicsHost.Resize(width, height); // the window changed since the host was made
            }

            GraphicsHost.Reset += () =>
            {
                _uiCache.Invalidate();
            };

            SetRefreshRate(Settings.GlobalSettings.FPS);

            _filter = HandleSdlEvent;
            SDL_SetEventFilter(_filter, IntPtr.Zero);

            _host.StartTextInput();

            (_displayScale, _displayDensity) = (DpiScale, Window.PixelDensity);
            NoteSettledSize();
        }

        void IHostedGame.Load()
        {
            Log.Info($"present mode {PresentMode} (vsync {GraphicsHost.VSync}, vsync_mailbox {Settings.GlobalSettings.VsyncMailbox})");
            Log.Info($"SDL3 {SDL_GetRevision()}");
            if (Log.IsEnabled(LogTypes.Trace))
            {
                Log.Trace(DeviceText());
            }

            RefuseWithoutShaders();

            ChooseTextureFormats();

            Fonts.Initialize(Gfx);
            SolidColorTextureCache.Initialize(Gfx);
            Audio = new AudioManager();

            _renderTargets.InitializeBackground(() =>
            {
                using var ms = new MemoryStream(Loader.GetBackgroundImage().ToArray());

                return Images.LoadTexture(Gfx, ms);
            });
            UO.Load(this);
            // the startup renderer decision: with Gpu possible, the world pass is created now, before login; if that
            // fails, auto uses Legacy for the session and forced gpu exits (0xDEAF)
            RendererStartup.AfterDevice(GraphicsHost, CreateStartupGpuWorld);
            Audio.Initialize();
            Settings.GlobalSettings.Encryption = (byte) NetClient.Socket.Load(UO.FileManager.Version, (EncryptionType) Settings.GlobalSettings.Encryption);

            SetScene(new LoginScene(UO.World));
            SetWindowPositionBySettings();
            LogDisplayAndAdapter();
            PerformanceLog.Start(Settings.GlobalSettings);
            RendererStartup.TellPlayer(text => SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_INFORMATION, "ModernUO Client", text, Window.Handle));
        }

        // the one direct call of SDL_GPU here: not on a lost device
        private string DeviceText() => GraphicsHost.SdlGpuDevice == IntPtr.Zero ? $"{GraphicsHost.DriverName}: no SDL_GPU device; no GPU renderer"
            : $"SDL_GPU device 0x{GraphicsHost.SdlGpuDevice:X}: driver={GraphicsHost.SdlGpuBackend} shaders={(Gfx.IsLost ? "?, it is lost" : SDL_GetGPUShaderFormats(GraphicsHost.SdlGpuDevice))}";

        private void ChooseTextureFormats()
        {
            // P-8: the world map texture is Bgra5551 where the device samples it (Metal on Intel Macs does not)
            Game.UI.Gumps.WorldMapImage.ChooseFormat(Gfx);
            Log.Info($"world map texture format: {(Game.UI.Gumps.WorldMapImage.Use16Bit ? "Bgra5551" : "Color")}");

            // world_map_tiles: the same for its Bgr565 tiles
            Game.UI.Gumps.WorldMapTiles.MapTileTextures.Use565 = Gfx.Supports(GfxFormat.Bgr565, false);
        }

        // Neither backend of ours has a shader for the first, and OpenGL ES none for the second; both are off by default.
        internal void RefuseWithoutShaders()
        {
            DepthModel.Refused = GraphicsHost is not FnaHost;

            if (DepthModel.Refused && DepthModel.Requested)
            {
                Log.Warn($"depth_model is not available with {GraphicsHost.DriverName}: off for this session");
            }

            if (GraphicsHost is not FnaHost && LandSurfaceClip.Requested && LandSurfaceClip.LegacyBackendReason(GraphicsHost.DriverName) != null)
            {
                Log.Warn($"land_surface_clip is not available with {GraphicsHost.DriverName}: off for this session");
            }
        }

        void IHostedGame.Unload()
        {
            SDL_GetWindowBordersSize(Window.Handle, out int top, out int left, out _, out _);

            // negative on a monitor left of or above the primary (WindowPlacement)
            Settings.GlobalSettings.WindowPosition = new Point(
                Window.ClientBounds.X - left,
                Window.ClientBounds.Y - top
            );

            Audio?.StopMusic();
            Settings.GlobalSettings.Save();

#if MUOC_DEVTOOLS
            Network.OplDebounceCheck.LogSummary(Network.OplRequestQueue.Budget, "exit");
#endif

            GraphicsHost?.CheckNow(); // Exiting has not run after an exception
            UO.Unload();

            DisposeGraphics();
        }

        /// <summary>
        /// Ends the drawing, users before what they use: the GPU world (it shares the device), the targets, the batcher, the
        /// device. The scene is gone before (Exiting). FNA's host calls Unload when its device is about to go; it releases
        /// what is left, such as the pages of the atlases, then its device, and the window last. After a start that failed
        /// some of these were never made.
        /// </summary>
        internal void DisposeGraphics()
        {
            _gpuWorld?.Dispose();
            _gpuWorld = null;
            _renderTargets?.Dispose();
            _uoSpriteBatch?.Dispose();
            _uoSpriteBatch = null;
            GraphicsHost?.Dispose();
            Gfx = null;
            SolidColorTextureCache.Initialize(null); // no texture outlives its device
            PackSpriteMap.Clear();
        }

        public void SetWindowTitle(string title)
        {
            _windowTitle = title;
            _titleShowsLegacy = !Settings.GlobalSettings.UseGpuWorldRenderer;

            if (Window == null)
            {
                return; // a controller from CreateForTests has no window
            }

            if (_surviveTitle != null)
            {
                Window.Title = _surviveTitle; // a lost GPU device: the title is the only thing still shown

                return;
            }

            // dev builds say so in the title, so nobody mistakes Compatibility frames for the Gpu renderer's
#if MUOC_DEVTOOLS
            string legacy = _titleShowsLegacy ? " [Compatibility renderer]" : "";
#else
            string legacy = "";
#endif

            if (string.IsNullOrEmpty(title))
            {
#if DEV_BUILD
                Window.Title = $"ModernUO Client [dev]{legacy} - {CUOEnviroment.Version}";
#else
                Window.Title = $"ModernUO Client{legacy} - {CUOEnviroment.Version}";
#endif
            }
            else
            {
#if DEV_BUILD
                Window.Title = $"{title} - ModernUO Client [dev]{legacy} - {CUOEnviroment.Version}";
#else
                Window.Title = $"{title} - ModernUO Client{legacy} - {CUOEnviroment.Version}";
#endif
            }
        }

        private string _windowTitle;
        private bool _titleShowsLegacy;
        private string _surviveTitle;

        /// <summary>
        /// Test seam (see Client.UseForTests): a controller without a window, graphics device or game loop; its constructor is
        /// not run. It carries <paramref name="uo"/>, a silent AudioManager, no scene and 1024x768 ClientBounds.
        /// </summary>
        internal static GameController CreateForTests(UltimaOnline uo)
        {
            var game = (GameController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GameController));
            game.UO = uo;
            game._clientBoundsForTests = new Rectangle(0, 0, 1024, 768);
            game.Audio = AudioManager.CreateSilentForTests();

            return game;
        }

        // ClientBounds of a controller from CreateForTests (no window)
        private Rectangle _clientBoundsForTests;

        /// <summary>Test seam: makes <paramref name="scene"/> current without loading it (no UI, no music).</summary>
        internal void SetSceneForTests(Scene scene) => Scene = scene;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T GetScene<T>() where T : Scene
        {
            return Scene as T;
        }

        public void SetScene(Scene scene)
        {
#if MUOC_DEVTOOLS
            if (scene == null && Replay.ReplayOfflineHost.Active != null)
            {
                try { Scene?.Dispose(); }
                finally { Scene = null; }
                return;
            }
#endif
            if (Scene != null)
            {
                GraphicsHost?.CheckNow(); // the scene releases its textures; the next update takes a loss
            }

            Scene?.Dispose();
            Scene = scene;
            Scene?.Load();
        }

        // RendererStartup's world probe: the Gpu world pass for map 0, kept for the session (a facet change recreates it)
        private string CreateStartupGpuWorld()
        {
            string error = null;
            _gpuWorld ??= GpuWorldRenderer.TryCreate(GraphicsHost, UO.FileManager, out error);

            if (_gpuWorld != null && !_gpuWorld.TryEnsureFacet(0, out error))
            {
                if (Gfx.IsLost && Settings.GlobalSettings.DeviceRecreate && GraphicsHost.CanRecreate)
                {
                    _worldStartWaits = true; // no failure of the world: the new device decides (MakeWorldAgain)

                    return null;
                }

                _gpuWorld.Dispose();
                _gpuWorld = null;
            }

            return _gpuWorld == null ? error ?? "the GPU world pass could not be created" : null;
        }

        /// <summary>The GPU world renderer; null in a Legacy session (chosen at startup: forced, or auto without a usable Gpu
        /// world) or after a failed setup, which exits the client at the end of the frame (GpuDeviceLost.FailWorldSetup):
        /// a session never falls back to Legacy after startup.</summary>
        internal GpuWorldRenderer GetGpuWorld()
        {
            if (ArtRetryActive) return _gpuWorld;
            if (ArtFallbackActive || !Settings.GlobalSettings.UseGpuWorldRenderer || _gpuWorldFailed)
            {
                return null;
            }

            if (_gpuWorld == null)
            {
                _gpuWorld = GpuWorldRenderer.TryCreate(GraphicsHost, UO.FileManager, out string error);
                _gpuWorldFailed = _gpuWorld == null;

                if (_gpuWorldFailed)
                {
                    GpuDeviceLost.FailWorldSetup(error);
                }
            }

            return _gpuWorld;
        }

        /// <summary>DevBench reinit: drops the GPU world pass (recreated on the next frame, as on a facet change) and, with
        /// <paramref name="dropTarget"/>, the world render target (recreated, as at login).</summary>
        internal void DebugRecreateGpuWorld(bool dropTarget)
        {
            _gpuWorld?.Dispose();

            if (dropTarget)
            {
                _renderTargets.WorldRenderTarget?.Dispose();
            }
        }

        public void SetVSync(bool value)
        {
            Settings.GlobalSettings.VSync = value;

            if (!GpuDeviceLost.Surviving)
            {
                GraphicsHost.SetVSync(value);
            }
        }

        // 0 = uncapped (no frame limiter)
        public void SetRefreshRate(int rate)
        {
#if MUOC_DEVTOOLS
            // MUOC_FPS=<n> caps a driver session (started with -fps 0) so the evloop-1 gates exercise the
            // event loop's waits
            if (_fpsEnv > 0)
            {
                rate = _fpsEnv;
            }
#endif

            if (rate <= 0)
            {
                rate = 0;
            }
            else if (rate < Constants.MIN_FPS)
            {
                rate = Constants.MIN_FPS;
            }
            else if (rate > Constants.MAX_FPS)
            {
                rate = Constants.MAX_FPS;
            }

            float frameDelay = LoopTiming.FrameDelayMs(rate);

            FrameDelay[0] = FrameDelay[1] = (uint)frameDelay;
            FrameDelay[1] = FrameDelay[1] >> 1;

            Settings.GlobalSettings.FPS = rate;

            _intervalFixedUpdate[0] = frameDelay;
            _intervalFixedUpdate[1] = 100; // 10 FPS while inactive (ReduceFPSWhenInactive); was 217 ms (about 4.6 FPS)
        }

        private void SetWindowPosition(int x, int y)
        {
            SDL_SetWindowPosition(Window.Handle, x, y);
        }

        public void SetWindowSize(int width, int height)
        {
            //width = (int) ((double) width * Client.Game.GraphicsHost.RequestedWidth / Client.Game.Window.ClientBounds.Width);
            //height = (int) ((double) height * Client.Game.GraphicsHost.RequestedHeight / Client.Game.Window.ClientBounds.Height);

            /*if (CUOEnviroment.IsHighDPI)
            {
                width *= 2;
                height *= 2;
            }
            */

            ApplyBackBufferSize(ref width, ref height, explicitSize: true);
        }

        // SetWindowSize; false when nothing was applied. Display change guard (DisplaySettle.DecideResize): an explicit size is
        // clamped to the window's display, or held while the displays change and applied at the settle; a size taken from the
        // window is applied as it is, or left to the settle's sync. The sizes are the ones applied.
        private bool ApplyBackBufferSize(ref int width, ref int height, bool explicitSize, bool viaClientSize = false)
        {
            if (GpuDeviceLost.IsLost || GpuDeviceLost.FnaLossPending)
            {
                return false; // a backbuffer reset stalls on the lost device
            }

            if (width <= 0 || height <= 0)
            {
                return false; // FNA throws on a zero backbuffer; see WindowOnClientSizeChanged
            }

            switch (_displaySettle.DecideResize(_displayApplyDue, explicitSize))
            {
                case ResizeAction.Hold:
                    _displaySettle.SetPending(width, height, viaClientSize);

                    return false;

                case ResizeAction.LeaveToSync:
                    return false;

                case ResizeAction.ApplyClamped:
                    ClampToWindowDisplay(ref width, ref height);

                    break;
            }

            if (explicitSize)
            {
                Window.RequestSize(width, height);

                if (_host.OwnsWindow)
                {
                    // the window may refuse the size or take another one, and then no event says so: Update compares
                    _windowSizeDirty = true;
                }
            }

            // Our window reports every size, also one that was asked for above: one reset for each. FNA's manager compares for
            // itself. Both sizes, so that a reset that failed is tried again.
            if (!_host.OwnsWindow || width != GraphicsHost.RequestedWidth || height != GraphicsHost.RequestedHeight
                || width != GraphicsHost.BackBufferWidth || height != GraphicsHost.BackBufferHeight)
            {
                GraphicsHost.Resize(width, height);
            }

            RefreshGeometry();

            return true;
        }

        // The windowed state before going borderless at runtime, restored when the border comes back.
        private Rectangle? _windowedBeforeBorderless;
        private bool _maximizedBeforeBorderless;
        private bool _windowedRescaled; // the display's scale has changed since

        public void SetWindowBorderless(bool borderless)
        {
            SDL_WindowFlags flags = (SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle);

            if ((flags & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) != 0 && borderless)
            {
                return;
            }

            if ((flags & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) == 0 && !borderless)
            {
                return;
            }

            uint display = SDL_GetDisplayForWindow(Window.Handle);

            if (borderless)
            {
                _maximizedBeforeBorderless = (flags & SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0;

                // A maximized window keeps its maximized rectangle when the caption goes away: Windows then shows the
                // content below where the client area starts (the mouse is off by the caption height), and SDL defers
                // the size and position below until the window is restored. So restore it first.
                if (_maximizedBeforeBorderless)
                {
                    SDL_RestoreWindow(Window.Handle);
                    SDL_SyncWindow(Window.Handle);
                }
                else
                {
                    SDL_GetWindowPosition(Window.Handle, out int wx, out int wy);
                    SDL_GetWindowSize(Window.Handle, out int ww, out int wh);
                    _windowedBeforeBorderless = new Rectangle(wx, wy, ww, wh);
                }

                SDL_SetWindowBordered(Window.Handle, false);
                SDL_GetDisplayBounds(display, out SDL_Rect bounds);
                // The position first: a window that grows on to a display of another scale gets that display's DPI, and on the
                // way back SDL scales it (3.4.22). After the size again: the system may have moved it.
                SDL_SetWindowPosition(Window.Handle, bounds.x, bounds.y);
                SDL_SetWindowSize(Window.Handle, bounds.w, bounds.h);
                SDL_SetWindowPosition(Window.Handle, bounds.x, bounds.y);
            }
            else
            {
                SDL_SetWindowBordered(Window.Handle, true);

                if (_windowedBeforeBorderless is { } before && !_maximizedBeforeBorderless)
                {
                    if (_windowedRescaled)
                    {
                        // the scaled size can be larger than the display, as in ApplyDisplayScaleChange
                        float density = SDL_GetWindowPixelDensity(Window.Handle);
                        int width = (int)Math.Round(before.Width * density), height = (int)Math.Round(before.Height * density);

                        if (density > 0 && ClampToWindowDisplay(ref width, ref height))
                        {
                            int centred = (int)(0x2FFF0000 | display); // SDL_WINDOWPOS_CENTERED_DISPLAY
                            before = new Rectangle(centred, centred, (int)(width / density), (int)(height / density));
                        }
                    }

                    // The size after the position too: a window that goes back over the edge to a display of another scale is scaled
                    // by SDL there. Not the position first: as large as its display, the window would then lie on the next one, and
                    // the display guard would take that for a move.
                    SDL_SetWindowSize(Window.Handle, before.Width, before.Height);
                    SDL_SetWindowPosition(Window.Handle, before.X, before.Y);
                    SDL_SetWindowSize(Window.Handle, before.Width, before.Height);
                }
                else
                {
                    // Started borderless, or maximized before: fill the usable area with the border back.
                    SDL_MaximizeWindow(Window.Handle);
                }

                _windowedBeforeBorderless = null;
                _windowedRescaled = false;
                _maximizedBeforeBorderless = false;
            }

            SDL_SyncWindow(Window.Handle);
            ApplyWindowPixelSize();
        }

        // The back buffer (and the UI target sized from it) must match the window's real client area: FNA presents the
        // back buffer stretched over it, and Mouse maps window coordinates through it. FNA forwards the resize event only
        // while the window has focus, so a change made here (or with the window unfocused) is applied directly.
        private void ApplyWindowPixelSize()
        {
            SDL_GetWindowSizeInPixels(Window.Handle, out int width, out int height);

            if (width <= 0 || height <= 0)
            {
                return;
            }

            if (!ApplyBackBufferSize(ref width, ref height, explicitSize: false))
            {
                return;
            }

            WorldViewportGump viewport = UIManager.GetGump<WorldViewportGump>();

            if (viewport != null && ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.GameWindowFullSize)
            {
                viewport.ResizeGameWindow(DrawnSize(width, height));
                viewport.X = -5;
                viewport.Y = -5;
            }
        }

        public void MaximizeWindow()
        {
            SDL_MaximizeWindow(Window.Handle);

            // the window's own (maximized) size, so not clamped; held for the settle's sync while the displays change, and
            // not applied on a lost device
            Window.GetBackBufferSize(out int width, out int height);
            ApplyBackBufferSize(ref width, ref height, explicitSize: false);
        }

        public bool IsWindowMaximized()
        {
            SDL_WindowFlags flags = (SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle);

            return (flags & SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0;
        }

        public void RestoreWindow()
        {
            SDL_RestoreWindow(Window.Handle);
        }

        // L1: the per-frame network drain. MUOC_NET_CAP_BYTES / MUOC_NET_CAP_PACKETS override the caps for measurements
        // (MUOC_NET_CAP_BYTES=1 reads one 4 KB slice per frame, as before the drain loop).
        private static readonly int _netCapBytes = int.TryParse(Environment.GetEnvironmentVariable("MUOC_NET_CAP_BYTES"), out var cb) && cb > 0 ? cb : NetClient.DefaultFrameByteCap;
        private static readonly int _netCapPackets = int.TryParse(Environment.GetEnvironmentVariable("MUOC_NET_CAP_PACKETS"), out var cp) && cp > 0 ? cp : NetClient.DefaultFramePacketCap;
        private static readonly double _netCapMs = double.TryParse(Environment.GetEnvironmentVariable("MUOC_NET_CAP_MS"), out var cm) && cm > 0 ? cm : NetClient.DefaultFrameMs;
        private static readonly bool _netTrace = (NetClient.TrackAvailable = Environment.GetEnvironmentVariable("MUOC_NET_TRACE") == "1");
        private Func<ArraySegment<byte>, int> _parseSlice;

        private int ParseSlice(ArraySegment<byte> data) => PacketHandlers.Handler.ParsePackets(NetClient.Socket, UO.World, data);

        private uint _poolTrimTick;

        // set by the event filter, which may run on another thread; read on the main thread in Update
        private volatile bool _windowSizeDirty;

        private void SyncBackBufferToWindow()
        {
            _windowSizeDirty = false;
            SDL_GetWindowSizeInPixels(Window.Handle, out int width, out int height);

            if (width > 0 && height > 0
                && (width != GraphicsHost.RequestedWidth || height != GraphicsHost.RequestedHeight || BackBufferIsBehind))
            {
                WindowOnClientSizeChanged(width, height);
            }
        }

        private static readonly TimeSpan _backBufferRetryInterval = TimeSpan.FromSeconds(1);
        private TimeSpan _backBufferRetryAt; // zero: nothing is waiting

        // SDL_GPU had no memory for the size it was asked for, and the picture is scaled. FNA throws instead, and in its own
        // window it changes the back buffer by itself.
        private bool BackBufferIsBehind => GraphicsHost is not (null or FnaHost) &&
            (GraphicsHost.BackBufferWidth != GraphicsHost.RequestedWidth || GraphicsHost.BackBufferHeight != GraphicsHost.RequestedHeight);

        // What a full-size game viewport covers. While the back buffer is behind, the picture is made for the size it has.
        private Point DrawnSize(int width, int height) =>
            BackBufferIsBehind ? new Point(GraphicsHost.BackBufferWidth, GraphicsHost.BackBufferHeight) : new Point(width, height);

        /// <summary>Asks again for a back buffer that did not get its size, once a second: no event would.</summary>
        internal bool BackBufferRetryDue(TimeSpan now)
        {
            if (!BackBufferIsBehind)
            {
                _backBufferRetryAt = default;

                return false;
            }

            bool due = _backBufferRetryAt != default && now >= _backBufferRetryAt;

            if (due || _backBufferRetryAt == default)
            {
                _backBufferRetryAt = now + _backBufferRetryInterval;
            }

            if (due)
            {
                _changePending = true; // also when the client draws only on change
            }

            return due;
        }

        void IHostedGame.Update(in FrameTime time)
        {
#if MUOC_DEVTOOLS
            if (Time.UsesRecordingClock) Replay.ReplayClock.BeforeClientUpdate(time);
            DevTools.TransitionTelemetry.Update();
            if (Diagnostics.On) Diagnostics.Update();
#endif
            PerformanceLog.TurnStart();
            RenderInfoCheck();
            DisplayGuardUpdate();
            GpuDeviceLost.TakePendingFnaLoss();
            GpuDeviceLost.TakeDeviceLoss(Gfx);
            bool surviving = GpuDeviceLost.Surviving;

            if (surviving)
            {
                surviving = !RecreateDevice();
            }

            if (surviving)
            {
                SurviveUpdate();
            }

            if (_windowSizeDirty || BackBufferRetryDue(time.Total))
            {
                SyncBackBufferToWindow();
            }
            FrameStats.Begin(FramePhase.Update);
            FrameStats.Inc(FrameCounter.LoopTicks);
            _updateStartTs = Stopwatch.GetTimestamp();
            _tickMode = DecideLoopMode();
            _sleepInWait = -1; // of a turn that ended without a wait

            if (LoopStats.On)
            {
                LoopStats.NoteTick();
                LoopStats.NoteUpdateStart(SDL_GetTicksNS());
            }
#if MUOC_DEVTOOLS
            if (LoopIdleCheck.On)
            {
                LoopIdleCheck.UpdateStart(_updateStartTs, (uint)time.Total.TotalMilliseconds, Settings.GlobalSettings.EventLoopIdleWait,
                    Settings.GlobalSettings.EventLoopIdleWait && _tickMode == LoopMode.Event, Math.Max(1, Settings.GlobalSettings.EventLoopMaxWaitMs),
                    Audio?.MusicStarved ?? false);
            }
#endif

            if (Profiler.InContext(Profiler.ProfilerContext.OUT_OF_CONTEXT))
            {
                Profiler.ExitContext(Profiler.ProfilerContext.OUT_OF_CONTEXT);
            }

#if MUOC_DEVTOOLS
            if (!Time.UsesRecordingClock)
#endif
                Time.Ticks = (uint)time.Total.TotalMilliseconds;
#if MUOC_DEVTOOLS
            // net-rework parity harness (MUOC_NET_CAPTURE / MUOC_NET_REPLAY / MUOC_NET_TRACE_OUT); a replay sets the frame clock
            if (Network.Harness.NetHarness.On) Network.Harness.NetHarness.Frame();
#endif
#if MUOC_DEVTOOLS
            if (!Time.UsesRecordingClock)
#endif
                Time.Delta = (float)time.Elapsed.TotalSeconds;

            // the large buffer pool keeps free buffers up to its per-use caps (LargePoolCaps); General and Page ones idle for
            // 180 s go back to the GC, Region ones stay (one teleport's swap set)
            if (Time.Ticks - _poolTrimTick >= 5000)
            {
                _poolTrimTick = Time.Ticks;
                Uo.Buffers.LargeBufferPool.TrimIdle(Uo.Buffers.LargeBufferPool.DefaultIdleMs);
            }

            VisualDue.BeginUpdate();
            VisualDue.Tracking = LoopTiming.TracksVisualDue(_tickMode, _displayCapActive);
#if MUOC_DEVTOOLS
            if (!Time.UsesRecordingClock)
#endif
                Time.Frame++;
            _totalUpdates++;
            // art_container_prefetch: last frame's art upload/prefetch allowance ends here (Map.UpdateLoading grants the next)
            UO.Arts?.AdvanceFrame();
            // anim_atlas_lru / atlas_lru: the page clock, and with the switches on the budgets and evictions, before anything
            // is drawn. Holders of atlas textures between frames check AtlasPageClock.FreedEpoch (MobileFrameCache's Legacy
            // replays, Legacy chunk meshes, Map's art waits) or IsDisposed (RenderedText's quad runs, recorded UI passes).
            long atlasNowMs = MUOC.Renderer.Animations.AtlasPageClock.MonotonicMs();
            bool atlasUnfocused = FocusRule.IsInactive(IsActive, FocusRule.Automation, FocusRule.ForceInactive);
            if (!surviving)
            {
                // a lost GPU device: no page evictions (texture disposals); nothing new is uploaded
                UO.Animations?.Tick(atlasNowMs, atlasUnfocused);
                AtlasLruSetup.Tick(UO, atlasNowMs, atlasUnfocused);
                UO.TickHueTables(Gfx, Batcher);
                Fonts.Tick();
                SolidColorTextureCache.Tick();
            }

            // the renderer can be switched at runtime (-worldrenderer command, DevBench world:legacy)
            if (_titleShowsLegacy == Settings.GlobalSettings.UseGpuWorldRenderer)
            {
                SetWindowTitle(_windowTitle);
            }

            RefreshGeometry();
            Mouse.Update();

            FrameStats.Begin(FramePhase.Packets);
            _parseSlice ??= ParseSlice;
            var drainStart = _netTrace || LoopStats.On ? Stopwatch.GetTimestamp() : 0;
            int capBytes = _netCapBytes, capPackets = _netCapPackets;

            int netSignaled = -1;

            if (_tickMode == LoopMode.Event)
            {
#if MUOC_DEVTOOLS
                if (Diagnostics.On) netSignaled = _waiter.NetSignaled; // before BindNet resets it
#endif
                _waiter.BindNet(NetClient.Socket);

                // one drain per frame or wake instead of one per ~1 ms: the byte and packet caps scale with the time since the last
                double sinceDrain = _lastDrainTs == 0 ? 0 : (_updateStartTs - _lastDrainTs) * 1000.0 / Stopwatch.Frequency;
                capBytes = LoopTiming.ScaleCap(capBytes, sinceDrain);
                capPackets = LoopTiming.ScaleCap(capPackets, sinceDrain);
            }

            _lastDrainTs = _updateStartTs;
            int generation = NetClient.Socket.ConnectionGeneration;
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.LoopDrainStart(1, _updateStartTs, netSignaled);
#endif
            var packetsCount = NetClient.Socket.Drain(_parseSlice, capBytes, capPackets, _netCapMs);
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.LoopDrainEnd(NetClient.Socket.LastDrainBytes);
#endif

            if (LoopStats.On)
            {
                LoopStats.NoteDrain(drainStart, Stopwatch.GetTimestamp(), NetClient.Socket.LastDrainBytes);
            }

            NoteDrainResult(_updateStartTs, NetClient.Socket.LastDrainBytes, packetsCount, generation);

            if (_netTrace && (NetClient.Socket.LastDrainAvailable > 0 || NetClient.Socket.LastDrainBytes > 0))
            {
                Log.Info($"[net] t={Environment.TickCount64} frame={_totalFrames} avail={NetClient.Socket.LastDrainAvailable} bytes={NetClient.Socket.LastDrainBytes} slices={NetClient.Socket.LastDrainSlices} packets={packetsCount} ms={Stopwatch.GetElapsedTime(drainStart).TotalMilliseconds:0.00}");
            }

            if (FrameStats.On)
            {
                FrameStats.Set(FrameCounter.NetAvail, NetClient.Socket.LastDrainAvailable);
                FrameStats.Add(FrameCounter.NetBytes, NetClient.Socket.LastDrainBytes);
                FrameStats.Add(FrameCounter.NetSlices, NetClient.Socket.LastDrainSlices);
                FrameStats.Add(FrameCounter.NetPackets, packetsCount);
                FrameStats.NoteDrainCap(NetClient.Socket.LastDrainCap, NetClient.Socket.LastDrainRemaining);
            }

            NetClient.Socket.Statistics.TotalPacketsReceived += (uint)packetsCount;
            if (_tickMode != LoopMode.Event) NetClient.Socket.Flush();
            FrameStats.End(FramePhase.Packets);

            if (Scene != null && Scene.IsLoaded && !Scene.IsDestroyed)
            {
                FrameStats.Begin(FramePhase.SceneUpdate);
                Profiler.EnterContext(Profiler.ProfilerContext.UPDATE_WORLD);
                Scene.Update();
                Profiler.ExitContext(Profiler.ProfilerContext.UPDATE_WORLD);
                FrameStats.End(FramePhase.SceneUpdate);
            }

            FrameStats.Begin(FramePhase.UiUpdate);
            // gumps decoded ahead on workers (Gump.Request): into the atlas before the UI asks for them, 1 ms at most
            UO.Gumps?.DrainReady(System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 1000);
            UIManager.Update();
            PackReport.Poll();
            FrameStats.End(FramePhase.UiUpdate);

            _totalElapsed += time.Elapsed.TotalMilliseconds;
            _currentFpsTime += time.Elapsed.TotalMilliseconds;

            if (_currentFpsTime >= 1000)
            {
                CUOEnviroment.CurrentRefreshRate = (uint)(_totalFrames * 1000.0 / _currentFpsTime);
                CUOEnviroment.CurrentLoopRate = (uint)(_totalUpdates * 1000.0 / _currentFpsTime);
                CUOEnviroment.ShownRefreshRate = FpsDisplay.Shown(CUOEnviroment.CurrentRefreshRate, _displayCapActive, _displayHz, Settings.GlobalSettings.FPS);

                _totalFrames = 0;
                _totalUpdates = 0;
                _currentFpsTime = 0;
            }

            // polled, not event-driven: a window that never had the focus gets no focus-lost event. Only the event loop asks for it
            bool eventLoop = _tickMode == LoopMode.Event;
            bool inputFocus = eventLoop && (((SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle)) & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0;
            bool hasFocus = FocusRule.HasFocus(IsActive, inputFocus, eventLoop);
            // FocusRule: an automated session counts as focused; the simulated `inactive on` forces this path
            bool inactive = FocusRule.IsInactive(hasFocus, FocusRule.Automation, FocusRule.ForceInactive)
                && ProfileManager.CurrentProfile != null
                && (ProfileManager.CurrentProfile.ReduceFPSWhenInactive || FocusRule.ForceInactive);
            double x = PresentModeRule.CapInterval(_intervalFixedUpdate[inactive ? 1 : 0], PresentMode, _displayHz);
            _suppressedDraw = false;
            // a lost GPU device: nothing can be drawn, so every frame takes the minimized path (no prepare, draw or present)
            // a screenshot that waits is drawn also when minimized, which only automated runs need: a player's minimized window gets no keys
            bool minimized = surviving || (IsMinimizedForDrawSkip() && _screenshotPath == null) || DisplayGuardHold();
            _tickInterval = x;
            _tickDrawSkipped = minimized;
            bool displayDue = DisplayDrawDue(inactive, minimized);
            // present on change (evloop-2, baked in after quiet-1115) runs wherever the event loop and the display-rate cap both
            // run; an fps cap, an inactive or minimized window, the legacy loop and vsync on (unless vsync_present_on_change or
            // mailbox mode) keep their own cadence below
            _presentOnChange = _tickMode == LoopMode.Event && _displayCapActive && !surviving;

            if (_presentOnChange)
            {
                displayDue = PresentOnChangeDue();
            }
            else if (surviving)
            {
                displayDue = false;
            }

            _displayDrawDue = displayDue;
            ServicePing(displayDue);

            // throttle_update_when_inactive: an inactive or minimized client's frames that skip draw sleep longer, so Update (and
            // the packet drain at its start) runs every ~12 ms instead of every ~1 ms; a packet waits at most one such sleep
            int idleSleepMs = DeviceLostRule.IdleSleepMs(surviving, inactive || minimized, Settings.GlobalSettings.ThrottleUpdateWhenInactive);

            if (minimized)
            {
                // skip_draw_when_minimized: nothing to show, so no world prepare, draw or present; packets, update and audio above
                // and below keep running. The first frame after a restore draws in full (the world target preserves its contents).
                _totalElapsed = 0;
                _suppressedDraw = true;
                _host.SuppressDraw();
#if MUOC_DEVTOOLS
                if (Time.UsesRecordingClock)
                {
                    Replay.ReplayClock.BeforeClientDraw(time, skipped: true);
                    (Scene as GameScene)?.OnDrawSkipped(Replay.ReplayClock.SkippedDrawElapsedMilliseconds(time));
                }
                else
#endif
                (Scene as GameScene)?.OnDrawSkipped(time.Elapsed.TotalMilliseconds);

                if (_tickMode == LoopMode.Legacy)
                {
                    LegacySleep(idleSleepMs);
                }
            }
            else if (_displayCapActive)
            {
                _totalElapsed = 0;
                if (!displayDue)
                {
                    _suppressedDraw = true;
                    _host.SuppressDraw();

                    // the event loop waits in EventLoopWait. The legacy loop spins here on purpose (owner, 2026-11-19): a 1 ms
                    // sleep raised its ping RTT p50 from 0.14 to 3.0 ms; the CPU fix is the event loop's
                    // wait on every OS, not a sleep
                }
            }
            else if (x <= 0)
            {
                _totalElapsed = 0;
            }
            else if (_tickMode == LoopMode.Event)
            {
                // the wait at the end of the tick (EventLoopWait) runs until the next draw is due
                if (LoopTiming.DrawDue(_totalElapsed, x, out double carried))
                {
                    _totalElapsed = carried;
                }
                else
                {
                    _suppressedDraw = true;
                    _host.SuppressDraw();
                }
            }
            else if (_totalElapsed > x)
            {
                _totalElapsed %= x;
            }
            else
            {
                _suppressedDraw = true;
                _host.SuppressDraw();

                LegacySleep(idleSleepMs);
            }

#if MUOC_DEVTOOLS
            // Shadow the original draw decision on the same loop input, including the original cap/minimized policies.
            if (PresentCapCheck.On) PresentCapCheck.OldDecision(!_suppressedDraw || _displayCapActive);
            if (VsyncPresentCheck.On)
            {
                bool vsync = GraphicsHost.VSync;
                bool engaged = _presentOnChange && vsync;
                VsyncPresentCheck.Update(Stopwatch.GetTimestamp(), Settings.GlobalSettings.VsyncPresentOnChange, vsync, PresentMode == PresentModeKind.Mailbox, engaged, _displayHz, _displayPeriod);
                // engaged, the old vsync path drew every tick (it is engaged only when not minimized)
                VsyncPresentCheck.Decision(engaged || !_suppressedDraw, !_suppressedDraw, displayDue);
            }
#endif
            UO.GameCursor?.Update();
            Audio?.Update();

#if MUOC_DEVTOOLS
            DevBench.EndAutomatedRunOnDeviceLost();
#endif

            if (DevBench.Enabled)
            {
                DevBench.Update(this);
            }


            // every due action: one Update per frame or wake, not one per ~1 ms
            _queuedRan = _queuedActions.RunDue(Time.Ticks) > 0;

            if (_queuedRan)
            {
                _changePending = true;
            }

            _host.ServeSound();

            // event loop: scene/UI/actions can queue sends after the packet phase. Flush before drawing or waiting.
            if (_tickMode == LoopMode.Event)
            {
                int flushGeneration = NetClient.Socket.ConnectionGeneration;
                NetClient.Socket.Flush();

                if (NetClient.Socket.ConnectionGeneration != flushGeneration)
                {
                    // present-on-change: a failed send ended the connection
                    _changePending = true;
                }
            }

            FrameStats.End(FramePhase.Update);
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.UpdateEnd();
#endif
            PerformanceLog.UpdateEnd();

            // no frame for this Update's input; otherwise it waits for the next frame
            if (LoopStats.On && LoopTiming.DropsPendingInput(_tickDrawSkipped, _presentOnChange, _suppressedDraw, _changePending))
            {
                LoopStats.NoteInputUnseen();
            }
        }

        private bool _pingAfterPresent;

        // present-on-change: the ping goes out from here, after the draw decision, so one due just before a present is held
        // until right after it (LoopTiming.HoldPingForPresent). Off: GameScene.Update sends it, as before.
        private void ServicePing(bool drawsNow)
        {
            _pingAfterPresent = false;

            if (Scene is not GameScene gs || !gs.IsLoaded || gs.IsDestroyed)
            {
                return;
            }

            bool loopOwned = gs.LoopSendsPing;
            gs.LoopSendsPing = _presentOnChange;

            // a switch change: a ping the scene skipped last tick goes out now
            if (!loopOwned || !gs.PingDue)
            {
                return;
            }

            double msUntilPresent = drawsNow ? 0 : MsUntilPresentOnChange();

            if (LoopTiming.HoldPingForPresent(_presentOnChange, drawsNow, msUntilPresent, (double)Time.Ticks - (gs.PingDueTick + 1)))
            {
                _pingAfterPresent = drawsNow;

                return;
            }

            gs.SendPing();
        }

        // after Present, before the wait: no network work between Draw and Present
        private void SendHeldPing()
        {
            _pingAfterPresent = false;

            if (Scene is not GameScene gs || !gs.PingDue)
            {
                return;
            }

            gs.SendPing();
            int generation = NetClient.Socket.ConnectionGeneration;
            NetClient.Socket.Flush();

            if (NetClient.Socket.ConnectionGeneration != generation)
            {
                _changePending = true;
            }
        }

        /// <summary>Test seam, null in production: called before the legacy loop's sleep.</summary>
        internal Action BeforeLegacySleep;

        // from Update: FNA's host sleeps right here, ours in Wait
        private void LegacySleep(int ms)
        {
            if (_host.OwnsWindow)
            {
                _sleepInWait = ms;
            }
            else
            {
                Sleep(ms);
            }
        }

        private void Sleep(int ms)
        {
            BeforeLegacySleep?.Invoke();
            FrameStats.Inc(FrameCounter.LoopWaits);

            if (LoopStats.On)
            {
                LoopStats.NoteSleep();
            }

            Thread.Sleep(ms);
        }

#if MUOC_DEVTOOLS
        // DevBench plan entry minimized:on|off: stands in for a minimized window (no OS window state is touched)
        internal static bool DevForceMinimized;
#endif

        private bool IsMinimizedForDrawSkip()
        {
            if (!Settings.GlobalSettings.SkipDrawWhenMinimized)
            {
                return false;
            }

            bool forced = false;
#if MUOC_DEVTOOLS
            forced = DevForceMinimized;
#endif
            // polled, not event-driven: a plugin can consume the window events; Wayland sets no minimized flag (the switch does nothing there)
            bool real = !forced && !FocusRule.Automation
                && (((SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle)) & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0;

            return FocusRule.IsMinimized(real, FocusRule.Automation, forced);
        }

        void IHostedGame.Draw(in FrameTime time)
        {
            if (GpuDeviceLost.Surviving)
            {
                GpuDeviceLost.NoteDrawWhileSurviving(); // BeginFrame refuses while surviving; counted for the live check
            }

#if MUOC_DEVTOOLS
            if (Time.UsesRecordingClock) Replay.ReplayClock.BeforeClientDraw(time);
#endif
#if MUOC_DEVTOOLS
            DevTools.TransitionTelemetry.BeginDraw();
#endif
            _drawStartTs = Stopwatch.GetTimestamp();

            if (ReadsPicture)
            {
                GraphicsHost.WillRead();
            }

            if (LoopStats.On) LoopStats.NoteDraw();
            bool assetFallback = AssetWake.FallbackTick != long.MaxValue && Time.Ticks >= AssetWake.FallbackTick;
            bool assetScheduled = assetFallback && AssetWake.FallbackScheduled;
            BeginPresentedChange();
            long assetSignalTs = AssetWake.BeginDraw();
#if MUOC_DEVTOOLS
            if (AssetWakeCheck.On)
            {
                AssetWakeCheck.Draw(assetSignalTs, _drawStartTs, DisplayIntervalMs, AssetWake.Enabled,
                    assetFallback && assetSignalTs == 0 && !assetScheduled, assetScheduled && assetSignalTs == 0);
                _assetPublishedAtDraw = MUOC.Renderer.AssetSignal.PublishedCount;
            }

            if (LookPrefetch.Check && UO.World is { InGame: true })
            {
                LookPrefetchCheck.Draw(UO.World);
            }

            if (MobileFadeIn.Check && UO.World is { InGame: true })
            {
                MobileFadeCheck.Frame();
            }
#endif
            LookPrefetch.BeginDraw();
            VisualDue.BeginDraw();
            FrameStats.Begin(FramePhase.Draw);
            FrameStats.Begin(FramePhase.DrawSetup);

            // In game the world target always keeps its contents: the GPU pass draws into it outside FNA, and a world entry or
            // teleport (or a switch back from the developer Legacy mode) holds the last frame in it (WorldSettleGate).
            _renderTargets.PreserveWorldContents = Scene is GameScene;
            _renderTargets.WorldFade = 1f; // GameScene lowers it while there is no world frame yet
            _renderTargets.WorldCover = null;
            RefreshGeometry();
            _renderTargets.EnsureSizes(Gfx, _geometry);

            if (!_loggedWorldTexture && GraphicsHost.SdlGpuDevice != IntPtr.Zero && _renderTargets.WorldRenderTarget != null)
            {
                _loggedWorldTexture = true;
                Log.Trace($"WorldRenderTarget SDL_GPUTexture: 0x{GraphicsHost.SdlGpuTextureOf(_renderTargets.WorldRenderTarget):X}");
            }

#if MUOC_DEVTOOLS
            if (Diagnostics.On)
            {
                DiagDisplay();
                Diagnostics.Draw();
            }
#endif
            Profiler.EndFrame();
            Profiler.BeginFrame();

            if (Profiler.InContext(Profiler.ProfilerContext.OUT_OF_CONTEXT))
            {
                Profiler.ExitContext(Profiler.ProfilerContext.OUT_OF_CONTEXT);
            }

            Profiler.EnterContext(Profiler.ProfilerContext.RENDER_FRAME);

#if MUOC_DEVTOOLS
            if (PresentCapCheck.On) PresentCapCheck.Draw(_displayDrawDue);
#endif

            // ui_border_bake: the composite writes every back-buffer pixel opaque (or clears it in the full composite), so
            // the back buffer needs no clear first
            FrameStats.End(FramePhase.DrawSetup);

            if (Scene != null && Scene.IsLoaded && !Scene.IsDestroyed)
            {
                Scene.Draw(_uoSpriteBatch, _renderTargets);
            }

            // A transient zero-sized window (minimised, mid-resize, or right after a device reset) leaves no UI target to
            // draw into: skip the UI rather than draw into an empty back buffer.
            bool drawUi = _renderTargets.UiRenderTarget != null && !_renderTargets.UiRenderTarget.IsDisposed
                && GraphicsHost.RequestedWidth > 0 && GraphicsHost.RequestedHeight > 0;

            if ((UO.World?.InGame ?? false) && SelectedObject.Object is TextObject t)
            {
                if (t.IsTextGump)
                {
                    t.ToTopD();
                }
                else
                {
                    UO.World.WorldTextManager?.MoveToTop(t);
                }
            }

            SelectedObject.HealthbarObject = null;
            SelectedObject.UiSelectedContainerSerial = SelectedObject.SelectedContainer?.Serial ?? 0;
            SelectedObject.SelectedContainer = null;

            FrameStats.Begin(FramePhase.UiPass);
            int uiFlushes0 = UltimaBatcher2D.FrameFlushes, uiDrawCalls0 = UltimaBatcher2D.FrameDrawCalls;
            long uiFna0 = UltimaBatcher2D.FrameGpuTicks;

            if (drawUi && _renderTargets.UiCacheRenderTarget is { IsDisposed: false })
            {
                DrawUiCached();
            }
            else
            {
                _uiCache.Invalidate();
                NoteUiChangedEverywhere();

                DrawUiDirect(drawUi);
            }

            FrameStats.End(FramePhase.UiPass);

            if (drawUi)
            {
                FrameStats.Set(FrameCounter.UiFlushes, UltimaBatcher2D.FrameFlushes - uiFlushes0);
                FrameStats.Set(FrameCounter.UiDrawCalls, UltimaBatcher2D.FrameDrawCalls - uiDrawCalls0);
                FrameStats.AddTicks(FramePhase.UiFna, UltimaBatcher2D.FrameGpuTicks - uiFna0);
            }

            _waitBeforeComposite = GraphicsHost.WindowWait;
            FrameStats.Begin(FramePhase.Composite);
            long bakedBefore = _renderTargets.BorderBakeState.BakedPixels;
            bool black = _firstPictureWaits && HoldFirstPicture();
            _renderTargets.Draw(_uoSpriteBatch);

            if (black)
            {
                Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 0, 0, 1))); // over all that this frame drew, as the new window is
                _changePending = true;
            }

            FrameStats.Set(FrameCounter.UiBorderBakePx, (int)Math.Min(int.MaxValue, _renderTargets.BorderBakeState.BakedPixels - bakedBefore));
            FrameStats.End(FramePhase.Composite);
#if MUOC_DEVTOOLS
            DevTools.TransitionTelemetry.Composed(_renderTargets, GraphicsHost.BackBufferWidth, GraphicsHost.BackBufferHeight);
            Game.Scenes.LightFrameLog.AfterComposite(_renderTargets, GraphicsHost.BackBufferWidth, GraphicsHost.BackBufferHeight);
            if (Scene is Game.Scenes.GameScene geomScene)
            {
                Game.Scenes.GeometryProbe.AfterComposite(this, _renderTargets, geomScene.Camera.Bounds, geomScene.Camera.Zoom);
            }
            if (DevTools.Diagnostics.Rendering.PresentMarker.On)
            {
                DevTools.Diagnostics.Rendering.PresentMarker.Draw(_uoSpriteBatch, (uint)PresentedFrameCount, Time.Ticks, (int)PresentMode,
                    _mailboxSweep ? _finishStep : Settings.GlobalSettings.PresentRateMultiple, _refreshLocked, _drewMotion);
            }
            Game.Scenes.FrameBurst.AfterComposite(_renderTargets, GraphicsHost.BackBufferWidth, GraphicsHost.BackBufferHeight);
#endif

            if (WorldShotPending)
            {
                if (GraphicsHost.WillRead())
                {
                    foreach ((string path, string note) in _worldShots)
                    {
                        if (!SaveWorldShot(path, note))
                        {
                            Log.Warn($"World shot not saved: {path}");
                        }
                    }

                    _worldShots.Clear();
                }
                else
                {
                    _changePending = true; // asked for too late in this frame: the next one, also when the client draws only on change
                }
            }

            if (_screenshotPath != null)
            {
                SaveScreenshot(_screenshotPath);
                _screenshotPath = null;
                _changePending = true; // the message, which this frame was drawn without
            }

            Profiler.ExitContext(Profiler.ProfilerContext.RENDER_FRAME);
            Profiler.EnterContext(Profiler.ProfilerContext.OUT_OF_CONTEXT);

            VisualDue.EndDraw();
            EndAssetFrame();

            FrameStats.End(FramePhase.Draw);
        }

        // This frame's Draw reads the back buffer, or a target after the composite.
        private bool ReadsPicture => _screenshotPath != null || WorldShotPending
#if MUOC_DEVTOOLS
            || DevTools.TransitionTelemetry.Enabled || Game.Scenes.LightFrameLog.Active || Game.Scenes.FrameBurst.Active || GfxRecorder.Records(Gfx)
#endif
            ;

        void IHostedGame.EndFrame()
        {
            long windowWait = GraphicsHost.WindowWait; // in the drawing, and part of the present
            // the frame build time (Draw to Present, without the present) for the debug overlay's possible frames/s
            CUOEnviroment.LastFrameBuildMs = (Stopwatch.GetTimestamp() - _drawStartTs - windowWait) * 1000.0 / Stopwatch.Frequency;
#if MUOC_DEVTOOLS
            GfxRecorder.EndFrame(Gfx);
            long presentStart = VsyncPresentCheck.On ? Stopwatch.GetTimestamp() - windowWait : 0;
#endif
            long drawn = PerformanceLog.On ? Stopwatch.GetTimestamp() : 0;

            if (DevBench.FrameStats)
            {
                FrameStats.BeforeEndDraw(windowWait, windowWait - _waitBeforeComposite);
                GraphicsHost.Present();
                FrameStats.Set(FrameCounter.GpuSubmits, GraphicsHost.FrameSubmits);
                FrameStats.Set(FrameCounter.GpuCopiedFrames, GraphicsHost.FrameCopied ? 1 : 0);
                FrameStats.AfterEndDraw();
            }
            else
            {
                GraphicsHost.Present();
            }

            PerformanceLog.Presented(drawn, windowWait, _gpuWorld?.World);

#if MUOC_DEVTOOLS
            DevTools.TransitionTelemetry.Presented(this, _renderTargets);
#endif
            GpuDeviceLost.TakeDeviceLoss(Gfx); // before a failed start is told: the loss can be its cause
            GpuDeviceLost.AfterPresent();
            EndPresentedChange();

            if (GraphicsHost.PresentFailed)
            {
                _changePending = true; // nobody has seen it: again, at the usual rate

                // what was drawn on the window itself is gone, so the kept UI and the baked border may still be those before it
                _uiCache.Invalidate();
                NoteUiChangedEverywhere();
            }

            if (_firstPictureWaits && FirstPictureReady && _renderTargets.WorldCover == null && GraphicsHost.FrameShown)
            {
                _firstPictureWaits = false;
            }

            _totalFrames++;
#if MUOC_DEVTOOLS
            PresentedFrameCount++;
            if (PresentCapCheck.On) PresentCapCheck.Present(Stopwatch.GetTimestamp());
            if (VsyncPresentCheck.On) VsyncPresentCheck.Present(presentStart, Stopwatch.GetTimestamp());
#endif

            if (LoopStats.On)
            {
                LoopStats.NotePresent();
            }

            if (_pingAfterPresent)
            {
                SendHeldPing();
            }
        }

        private float _screenScale = Settings.GlobalSettings.ScreenScale;
        public float ScreenScale {
            get => _screenScale;
            set {
                if (value != _screenScale) {
                    _screenScale = value;
                    UO.GameCursor?.CreateGraphic(DpiScale);
                }
            }
        }

        public float DpiScale
        {
            get => Window.DisplayScale * ScreenScale;
        }

        public int ScaleWithDpi(int value, float previousDpi = 1)
        {
            return (int)Math.Round((value / previousDpi) * DpiScale);
        }

        bool IHostedGame.BeginFrame()
        {
            // display change guard: also a redraw on a window-exposed event while the display set changes; never on a lost
            // device (a window-exposed redraw would draw too)
            return !_suppressedDraw && !GpuDeviceLost.Surviving && !_displaySettle.HoldsPresents && GraphicsHost.BeginFrame();
        }

        private void WindowOnClientSizeChanged()
        {
            Window.GetBackBufferSize(out int width, out int height);
            WindowOnClientSizeChanged(width, height);
        }

        // explicitSize: a size the client computed (the DPI rescale), clamped to the window's display; otherwise the window's own
        private void WindowOnClientSizeChanged(int width, int height, bool explicitSize = false)
        {
            // A display being removed or turned off can report a zero client size (seen with a display-scale change
            // while the monitor went away); FNA rejects a zero backbuffer, so keep the current one until a real size arrives.
            if (width <= 0 || height <= 0)
            {
                Log.Warn($"Ignoring window client size {width}x{height}");

                return;
            }

            if (!ApplyBackBufferSize(ref width, ref height, explicitSize, viaClientSize: true))
            {
                return;
            }

            SaveWindowClientBounds(width, height); // the size applied (clamped), not the one asked for

            WorldViewportGump viewport = UIManager.GetGump<WorldViewportGump>();

            if (viewport != null && ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.GameWindowFullSize)
            {
                viewport.ResizeGameWindow(DrawnSize(width, height));
                viewport.X = -5;
                viewport.Y = -5;
            }
        }

        private void SaveWindowClientBounds(int width, int height)
        {
            if (!IsWindowMaximized() && Window.AllowUserResizing)
            {
                if (ProfileManager.CurrentProfile != null)
                    ProfileManager.CurrentProfile.WindowClientBounds = new Point(width, height);
            }
        }

        private bool HandleSdlEvent(IntPtr userData, SDL_Event* sdlEvent)
        {
            if ((SDL_EventType)sdlEvent->type is >= SDL_EventType.SDL_EVENT_WINDOW_FIRST and <= SDL_EventType.SDL_EVENT_WINDOW_LAST && !Window.IsMine(sdlEvent->window.windowID))
            {
                return false;
            }

            // present-on-change: any window, input or device event may change the screen (not the poll sentinel or user events)
            if (sdlEvent->type >= 0x100 && sdlEvent->type < 0x7F00)
            {
                _changePending = true;
            }

            if (LoopStats.On)
            {
                LoopStats.NoteInputEvent(sdlEvent->type, sdlEvent->common.timestamp);
            }

            // a move can bring the window back to the scale it had, without a resize
            if ((SDL_EventType)sdlEvent->type is SDL_EventType.SDL_EVENT_WINDOW_RESIZED or SDL_EventType.SDL_EVENT_WINDOW_MOVED)
            {
                _windowMoved = true;
                NoteSettledSize(resized: sdlEvent->type == (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED);
            }

            if (DeviceLostRule.DropsEvent(GpuDeviceLost.Surviving, sdlEvent->type))
            {
                return false; // FNA would reset the back buffer or the device on the lost device
            }

            if (DisplayGuardEvent(sdlEvent, out bool keepEvent))
            {
                return keepEvent;
            }

            // SDL_SetEventFilter passes the events that are already queued through the filter, so a key or a click from while the
            // graphics started comes here before there is a scene. FNA still gets it.
            if (Scene == null && (SDL_EventType)sdlEvent->type is >= SDL_EventType.SDL_EVENT_KEY_DOWN and <= SDL_EventType.SDL_EVENT_MOUSE_WHEEL)
            {
                return true;
            }

            switch ((SDL_EventType)sdlEvent->type)
            {
                case SDL_EventType.SDL_EVENT_AUDIO_DEVICE_ADDED:
                    Log.Trace($"Audio device added: {sdlEvent->adevice.which}");

                    break;

                case SDL_EventType.SDL_EVENT_AUDIO_DEVICE_REMOVED:
                    Log.Trace($"Audio device removed: {sdlEvent->adevice.which}");

                    break;

                // FNA applies a resize only while the window has focus (and never for PIXEL_SIZE_CHANGED): a resize while
                // unfocused (a minimum-size change, the OS, a border change) left the back buffer on the old size, presented
                // stretched with the mouse unscaled. Update compares the two (SyncBackBufferToWindow).
                case SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                case SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                    _windowSizeDirty = true;

                    break;

                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_ENTER:
                    Mouse.MouseInWindow = true;
                    break;

                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                    Mouse.MouseInWindow = false;
                    break;

                case SDL_EventType.SDL_EVENT_KEY_DOWN:

                    Keyboard.OnKeyDown(sdlEvent->key);

                    _ignoreNextTextInput = false;

                    UIManager.KeyboardFocusControl?.InvokeKeyDown(
                        (SDL_Keycode)sdlEvent->key.key,
                        sdlEvent->key.mod
                    );

                    Scene.OnKeyDown(sdlEvent->key);

                    break;

                case SDL_EventType.SDL_EVENT_KEY_UP:

                    Keyboard.OnKeyUp(sdlEvent->key);
                    UIManager.KeyboardFocusControl?.InvokeKeyUp(
                        (SDL_Keycode)sdlEvent->key.key,
                        sdlEvent->key.mod
                    );
                    Scene.OnKeyUp(sdlEvent->key);

                    if ((SDL_Keycode)sdlEvent->key.key == SDL_Keycode.SDLK_PRINTSCREEN)
                    {
                        TakeScreenshot();
                    }

                    break;

                case SDL_EventType.SDL_EVENT_TEXT_INPUT:

                    if (_ignoreNextTextInput)
                    {
                        break;
                    }

                    // Fix for linux OS: https://github.com/andreakarasho/ClassicUO/pull/1263
                    // Fix 2: SDL owns this behaviour. Cheating is not a real solution.
                    /*if (!Utility.Platforms.PlatformHelper.IsWindows)
                    {
                        if (Keyboard.Alt || Keyboard.Ctrl)
                        {
                            break;
                        }
                    }*/

                    /* We get to do strlen ourselves! */
                    byte* ptr = sdlEvent->text.text;
                    while (*ptr != 0)
                    {
                        ptr++;
                    }

                    string s = System.Text.Encoding.UTF8.GetString(
                        sdlEvent->text.text,
                        (int)(ptr - sdlEvent->text.text)
                    );

                    if (!string.IsNullOrEmpty(s))
                    {
                        UIManager.KeyboardFocusControl?.InvokeTextInput(s);
                        Scene.OnTextInput(s);
                    }

                    break;

                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:

                    if (UO.GameCursor != null && !UO.GameCursor.AllowDrawSDLCursor)
                    {
                        UO.GameCursor.AllowDrawSDLCursor = true;
                        UO.GameCursor.Graphic = 0xFFFF;
                    }

                    Mouse.Update();

                    if (Mouse.IsDragging)
                    {
                        if (!Scene.OnMouseDragging())
                        {
                            UIManager.OnMouseDragging();
                        }
                    }

                    break;

                case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                    Mouse.Update();
                    bool isScrolledUp = sdlEvent->wheel.y > 0;

                    if (!Scene.OnMouseWheel(isScrolledUp))
                    {
                        UIManager.OnMouseWheel(isScrolledUp);
                    }

                    break;

                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                {
                    SDL_MouseButtonEvent mouse = sdlEvent->button;

                    // The values in MouseButtonType are chosen to exactly match the SDL values
                    MouseButtonType buttonType = (MouseButtonType)mouse.button;

                    uint lastClickTime = 0;

                    switch (buttonType)
                    {
                        case MouseButtonType.Left:
                            lastClickTime = Mouse.LastLeftButtonClickTime;

                            break;

                        case MouseButtonType.Middle:
                            lastClickTime = Mouse.LastMidButtonClickTime;

                            break;

                        case MouseButtonType.Right:
                            lastClickTime = Mouse.LastRightButtonClickTime;

                            break;

                        case MouseButtonType.XButton1:
                        case MouseButtonType.XButton2:
                            break;

                        default:
                            Log.Warn($"No mouse button handled: {mouse.button}");

                            break;
                    }

                    Mouse.ButtonPress(buttonType);
                    Mouse.Update();

                    uint ticks = Time.Ticks;

                    if (lastClickTime + Mouse.MOUSE_DELAY_DOUBLE_CLICK >= ticks)
                    {
                        lastClickTime = 0;

                        bool res =
                            Scene.OnMouseDoubleClick(buttonType)
                            || UIManager.OnMouseDoubleClick(buttonType);

                        if (!res)
                        {
                            if (!Scene.OnMouseDown(buttonType))
                            {
                                UIManager.OnMouseButtonDown(buttonType);
                            }
                        }
                        else
                        {
                            lastClickTime = 0xFFFF_FFFF;
                        }
                    }
                    else
                    {
                        if (!Scene.OnMouseDown(buttonType))
                        {
                            UIManager.OnMouseButtonDown(buttonType);
                        }

                        lastClickTime = Mouse.CancelDoubleClick ? 0 : ticks;
                    }

                    switch (buttonType)
                    {
                        case MouseButtonType.Left:
                            Mouse.LastLeftButtonClickTime = lastClickTime;

                            break;

                        case MouseButtonType.Middle:
                            Mouse.LastMidButtonClickTime = lastClickTime;

                            break;

                        case MouseButtonType.Right:
                            Mouse.LastRightButtonClickTime = lastClickTime;

                            break;
                    }

                    break;
                }

                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                {
                    SDL_MouseButtonEvent mouse = sdlEvent->button;

                    // The values in MouseButtonType are chosen to exactly match the SDL values
                    MouseButtonType buttonType = (MouseButtonType)mouse.button;

                    uint lastClickTime = 0;

                    switch (buttonType)
                    {
                        case MouseButtonType.Left:
                            lastClickTime = Mouse.LastLeftButtonClickTime;

                            break;

                        case MouseButtonType.Middle:
                            lastClickTime = Mouse.LastMidButtonClickTime;

                            break;

                        case MouseButtonType.Right:
                            lastClickTime = Mouse.LastRightButtonClickTime;

                            break;

                        default:
                            Log.Warn($"No mouse button handled: {mouse.button}");

                            break;
                    }

                    if (lastClickTime != 0xFFFF_FFFF)
                    {
                        if (
                            !Scene.OnMouseUp(buttonType)
                            || UIManager.LastControlMouseDown(buttonType) != null
                        )
                        {
                            UIManager.OnMouseButtonUp(buttonType);
                        }
                    }

                    Mouse.ButtonRelease(buttonType);
                    Mouse.Update();

                    break;
                }
                case SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                case SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED:
                    // In Update, not from the event: Windows may still have SDL to tell, which then resizes the window too.
                    // Outside pass-through only a scale event without a change comes here.
                    if (_displaySettle.PassThrough)
                    {
                        DeferDisplayScaleChange();
                        _displayApplyDue = true;
                    }

                    break;
            }

            return true;
        }

        // the effective DPI scale may have changed (the window display or its scale changed); the display change guard runs it at
        // the settle instead of from the event (in pass-through in Update too), on the client size from before the change.
        // The size is in window units (points), which do not change with the pixel density.
        private void ApplyDisplayScaleChange(int clientWidth, int clientHeight)
        {
            // when starting scaled, SDL will raise the scale changed event before the window has properly loaded and the previous scale set
            if (_displayScale != 0 && _displayScale != DpiScale)
            {
                // The scale is the pixel density (1 with FNA's window) times the scale of the content. Only the second changes
                // the size in points; the pixels of the back buffer follow from both.
                float density = Window.PixelDensity, scale = DpiScale;
                float content = scale / density, previousContent = _displayScale / _displayDensity;

                // Relative, and wide: the density is measured from whole pixels (a fraction of one off the display's own), and
                // the screen scale multiplies what that leaves. A real change of the content is some percent.
                if (density != _displayDensity && Math.Abs(content / previousContent - 1) < 0.005f)
                {
                    WindowOnClientSizeChanged(); // the window keeps its size
                    (_displayScale, _displayDensity) = (scale, density);
                    RefreshGeometry();

                    return;
                }

                // The effective DPI scale has changed. SDL handles the window content automatically
                // but we need to make sure to resize the window properly
                // This is especially important when the window size is restricted, for example
                // in the LoginScene
                int width = (int)Math.Round(clientWidth / previousContent * content * density);
                int height = (int)Math.Round(clientHeight / previousContent * content * density);

                // a borderless window that filled its display still does; what scales is the window it was before
                if (((SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle) & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) != 0)
                {
                    Rectangle now = Window.ClientBounds; // filled only now: it went borderless on to the next display

                    if (SDL_GetDisplayBounds(SDL_GetDisplayForWindow(Window.Handle), out SDL_Rect display)
                        && ((clientWidth, clientHeight) == (display.w, display.h) || (now.Width, now.Height) == (display.w, display.h)))
                    {
                        (width, height) = ((int)Math.Round(display.w * density), (int)Math.Round(display.h * density));
                    }

                    if (_windowedBeforeBorderless is { } windowed)
                    {
                        _windowedRescaled = true;
                        _windowedBeforeBorderless = new Rectangle(windowed.X, windowed.Y,
                            (int)Math.Round(windowed.Width / previousContent * content), (int)Math.Round(windowed.Height / previousContent * content));
                    }
                }

                WindowSizing.Rescale(Window.Handle, previousContent, content, () => WindowOnClientSizeChanged(width, height, explicitSize: true));

                (_displayScale, _displayDensity) = (DpiScale, density);
                RefreshGeometry();
            }
        }

        void IHostedGame.Exiting()
        {
#if MUOC_DEVTOOLS
            if (Diagnostics.On) Diagnostics.Stop();
#endif
            PerformanceLog.Stop(_gpuWorld?.World);
            // a loss since the last question, before the scene releases anything
            GraphicsHost?.CheckNow();
            GpuDeviceLost.TakeDeviceLoss(Gfx);

            if (GpuDeviceLost.Surviving)
            {
                try
                {
                    Scene?.Dispose(); // logout; a throw here must not skip ExitAfterSurvive below
                }
                catch (Exception ex)
                {
                    Log.Error($"Scene dispose after the GPU device was lost failed: {ex}");
                }
            }
            else
            {
                Scene?.Dispose();
            }

            Log.Info($"[pack] decodes: {Uo.Pack.PackDecodeCounts.Summary()}");

            Volatile.Write(ref NetClient.SendQueuedWake, null); // a captured wake after this is a no-op (Wake checks disposal)
            _waiter?.Dispose();

            if (DeviceLostRule.SkipsGpuTeardown(GpuDeviceLost.Surviving))
            {
                // a lost GPU device: the scene logged out above; save the settings and exit before Unload and the
                // device dispose, which may wait on the lost device
                GpuDeviceLost.ExitAfterSurvive();
            }
        }

        private readonly DeviceRecreateRule _recreateRule = new(static () => Stopwatch.GetElapsedTime(0));
        private const int FirstPictureMs = 5000;
        private bool _firstPictureWaits; // of a new device
        private long _firstPictureUntil; // from then on what there is
        private bool _worldStartWaits; // the device was lost while the first GPU world was made

        // device_recreate: a new device after a loss, if one is due now. It is the same for a driver reset and for one refused submit.
        private bool RecreateDevice()
        {
            if (!Settings.GlobalSettings.DeviceRecreate || !GraphicsHost.CanRecreate)
            {
                return false;
            }

            if (_recreateRule.NoteLoss())
            {
                if (GraphicsHost.MemoryHeld is > 0 and var held)
                {
                    Log.Warn($"[device-lost] the lost device keeps at least {held >> 20} MiB until the client ends");
                }

                _gpuWorld?.Dispose(); // calls nothing of the lost device
                _screenshotPath = null; // it would be of a frame after the recovery
                _worldShots.Clear();

                foreach (Gump gump in UIManager.Gumps)
                {
                    (gump as WorldMapGump)?.LetGoOfPictures();
                }
            }

            if (_host.IsClosing || !_recreateRule.Due)
            {
                return false;
            }

            bool made = Try(_recreateRule.TakesOtherDriver) || GraphicsHost.HasOtherDriver && _recreateRule.MayMake && Try(true);
            _recreateRule.Tried(made);

            if (!made)
            {
                return false;
            }

            GpuDeviceLost.OnDeviceRecreated();
            _surviveTitle = null;
            SetWindowTitle(_windowTitle);
            ChooseTextureFormats();
            _windowSizeDirty = true; // the back buffer has the size of before the loss
            _changePending = true;
            (_firstPictureWaits, _firstPictureUntil) = (true, ArtClockMs + FirstPictureMs);

            return true;

            bool Try(bool otherDriver)
            {
                if (_host.RecreateGraphics(otherDriver, _recreateRule.DeviceMade, next => TooSmall(next) ?? (_gpuWorld == null ? null : MakeWorldAgain(next)), out string reason))
                {
                    return true;
                }

                Log.Error($"[device-lost] no new device with {GraphicsHost.DriverName}: {reason}");
                _gpuWorld?.Dispose(); // one that was made before the device was refused

                return false;
            }
        }

        internal bool FirstPictureAwaited => _firstPictureWaits && ArtClockMs < _firstPictureUntil;
        private bool FirstPictureReady => Scene is not GameScene || UO.World is not { InGame: true } || _renderTargets.HasCompleteWorld;

        // Before the composite. True: this frame is to be black. A complete world is shown at once and without its fade, or the frame
        // that counts as the first picture could be a black one. After the deadline the world that was drawn is shown, whatever holds
        // it back, until a complete one was; without one its place stays black.
        private bool HoldFirstPicture()
        {
            if (_renderTargets.WorldCover != null) return false;

            if (!FirstPictureReady && FirstPictureAwaited)
            {
                return true;
            }

            if (Scene is not GameScene scene || UO.World is not { InGame: true })
            {
                return false;
            }

            if (_renderTargets.WorldDrawn)
            {
                scene.Settle.EndFade();
                _renderTargets.WorldLoading = false;
                _renderTargets.WorldFade = 1f;
            }
            else
            {
                _renderTargets.WorldLoading = true;
            }

            return false;
        }

        // The GPU world on the device of next. Where the start of the world still waits, a failure of its own means what it does at the start.
        private string MakeWorldAgain(GfxHost next)
        {
            string error = _gpuWorld.MakeAgain(next);

            if (!_worldStartWaits || next.Gfx.IsLost)
            {
                return error;
            }

            _worldStartWaits = false;

            if (error != null)
            {
                _gpuWorld.Dispose();
                _gpuWorld = null;
                RendererStartup.AfterDevice(next, () => error);
            }

            return null;
        }

        // A lost GPU device, once per Update: the window title tells the user (nothing else can be shown)
        private void SurviveUpdate()
        {
            _screenshotPath = null; // one that was waiting at the loss would be of a frame after a recovery

            DeviceRetry retry = !Settings.GlobalSettings.DeviceRecreate || GraphicsHost is not { CanRecreate: true } ? DeviceRetry.None
                : _recreateRule.GivenUp ? DeviceRetry.GivenUp : DeviceRetry.Later;
            string title = GpuDeviceLost.SurviveUpdate(NetClient.Socket?.IsConnected ?? false, retry);

            if (title != null)
            {
                bool first = _surviveTitle == null;
                _surviveTitle = title;

                if (Window != null)
                {
                    Window.Title = title;

                    if (first)
                    {
                        // a taskbar flash; SDL has no non-blocking notification, and a message box would block the loop
                        SDL_FlashWindow(Window.Handle, SDL_FlashOperation.SDL_FLASH_UNTIL_FOCUSED);
                    }
                }
            }
        }

        // The saves of Exiting and Unload, without the GPU teardown (see GpuDeviceLost)
        internal void SaveOnDeviceLost()
        {
            try
            {
                Scene?.Dispose(); // GameScene: profile, macros, info bars, disconnect
            }
            catch (Exception ex)
            {
                Log.Error($"Scene dispose after the GPU device was lost failed: {ex}");
            }

            SaveSettingsOnDeviceLost();
        }

        // Unload's saves (window position, settings), without its texture disposal
        internal void SaveSettingsOnDeviceLost()
        {
            SDL_GetWindowBordersSize(Window.Handle, out int top, out int left, out _, out _);

            Settings.GlobalSettings.WindowPosition = new Point(
                Math.Max(0, Window.ClientBounds.X - left),
                Math.Max(0, Window.ClientBounds.Y - top)
            );

            Audio?.StopMusic();
            Settings.GlobalSettings.Save();
        }

        // DevBench: the world render target of the next drawn frame, without UI, as a PNG. During a Draw it is that frame, if it
        // can still be read. All that wait get the same frame.
        /// <param name="note">Logged when the file is there.</param>
        internal void RequestWorldShot(string path, string note = null)
        {
            _worldShots.Add((path, note));
            GraphicsHost.WillRead();
        }

        internal bool WorldShotPending => _worldShots.Count != 0;

        private bool SaveWorldShot(string path, string note)
        {
            var rt = _renderTargets.WorldRenderTarget;

            if (rt == null || rt.IsDisposed)
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));

            if (!Images.SaveTarget(Gfx, path, rt))
            {
                return false;
            }

            var lights = _renderTargets.LightLayer;
            string lightPath = Path.ChangeExtension(path, null) + "_lights.png";

            if (lights != null && !lights.IsDisposed)
            {
                Images.SaveTarget(Gfx, lightPath, lights);
            }
            else
            {
                try
                {
                    File.Delete(lightPath); // of an earlier shot with this name
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"old light picture not removed: {ex.Message}");
                }

                Log.Info("World render target has no light layer");
            }

            var ui = _renderTargets.UiRenderTarget;

            if (ui != null && !ui.IsDisposed)
            {
                Images.SaveTarget(Gfx, Path.ChangeExtension(path, null) + "_ui.png", ui);
            }

            // the composited frame (world, overhead text, UI, cursor tooltip), before Present
            GraphicsHost.SaveBackBuffer(Path.ChangeExtension(path, null) + "_screen.png");

            if (!Gfx.IsLost)
            {
                Log.Info($"World render target saved: {path}");

                if (note != null)
                {
                    Log.Info(note);
                }
            }

            return true;
        }

        /// <summary>A screenshot was asked for and the next Draw saves it.</summary>
        internal bool ScreenshotPending => _screenshotPath != null;

        /// <summary>Saves the picture now, or in the next Draw before Present where the host does not keep it after that.</summary>
        internal void TakeScreenshot()
        {
            if (GpuDeviceLost.Surviving)
            {
                Log.Warn("Screenshot skipped: the GPU device is lost"); // reading the back buffer waits on the lost device

                return;
            }

            string screenshotsFolder = FileSystemHelper.CreateFolderIfNotExists(
                CUOEnviroment.ExecutablePath,
                "Data",
                "Client",
                "Screenshots"
            );

            string path = Path.Combine(
                screenshotsFolder,
                $"screenshot_{DateTime.Now:yyyy-MM-dd_hh-mm-ss-fff}_{Environment.ProcessId}.png"
            );

            if (GraphicsHost.KeepsBackBuffer)
            {
                SaveScreenshot(path);
            }
            else
            {
                _screenshotPath = path;
                _changePending = true; // also when the client draws only on change
            }
        }

        private void SaveScreenshot(string path)
        {
            bool saved = GraphicsHost.SaveBackBuffer(path);

            if (Gfx.IsLost)
            {
                Log.Warn("Screenshot skipped: the GPU device is lost");

                return;
            }

            if (!saved)
            {
                Log.Warn("Screenshot skipped: the back buffer could not be read");

                return;
            }

            string message = string.Format(ResGeneral.ScreenshotStoredIn0, path);

            if (
                ProfileManager.CurrentProfile == null
                || ProfileManager.CurrentProfile.HideScreenshotStoredInMessage
            )
            {
                Log.Info(message);
            }
            else
            {
                GameActions.Print(UO.World, message, 0x44, MessageType.System);
            }
        }
    }
}
