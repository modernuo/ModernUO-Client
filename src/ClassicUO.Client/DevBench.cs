// DevBench (scripted runs, CUO_FRAMESTATS, runtime renderer switching) is dev tooling; without
// CUO_DEVTOOLS only the stub at the end of this file is compiled.
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;

namespace ClassicUO
{
    // Opt-in measurement script, driven by environment variables:
    //   CUO_BENCH_GO="x y"  once in game, [go there, zoom 1, then measure
    //   CUO_FRAMESTATS=1    force inactive throttling off, log per-phase timings every 5 s (FrameStats); the FPS cap is the session's (-fps 0 uncaps)
    //   CUO_BENCH_PLAN="name:x y:zoom;name:travel;name:walk;name:bodies;name:ltravel;name:glide;say:text;vsync:on|off"  measure each entry for CUO_BENCH_WINDOWS (default 3) windows, then quit
    //     bodies: swap the player to a new body every 50 ms; equip: the player's first equipped item takes a new wearable
    //     look every 500 ms (local; pop-in counters [popin], CUO_POPIN_SHOTS=dir[|pairs]); ltravel: client-only teleports between towns every 2 s;
    //     glide: client-only travel east from Britain at 25 tiles/s (ltravel/glide need no staff account)
    //     lswalk: [go 5156 2150, then walk the large-scale scene's lane (5141..5171, y 2150) end to end (tools/large-scale)
    //     bwalk: [go 1495 1528, then walk to 1495 1542 and back (a region edge, two chunk edges, a z 40 -> 30 slope),
    //     logging each leg's end position against the map's land z and the server's walk denials
    //   CUO_BENCH_NOSHOT=1  no screenshot when a plan entry starts measuring (keeps the PNG encode out of hitch counts)
    //   CUO_BENCH_BODIES_WRAP=1  the bodies mode starts over after the last body instead of stopping
    //   CUO_BENCH_SIZE=1920x1080  resize the window client area to this many pixels with the game viewport filling it
    //   CUO_BENCH_EXIT=1    walk a few steps, take screenshots and quit when done
    //   CUO_BENCH_SPOTS="x y;x y"  screenshot each spot at zoom 1 and full light, then quit
    //   CUO_BENCH_UI=1      at Britain: paperdoll, backpack, minimap, picking, multi preview, night lights, world map
    //   CUO_BENCH_PICK=1    at Britain: hover and click a static, land, an item and a mobile, under the legacy then the GPU world renderer
    //   CUO_BENCH_SHOTS=dir plan entries also save the world render target as dir/<entry>_<renderer>.png
    //   plan entries world:gpu|legacy switch the world renderer at runtime
    //   plan entries effect:x y z:graphic[:blend] and moving:x y z:x y z:graphic[:blend] spawn client-side effects; shot:name saves a world shot now; season:winter changes the season locally
    //   itemhue:hex,hex,... sets the hues of the nearest ground items, ghost:on|off swaps the player body (local-only render checks)
    //   chair:hex puts a client-side chair item under the player (chair:off removes it); water:on|off sets AnimatedWaterEffect
    //   outrange:on|off sets NoColorObjectsOutOfRange; range:N sets the client view range locally (as the server's 0xC8)
    //   plan entry ecsdump:<hex serial>|player|nearest logs that serial's ECS entity (components, equipment slots, inputs, animation state) next to the legacy object's values ([ecsdump], E3)
    //   CUO_BENCH_TOPMOST=1 keep the window on top while benching (occluded windows are throttled)
    //   plan entries set:<settings.json key>=<value> write a live switch for the session (never saved; EcsSessionDriver.ExecuteSetting); set:quality=low|medium|high applies a Graphics quality preset (GraphicsTiers)
    //   plan entries size:WxH|max change the CUO_BENCH_SIZE client area mid-plan (max = maximised window)
    //   plan entry gumps opens the paperdoll, backpack, journal and status bar (the UI allocation/parity scene); shots also save the UI render target
    //   plan mode gumpopen (name:gumpopen) opens large windows one by one, cold, and logs their gump decode cost ([bench-gumpopen]), then
    //   the gump picker check ([bench-gumppick]); CUO_BENCH_GUMPOPEN sets the list. eqhue:hex,... hues the player's equipped items locally
    //   CUO_UI_CACHE_CHECK=1|N compares the UI render cache's target (B8) with a replay of the recordings every N frames (default 30)
    //   plan entry minimap opens the minimap gump
    //   plan entry healthbars opens health bars for the player and the three nearest mobiles at the right edge
    //   plan entries prepdetail:on|off switch FrameStats' world prepare detail buckets (CUO_FRAMESTATS_PREP=1 starts with them on)
    //   plan entries skipmin:on|off switch skip_draw_when_minimized, minimized:on|off simulate a minimized window (no OS call); FrameStats frames stop while it is on
    //   plan entries gpuskip:, itemcache:, itemmixed:, fxserve:, w5:, textskip: and uicache: switched settings whose off paths are deleted; they are skipped
    //   plan entry effects:N:graphic[:blend[:radius[:z[:f|m|l]]]] spawns N client-side effects (fixed endless, moving, lightning) round the player, effects:0 removes every effect; name:lsreinit is reinit in the large-scale scene
    //   pickscan:CxR:pick_records hovers a C x R grid of the game view and compares picking from the T7b extract's records
    //   (SpritePickTable) off and on (both renderers); pickscan:CxR without it (the baked-object skipping off and on) is skipped;
    //   cot:on|off switches the circle of transparency; cot:on:full|gradient[:radius] also sets its type and radius
    //   altlights:on|off switches the alternative lights option; lightframes:N logs N consecutive frames of the light pass
    //   and reads back the light target and the composited world ([light-frames], LightFrameLog; never measure with it);
    //   CUO_LIGHT_FRAMES=N does the same for the first N frames of every measured scene (walk, travel, ...)
    //   name:reinit drops the GPU world pass every 2 s (recreated next frame, as on a facet change); name:reinitrt also drops
    //   the world render target (as at login). Each plan entry logs the world settle counters (WorldSettleGate) when it ends.
    //   CUO_WORLD_HOLD=0    never hold the last world frame after a discontinuity (observe only: the before/after baseline)
    //   CUO_WORLD_HOLD_TIMEOUT=ms  the hold's timeout (default 1500)
    //   CUO_BENCH_TPSHOTS=dir[|frames]  ltravel/reinit/reinitrt: save the world target (and lights, UI) of each of the first
    //   frames (default 8) after every teleport or recreation as dir/tpNN_fMM.png (what each frame shows: held or new)
    internal static class DevBench
    {
        public static readonly bool FrameStats = Diagnostics.On || Environment.GetEnvironmentVariable("CUO_FRAMESTATS") == "1";
        private static readonly string _go = Environment.GetEnvironmentVariable("CUO_BENCH_GO");
        private static readonly bool _exit = Environment.GetEnvironmentVariable("CUO_BENCH_EXIT") == "1";
        private static readonly string[] _spots = Environment.GetEnvironmentVariable("CUO_BENCH_SPOTS")?.Split(';', StringSplitOptions.RemoveEmptyEntries);
        private static readonly bool _ui = Environment.GetEnvironmentVariable("CUO_BENCH_UI") == "1";
        private static readonly string[] _plan = Environment.GetEnvironmentVariable("CUO_BENCH_PLAN")?.Split(';', StringSplitOptions.RemoveEmptyEntries);
        private static string _size = Environment.GetEnvironmentVariable("CUO_BENCH_SIZE");
        private static readonly bool _pick = Environment.GetEnvironmentVariable("CUO_BENCH_PICK") == "1";
        private static readonly string _shots = Environment.GetEnvironmentVariable("CUO_BENCH_SHOTS");
        // the screenshot taken as a plan entry starts lands in its first measurement window (a PNG encode on the main thread)
        private static readonly bool _noShot = Environment.GetEnvironmentVariable("CUO_BENCH_NOSHOT") == "1";
        private static readonly bool _bodiesWrap = Environment.GetEnvironmentVariable("CUO_BENCH_BODIES_WRAP") == "1";
        private static readonly int _planWindows = int.TryParse(Environment.GetEnvironmentVariable("CUO_BENCH_WINDOWS"), out int w) ? w : 3;
        private static readonly (int X, int Y)[] _travel =
        {
            (1823, 2821), (2899, 676), (2498, 392), (542, 985), (596, 2138), (4442, 1172), (1495, 1629)
        };
        private static int _planIndex, _travelIndex, _windowsAtStart;
        private static bool _lightFramesStarted;
        // CUO_LIGHT_FRAMES=N: every measured plan scene logs its first N frames' light pass (LightFrameLog)
        private static readonly int _lightFramesScene = int.TryParse(Environment.GetEnvironmentVariable("CUO_LIGHT_FRAMES"), out int lf) ? lf : 0;
        private static ushort _ghostRestore, _bodyRestore;
        private static int _bodyNext, _bodiesShown, _glideX, _bwalkLegs, _bwalkDenies = -1;
        private static int _equipNext, _equipShown;

        // equipsrv: hats (Layer.Helmet) worn and taken off through the server (pick up 0x07, equip 0x13, drop 0x08 into the
        // backpack; the server answers 0x2E): the candidates in the backpack, the hat worn at the start (restored at the end)
        private static readonly string[] _esSeedTypes = { "WizardsHat", "TricorneHat", "JesterHat", "FeatheredHat" };
        private static readonly uint[] _esCands = new uint[8];
        private static int _esState, _esCandCount, _esIndex, _esSwaps, _esConfirmed, _esSeeded, _esCollects, _esHeldFrames;
        private static uint _esOriginal, _esTarget, _esHeld;
        private static long _esRestoreCap;
        // the equip mode's wearables (chest armour, robes, cloaks, shirts, legs, boots, helms): distinct equipment animations
        private static readonly ushort[] _equipGraphics =
        {
            0x1415, 0x13BF, 0x13CC, 0x13DB, 0x13EC, 0x144F, 0x1F03, 0x1515, 0x1F7B, 0x1EFD, 0x1F9F, 0x1541,
            0x153B, 0x1F01, 0x1516, 0x1537, 0x152E, 0x1539, 0x1711, 0x170B, 0x1412, 0x1408, 0x140A, 0x13BB
        };

        // cumulative world settle counters (WorldSettleGate): unsettled frames presented, frames held, hold durations
        private static void LogSettle(Game.Scenes.GameScene gs, string where)
        {
            if (gs != null)
            {
                Log.Info($"[settle] {where}: hold {(gs.Settle.HoldEnabled ? "on" : "off")}; {gs.Settle.Stats}");
                Log.Info($"[popin] {where}: {Game.Scenes.PopInStats.Summary()}");
                var gw = Client.Game.GetGpuWorld()?.World;
                Log.Info($"[popin-ring] {where}: chunk_ring_prefetch {(Game.Map.Map.RingPrefetch ? "on" : "off")}; client chunks requested {Client.Game.UO.World?.Map?.RingRequested ?? 0}, Gpu pages prefetched {gw?.RingPrefetched ?? 0} (queued ahead {gw?.Pages.PrefetchQueued ?? 0}), page uploads {gw?.Pages.TotalUploads ?? 0}, evictions {gw?.Pages.Evictions ?? 0}, layers {gw?.Pages.Layers ?? 0}");
                var db = Renderer.DecodeBudget.Shared;
                Log.Info($"[decode-budget] {where}: peak in flight since the last line {db.TakeLogPeak() >> 10} KiB (all-time {db.PeakBytes >> 10}), cap {db.CapBytes >> 10} KiB, waiting {db.Waiting}");
            }

            CheckerStep(where);
        }

        // gpu-popin: the asset/look checkers summarise per plan step, from the step's teleport to its end (arrivals land in the
        // settle before "measuring"), so the off and on arms compare scene by scene; null starts a window
        private static void CheckerStep(string where)
        {
            if (ClassicUO.Loop.AssetWakeCheck.On)
            {
                ClassicUO.Loop.AssetWakeCheck.Step(where);
            }

            if (LookPrefetch.Check)
            {
                LookPrefetchCheck.Step(where);
            }
        }

        // what the 0x20 player update does for a teleport, without the server: chunks, regions and art load as on a real teleport
        private static void LocalTeleport(World world, Game.Scenes.GameScene gs, int x, int y)
        {
            // a real teleport gets z from the server; here it comes from the map. While the destination region is still
            // being decoded (Map prefetch) the player keeps its z and FixTeleportZ corrects it once the region is in, so
            // the bench does not wait for a decode that a real teleport would not wait for
            _fixZ = null;

            if (!Client.Game.UO.FileManager.Maps.TryGetLandZ(world.Map.Index, x, y, out sbyte z))
            {
                world.Map.Prefetch(x, y);
                z = world.Player.Z;
                _fixZ = (x, y);
            }
            world.RangeSize.X = x;
            world.RangeSize.Y = y;
            world.Player.Walker.DenyWalk(0xFF, -1, -1, -1);

            if (gs != null)
            {
                gs.UpdateDrawPosition = true;
            }

            // a dev-only direct write: FunnelCheck exempts it by scope, not by caller name (NativeAOT has no frame names)
            using (FunnelCheck.DevWrite())
            {
                world.Player.SetInWorldTile((ushort)x, (ushort)y, z == -125 ? (sbyte)0 : z);
            }
        }

        private static (int X, int Y)? _fixZ;

        // LocalTeleport's z, once the destination region is decoded (while the player is still there)
        private static void FixTeleportZ(World world)
        {
            if (_fixZ is not { } t)
            {
                return;
            }

            if (world.Player.X != t.X || world.Player.Y != t.Y)
            {
                _fixZ = null;
            }
            else if (Client.Game.UO.FileManager.Maps.TryGetLandZ(world.Map.Index, t.X, t.Y, out sbyte z))
            {
                _fixZ = null;
                using (FunnelCheck.DevWrite())
                {
                    world.Player.SetInWorldTile((ushort)t.X, (ushort)t.Y, z == -125 ? (sbyte)0 : z);
                }
            }
        }

        private static long _travelAt;
        private static readonly string _tpShots = Environment.GetEnvironmentVariable("CUO_BENCH_TPSHOTS");
        private static int _tpShotLeft, _tpShotIndex, _tpShotFrame;

        private static void StartTeleportShots()
        {
            if (!string.IsNullOrEmpty(_tpShots))
            {
                string[] parts = _tpShots.Split('|');
                _tpShotLeft = parts.Length > 1 && int.TryParse(parts[1], out int k) ? k : 8;
                _tpShotIndex++;
                _tpShotFrame = 0;
            }
        }

        private static void TeleportShot(GameController game)
        {
            if (_tpShotLeft > 0)
            {
                _tpShotLeft--;
                game.RequestWorldShot(System.IO.Path.Combine(_tpShots.Split('|')[0], $"tp{_tpShotIndex:00}_f{_tpShotFrame++:00}.png"));
            }
        }
        private static bool _walkBack;
        private static int _planFrames;
        private static bool _gumpsOpened;
        private static bool _textsOpened, _textHover;
        // the "texts" tooltip hover ends here (Stopwatch ticks): one second after the next shot, or 10 s after it began
        private static long _textHoverUntil;

        // the nearest mobile (other than the player) or item the server sent properties for, closest first
        private static Game.GameObjects.GameObject NearestWithProperties(World world, int skip = 0)
        {
            var list = new System.Collections.Generic.List<Game.GameObjects.Entity>();

            foreach (var m in world.Mobiles.Values)
            {
                if (m != world.Player && world.OPL.Contains(m.Serial))
                {
                    list.Add(m);
                }
            }

            if (list.Count <= skip)
            {
                foreach (var it in world.Items.Values)
                {
                    if (it.OnGround && world.OPL.Contains(it.Serial))
                    {
                        list.Add(it);
                    }
                }
            }

            list.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            return list.Count > skip ? list[skip] : null;
        }
        private static long _appliesAtStart;
        private static ulong _presentsAtStart;
        private static string _planMode;
        private static long _planStart;
        private static int _spot;
        private static Microsoft.Xna.Framework.Point? _mouse;
        private static string _pickWhat;
        private static Game.GameObjects.GameObject _pickObject;
        private static PickKey _pickObjectKey;
        private static Microsoft.Xna.Framework.Point? _pickTarget;

        // flip:N[:frames[:walk]] state: world renderer toggles left, frames between toggles, walking while flipping
        private static int _flipLeft, _flipEvery, _flipFrame, _flipTotal;
        private static bool _flipWalk;

        private const int WINDOWS = 6;
        private static int _step;
        private static long _stepAt;

        // CUO_BENCH_RELOG=cycles:dwellSeconds  log in, stay dwellSeconds in game, log out to the login scene (autologin logs in
        // again), cycles times; logs [relog] lines (private bytes, collections, pool sizes) at each in-game moment and quits
        private static readonly int[] _relog = ParseRelog(Environment.GetEnvironmentVariable("CUO_BENCH_RELOG"));
        private static int _relogDone;
        private static long _relogInGameAt;

        private static int[] ParseRelog(string s)
        {
            string[] p = s?.Split(':');

            return p != null && p.Length == 2 && int.TryParse(p[0], out int c) && int.TryParse(p[1], out int d) ? new[] { c, d } : null;
        }

        private static void RelogLine(string what)
        {
            var w = Client.Game.UO.World;
            double pause = GC.GetTotalPauseDuration().TotalMilliseconds;
            Log.Info(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[relog] {0}: login {1}, private {2:0.0} MB, heap {3:0.0} MB, collections gen0 {4} gen1 {5} gen2 {6}, pause {7:0.0} ms, chunk pool {8}, lands pooled {9}, statics pooled {10}",
                what, _relogDone + 1, Process.GetCurrentProcess().PrivateMemorySize64 / 1048576.0, GC.GetGCMemoryInfo(GCKind.Any).HeapSizeBytes / 1048576.0,
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), pause,
                w.ChunkPool.Count, w.MapRecycler.PooledLands, w.MapRecycler.PooledStatics));
        }

        private static void UpdateRelog(GameController game, long now)
        {
            var w = game.UO.World;

            if (!w.InGame || !(game.Scene is Game.Scenes.GameScene))
            {
                _relogInGameAt = 0;

                return;
            }

            if (_relogInGameAt == 0)
            {
                _relogInGameAt = now;
                RelogLine("in game");

                return;
            }

            if ((now - _relogInGameAt) / (double)Stopwatch.Frequency < _relog[1])
            {
                return;
            }

            RelogLine("end of dwell");
            _relogDone++;

            if (_relogDone >= _relog[0])
            {
                Log.Info("[relog] done");
                game.Exit();

                return;
            }

            // what GameScene.RequestQuitGame does without the server's logout packet, then the login scene logs in again
            _relogInGameAt = 0;
            Network.NetClient.Socket.Disconnect();
            CUOEnviroment.SkipLoginScreen = true;
            game.SetScene(new Game.Scenes.LoginScene(w));
        }

        public static bool Enabled => (FrameStats && !Diagnostics.On) || _go != null || _spots != null || _ui || _plan != null || _pick || _relog != null;

        // a bench run, not just CUO_FRAMESTATS during normal play
        private static bool Automated => _go != null || _spots != null || _ui || _plan != null || _pick || _relog != null;

        /// <summary>
        /// GameController.Update, every frame (dev builds; a release build has no automation, so it survives): an automated run
        /// ends on a lost device with GpuDeviceLost.ExitCode (DeviceLostRule.EndsAutomatedRun), without a message box.
        /// </summary>
        [Conditional("CUO_DEVTOOLS")]
        public static void EndAutomatedRunOnDeviceLost()
        {
            if (!GpuDeviceLost.Surviving)
            {
                return;
            }

            string line = DeviceLostRule.EndsAutomatedRun(true, Automated, FocusRule.DriverSession, Network.Harness.NetReplay.Active) switch
            {
                AutomatedRunEnd.Bench => $"[bench] GPU device lost (survive): the bench run ends with exit code 0x{GpuDeviceLost.ExitCode:X} instead of measuring frames that draw nothing.",
                AutomatedRunEnd.SessionDriver => $"[driver] GPU device lost (survive): the scripted session ends with exit code 0x{GpuDeviceLost.ExitCode:X} instead of running on frames that draw nothing.",
                AutomatedRunEnd.NetReplay => $"[replay] GPU device lost (survive): the net replay ends with exit code 0x{GpuDeviceLost.ExitCode:X}.",
                _ => null
            };

            if (line == null)
            {
                return;
            }

            Log.Error(line);
            CUOEnviroment.NoMessageBox = true;
            GpuDeviceLost.Shutdown();
        }

        // what a step does after its screenshot, when the screenshot is saved by the next draw (GfxHost.KeepsBackBuffer)
        private static System.Action _afterShot;

        private static void Shoot(GameController game, System.Action then)
        {
            game.TakeScreenshot();

            if (game.ScreenshotPending)
            {
                _afterShot = then; // it would change the picture that is still to be saved
            }
            else
            {
                then();
            }
        }

        public static void Update(GameController game)
        {
            if (game.ScreenshotPending)
            {
                return;
            }

            if (_afterShot is { } afterShot)
            {
                _afterShot = null;
                afterShot();
            }

            long now = Stopwatch.GetTimestamp();

            if (Configuration.ProfileManager.CurrentProfile is { } profile)
            {
                profile.ReduceFPSWhenInactive = false;

                if (_shots != null)
                {
                    // keeps the timestamped "screenshot stored in" line out of the UI shots
                    profile.HideScreenshotStoredInMessage = true;
                }

                if (_spots != null)
                {
                    profile.UseCustomLightLevel = true;
                    profile.LightLevel = 0;
                    profile.LightLevelType = 0;
                }
            }

            if (_relog != null)
            {
                UpdateRelog(game, now);

                return;
            }

            if (_spots != null)
            {
                UpdateSpots(game, now);

                return;
            }

            if (_ui)
            {
                UpdateUi(game, now);

                return;
            }

            if (_pick)
            {
                UpdatePick(game, now);

                return;
            }

            if (_plan != null)
            {
                UpdatePlan(game, now);

                return;
            }

            if (_go == null || !(game.UO.World?.InGame ?? false))
            {
                return;
            }

            if (_step == 0)
            {
                _step = 1;
                _stepAt = now + Stopwatch.Frequency * 3;
            }
            else if (_step == 1 && now >= _stepAt)
            {
                GameActions.Say($"[go {_go}");
                _step = 2;
                _stepAt = now + Stopwatch.Frequency * 8;
            }
            else if (_step == 2 && now >= _stepAt)
            {
                if (game.Scene is Game.Scenes.GameScene gs)
                {
                    gs.Camera.Zoom = 1f;
                }

                ApplySize(game);
                game.TakeScreenshot();
                Log.Info($"[bench] at {game.UO.World.Player.X},{game.UO.World.Player.Y},{game.UO.World.Player.Z} zoom 1; measuring");
                _windowsAtStart = ClassicUO.FrameStats.WindowsReported;

                if (FrameStats)
                {
                    ClassicUO.FrameStats.StartWindow("go");
                }

                _step = 3;
            }
            else if (_step == 3 && (!FrameStats || ClassicUO.FrameStats.WindowsReported - _windowsAtStart >= WINDOWS))
            {
                ClassicUO.FrameStats.StopWindow();
                _step = _exit ? 4 : 99;
                _stepAt = now;
            }
            else if (_step >= 4 && _step < 40 && now >= _stepAt)
            {
                // walk: 12 steps east, 12 steps north, screenshot at each corner
                Direction dir = _step < 16 ? Direction.East : Direction.North;
                game.UO.World.Player.Walk(dir, false);
                _step++;
                _stepAt = now + Stopwatch.Frequency / 2;

                if (_step == 16 || _step == 28)
                {
                    game.TakeScreenshot();
                }

                if (_step == 28)
                {
                    _step = 40;
                    _stepAt = now + Stopwatch.Frequency * 2;
                }
            }
            else if (_step == 40 && now >= _stepAt)
            {
                Log.Info("[bench] done");
                _step = 99;
                Shoot(game, game.Exit);
            }
        }

        private static void UpdateSpots(GameController game, long now)
        {
            if (!(game.UO.World?.InGame ?? false))
            {
                return;
            }

            game.UO.World.Light.Overall = 0;

            if (now < _stepAt)
            {
                return;
            }

            if (_step == 0)
            {
                _step = 1;
                _stepAt = now + Stopwatch.Frequency * 5;
            }
            else if (_step == 1)
            {
                if (_spot >= _spots.Length)
                {
                    Log.Info("[bench] spots done");
                    _step = 99;
                    game.Exit();

                    return;
                }

                GameActions.Say($"[go {_spots[_spot].Trim()}");
                _step = 2;
                _stepAt = now + Stopwatch.Frequency * 10;
            }
            else if (_step == 2)
            {
                if (game.Scene is Game.Scenes.GameScene gs)
                {
                    gs.Camera.Zoom = 1f;
                }

                _step = 3;
                _stepAt = now + Stopwatch.Frequency * 2;
            }
            else if (_step == 3)
            {
                game.TakeScreenshot();
                Log.Info($"[bench] spot {_spot} at {game.UO.World.Player.X},{game.UO.World.Player.Y},{game.UO.World.Player.Z}");
                _spot++;
                _step = 1;
                _stepAt = now + Stopwatch.Frequency * 2;
            }
        }

        private static void UpdateUi(GameController game, long now)
        {
            var world = game.UO.World;

            if (!(world?.InGame ?? false))
            {
                return;
            }

            HoldMouse(game);

            if (now < _stepAt)
            {
                return;
            }

            var gs = game.Scene as Game.Scenes.GameScene;
            long sec = Stopwatch.Frequency;

            switch (_step)
            {
                case 0:
                    _step = 1;
                    _stepAt = now + sec * 5;

                    break;

                case 1:
                    GameActions.Say("[go 1495 1629");
                    _step = 2;
                    _stepAt = now + sec * 10;

                    break;

                case 2:
                    if (gs != null)
                    {
                        gs.Camera.Zoom = 1f;
                    }

                    GameActions.OpenPaperdoll(world, world.Player.Serial);
                    GameActions.OpenBackpack(world);
                    GameActions.OpenMiniMap(world);

                    _step = 21;
                    _stepAt = now + sec * 3;

                    break;

                case 21:
                    if (world.Player.FindItemByLayer(Game.Data.Layer.Robe) == null && world.Player.FindItemByLayer(Game.Data.Layer.Backpack) is { } backpack)
                    {
                        foreach (Game.GameObjects.Item it in world.State.Children(backpack))
                        {
                            if (it.ItemData.IsWearable && it.ItemData.Layer == (byte)Game.Data.Layer.Robe)
                            {
                                GameActions.PickUp(world, it.Serial, 0, 0);
                                Log.Info($"[bench-ui] equipping 0x{it.Graphic:X4} from the backpack");

                                break;
                            }
                        }
                    }

                    _step = 20;
                    _stepAt = now + sec * 2;

                    break;

                case 20:
                    if (Client.Game.UO.GameCursor.ItemHold.Enabled)
                    {
                        GameActions.Equip(world);
                    }

                    _step = 3;
                    _stepAt = now + sec * 3;

                    break;

                case 3:
                    Log.Info("[bench-ui] paperdoll, backpack and minimap open");
                    Shoot(game, () => PickAt(gs, world.Player, "player"));
                    _step = 4;
                    _stepAt = now + sec;

                    break;

                case 4:
                    LogPick();
                    PickAt(gs, FindStatic(world), "static");
                    _step = 5;
                    _stepAt = now + sec;

                    break;

                case 5:
                    LogPick();

                    world.TargetManager.SetTargetingMulti(0, 0x64, 0, 0, 0, 0);
                    PickAt(gs, world.Map.GetTile(world.Player.X + 4, world.Player.Y + 4), "land for the multi preview");

                    _step = 6;
                    _stepAt = now + sec * 2;

                    break;

                case 6:
                    Log.Info("[bench-ui] multi 0x64 placement preview");
                    LogPick();
                    Shoot(game, world.TargetManager.Reset);
                    _step = 7;
                    _stepAt = now + sec * 2;

                    break;

                case 7:
                    if (Configuration.ProfileManager.CurrentProfile is { } profile)
                    {
                        profile.UseCustomLightLevel = true;
                        profile.LightLevel = 0x1A;
                    }

                    world.Light.Overall = 0x1A;
                    world.Light.Personal = 0;
                    _step = 8;
                    _stepAt = now + sec * 2;

                    break;

                case 8:
                    Log.Info("[bench-ui] night light level 0x1A");
                    Shoot(game, () =>
                    {
                        world.Light.Overall = 0;
                        GameActions.OpenWorldMap(world);
                    });
                    _step = 9;
                    _stepAt = now + sec * 12;

                    break;

                case 9:
                    Log.Info("[bench-ui] world map");

                    Shoot(game, () =>
                    {
                        if (Environment.GetEnvironmentVariable("CUO_BENCH_UNEQUIP") == "1" && world.Player.FindItemByLayer(Game.Data.Layer.Robe) is { } robe)
                        {
                            GameActions.PickUp(world, robe.Serial, 0, 0);
                            Log.Info($"[bench-ui] unequipping 0x{robe.Graphic:X4}");
                        }
                    });

                    _step = 10;
                    _stepAt = now + sec * 2;

                    break;

                case 10:
                    if (Client.Game.UO.GameCursor.ItemHold.Enabled && world.Player.FindItemByLayer(Game.Data.Layer.Backpack) is { } pack)
                    {
                        GameActions.DropItem(Client.Game.UO.GameCursor.ItemHold.Serial, 0xFFFF, 0xFFFF, 0, pack.Serial);
                    }

                    _step = 11;
                    _stepAt = now + sec * 2;

                    break;

                case 11:
                    _step = 99;
                    game.Exit();

                    break;
            }
        }

        private static readonly Game.GameObjects.GameObject[] _pickTargets = new Game.GameObjects.GameObject[4];
        private static readonly PickKey[] _pickTargetKeys = new PickKey[4];

        /// <summary>
        /// What a kept pick target was when it was chosen: its Incarnation and, for an entity, its serial. item_pool reuses
        /// Items (and the map recycler land and statics) for other objects; a target whose key no longer matches is not the
        /// one chosen and is found again (<see cref="AcquirePickTarget"/>) or not used.
        /// </summary>
        internal readonly struct PickKey
        {
            public readonly uint Incarnation, Serial;

            public PickKey(Game.GameObjects.GameObject obj)
            {
                Incarnation = obj?.Incarnation ?? 0;
                Serial = obj is Game.GameObjects.Entity e ? e.Serial : 0;
            }

            /// <summary>Whether <paramref name="obj"/> is still the live object this key was taken from.</summary>
            public bool Matches(Game.GameObjects.GameObject obj) =>
                obj != null && !obj.IsDestroyed && obj.Incarnation == Incarnation && (obj is not Game.GameObjects.Entity e || e.Serial == Serial);
        }

        private static Game.GameObjects.GameObject AcquirePickTarget(World world, int index) => index switch
        {
            0 => FindStatic(world),
            1 => world.Map.GetTile(world.Player.X + 3, world.Player.Y + 3),
            2 => FindGroundItem(world),
            _ => world.Player
        };

        // the kept target at index, found again when it changed since it was chosen
        private static Game.GameObjects.GameObject PickTarget(World world, int index)
        {
            Game.GameObjects.GameObject obj = _pickTargets[index];

            if (obj != null && !_pickTargetKeys[index].Matches(obj))
            {
                Log.Info($"[bench-pick] {_pickNames[index]} target changed since it was chosen (reused or destroyed): found again");
                obj = _pickTargets[index] = AcquirePickTarget(world, index);
                _pickTargetKeys[index] = new PickKey(obj);
            }

            return obj;
        }
        private static readonly string[] _pickNames = { "static", "land", "item", "player" };
        private static int _pickIndex;
        private static readonly System.Collections.Generic.Dictionary<string, int> _pickSamples = new System.Collections.Generic.Dictionary<string, int>();

        private static void UpdatePick(GameController game, long now)
        {
            var world = game.UO.World;

            if (!(world?.InGame ?? false))
            {
                return;
            }

            HoldMouse(game);

            if (_step == 4 && _mouse.HasValue)
            {
                var sel = SelectedObject.Object;
                string key = sel is Game.GameObjects.GameObject g ? $"{g.GetType().Name} 0x{g.Graphic:X4} at {g.X},{g.Y},{g.Z}" : sel?.GetType().Name ?? "nothing";
                _pickSamples[key] = _pickSamples.TryGetValue(key, out int c) ? c + 1 : 1;
            }

            if (now < _stepAt)
            {
                return;
            }

            var gs = game.Scene as Game.Scenes.GameScene;
            long sec = Stopwatch.Frequency;

            switch (_step)
            {
                case 0:
                    ApplySize(game);
                    _step = 1;
                    _stepAt = now + sec * 5;

                    break;

                case 1:
                    GameActions.Say("[go 1495 1629");
                    _step = 2;
                    _stepAt = now + sec * 10;

                    break;

                case 2:
                    if (gs != null)
                    {
                        gs.Camera.Zoom = 1f;
                    }

                    for (int i = 0; i < _pickTargets.Length; i++)
                    {
                        _pickTargets[i] = AcquirePickTarget(world, i);
                        _pickTargetKeys[i] = new PickKey(_pickTargets[i]);
                    }
                    RendererStartup.TrySwitch("legacy", out _);
                    _pickIndex = 0;
                    _step = 3;
                    _stepAt = now + sec * 2;

                    break;

                case 3:
                    if (_pickIndex == 0 || _pickIndex == 4)
                    {
                        Log.Info($"[bench-pick] renderer {Configuration.Settings.GlobalSettings.WorldRenderer}, gpu available {game.GetGpuWorld() != null}");
                        Shoot(game, () => PickAt(gs, PickTarget(world, _pickIndex % 4), _pickNames[_pickIndex % 4]));
                    }
                    else
                    {
                        PickAt(gs, PickTarget(world, _pickIndex % 4), _pickNames[_pickIndex % 4]);
                    }

                    _pickSamples.Clear();
                    _step = 4;
                    _stepAt = now + sec * 2;

                    break;

                case 4:
                    Log.Info($"[bench-pick] {_pickNames[_pickIndex % 4]} selection over 2 s: {string.Join(", ", System.Linq.Enumerable.Select(_pickSamples, kv => $"{kv.Key} x{kv.Value}"))}");
                    LogPick(true);
                    _pickIndex++;

                    if (_pickIndex == 4 && !RendererStartup.TrySwitch("gpu", out string pickRefused))
                    {
                        Log.Info($"[bench-pick] second half stays legacy: {pickRefused}");
                    }

                    _step = _pickIndex >= 8 ? 5 : 3;
                    _stepAt = now + sec * (_pickIndex == 4 ? 3 : 1);

                    break;

                case 5:
                    _step = 99;
                    game.Exit();

                    break;
            }
        }

        // ---- plan mode "ui" (name:ui[:zoom]): a 14-second loop of UI changes while measuring, for the UI render cache (B8) ----
        // The mouse goes through Input.Mouse.Override (the OS cursor isn't moved). Phases: 0 the cursor circles over the world,
        // 1-2 a sweep over the paperdoll (hover), 3-4 still over a backpack item (tooltip), 5-6 the journal moves, 7 the chat box
        // has focus (caret), 8-9 a backpack item on the cursor, 10 it's dropped back, 11 the player's hits change locally
        // (health bar, status), 12 the camera zoom alternates, 13 the world map gump is open.
        private static int _uiPhase = -1;
        private static ushort _uiHits;
        private static uint _uiHeld;

        // gumpopen: the first open of each large window, one every 2.5 s, cold (a fresh client). For each open, the worst
        // frame of the next 1.5 s (DevBench's own frame-to-frame time) and the gumps decoded on the main thread meanwhile.
        // CUO_BENCH_GUMPOPEN overrides the list: names (paperdoll, backpack, status, journal, worldmap, combatbook,
        // spellbook) or pics:HEX,HEX (a plain gump with those gump pictures).
        private static readonly string[] _gumpOpenList = (Environment.GetEnvironmentVariable("CUO_BENCH_GUMPOPEN")
            ?? "paperdoll;spellbook;status;backpack;worldmap;combatbook;journal").Split(';', StringSplitOptions.RemoveEmptyEntries);
        private static int _gumpOpenIndex;
        private static long _gumpOpenAt, _gumpOpenLast, _gumpOpenWorst, _gumpOpenTicks0;
        private static int _gumpOpenLoads0, _gumpOpenPf0;
        private static long _gumpOpenPfTicks0, _gumpOpenCall;
        // perf-4: static art (container contents, paperdoll slots) decoded on the main thread / prefetched during an open
        private static int _gumpOpenArtLoads0, _gumpOpenArtPf0;
        private static long _gumpOpenArtTicks0, _gumpOpenArtPfTicks0;
        private static string _gumpOpenName;

        private static void GumpOpenFrame(GameController game, World world, long now)
        {
            long sec = Stopwatch.Frequency;

            if (_gumpOpenName != null)
            {
                _gumpOpenWorst = Math.Max(_gumpOpenWorst, now - _gumpOpenLast);

                if (now - _gumpOpenAt > sec * 3 / 2)
                {
                    Log.Info($"[bench-gumpopen] {_gumpOpenName}: worst frame {_gumpOpenWorst * 1000.0 / sec:0.00} ms in 1.5 s, " +
                             $"main-thread gump decodes {Renderer.Gumps.Gump.TotalSyncLoads - _gumpOpenLoads0} " +
                             $"({(Renderer.Gumps.Gump.TotalSyncTicks - _gumpOpenTicks0) * 1000.0 / sec:0.000} ms), prefetched {Renderer.Gumps.Gump.TotalPrefetched - _gumpOpenPf0} ({(Renderer.Gumps.Gump.TotalPrefetchTicks - _gumpOpenPfTicks0) * 1000.0 / sec:0.000} ms), open call {_gumpOpenCall * 1000.0 / sec:0.000} ms, main-thread art decodes {Renderer.Arts.Art.TotalSyncLoads - _gumpOpenArtLoads0} ({(Renderer.Arts.Art.TotalSyncTicks - _gumpOpenArtTicks0) * 1000.0 / sec:0.000} ms), art prefetched {Renderer.Arts.Art.TotalPrefetched - _gumpOpenArtPf0} ({(Renderer.Arts.Art.TotalPrefetchTicks - _gumpOpenArtPfTicks0) * 1000.0 / sec:0.000} ms, art_container_prefetch {Game.Map.ContentsArt.Enabled}), {TextStats()}, gumps open: {string.Join(",", System.Linq.Enumerable.Select(Game.Managers.UIManager.Gumps, g => g.GetType().Name))}");
                    _gumpOpenName = null;
                }
            }

            _gumpOpenLast = now;

            if (_gumpOpenName == null && _gumpOpenIndex >= _gumpOpenList.Length && !_gumpPickDone && now - _gumpOpenAt >= sec * 5 / 2)
            {
                _gumpPickDone = true;
                GumpPickCheck(world);
            }

            if (_gumpOpenName != null || _gumpOpenIndex >= _gumpOpenList.Length || now - _gumpOpenAt < sec * 5 / 2)
            {
                return;
            }

            _gumpOpenName = _gumpOpenList[_gumpOpenIndex++];
            _gumpOpenAt = now;
            _gumpOpenWorst = 0;
            _gumpOpenLoads0 = Renderer.Gumps.Gump.TotalSyncLoads;
            _gumpOpenTicks0 = Renderer.Gumps.Gump.TotalSyncTicks;
            _gumpOpenPf0 = Renderer.Gumps.Gump.TotalPrefetched;
            _gumpOpenPfTicks0 = Renderer.Gumps.Gump.TotalPrefetchTicks;
            _gumpOpenArtLoads0 = Renderer.Arts.Art.TotalSyncLoads;
            _gumpOpenArtTicks0 = Renderer.Arts.Art.TotalSyncTicks;
            _gumpOpenArtPf0 = Renderer.Arts.Art.TotalPrefetched;
            _gumpOpenArtPfTicks0 = Renderer.Arts.Art.TotalPrefetchTicks;
            TextStart();
            long callStart = Stopwatch.GetTimestamp();

            switch (_gumpOpenName)
            {
                case "paperdoll": GameActions.OpenPaperdoll(world, world.Player.Serial); break;
                case "mobpaperdoll":
                {
                    // the player's own paperdoll is opened at login: the nearest other human's is a cold first open
                    Game.GameObjects.Mobile best = null;

                    foreach (var m in world.Mobiles.Values)
                    {
                        if (m != world.Player && m.IsHuman && (best == null || m.Distance < best.Distance))
                        {
                            best = m;
                        }
                    }

                    if (best != null)
                    {
                        GameActions.OpenPaperdoll(world, best.Serial);
                        Log.Info($"[bench-gumpopen] mobpaperdoll: 0x{best.Serial:X8} body 0x{best.Graphic:X4} at distance {best.Distance}");
                    }

                    break;
                }
                case "backpack": GameActions.OpenBackpack(world); break;
                case "status": GameActions.OpenStatusBar(world); break;
                case "journal": GameActions.OpenJournal(world); break;
                case "worldmap": GameActions.OpenWorldMap(world); break;
                case "combatbook": GameActions.OpenAbilitiesBook(world); break;
                case "spellbook": OpenPics(world, "08AC,08BA,08BB"); break;
                // text first use (pack-format.md "Text"): every name overhead, the server's help gump (cliloc html),
                // and the tooltips of the 40 nearest objects with properties, rendered as Tooltip.Draw renders them
                case "allnames": GameActions.AllNames(world); break;
                case "help": GameActions.RequestHelp(); break;
                case "tooltips": RenderTooltips(world, 40); break;
                default:
                    if (_gumpOpenName.StartsWith("pics:"))
                    {
                        OpenPics(world, _gumpOpenName.Substring(5));
                    }

                    break;
            }

            _gumpOpenCall = Stopwatch.GetTimestamp() - callStart;
            Log.Info($"[bench-gumpopen] opening {_gumpOpenName} (gumps open before: {string.Join(",", System.Linq.Enumerable.Select(Game.Managers.UIManager.Gumps, gg => gg.GetType().Name))})");
        }

        private static bool _gumpPickDone;

        // text first-use counters at the start of a gumpopen step: unicode pages read, their ticks, ASCII fonts read,
        // cliloc strings created
        private static long _textPages0, _textTicks0, _textAscii0, _textStrings0;

        private static long ClilocStrings()
        {
            var c = Client.Game.UO.FileManager.Clilocs;

            return (c.LanguageTable?.Materialized ?? 0) + (c.EnglishTable?.Materialized ?? 0);
        }

        private static void TextStart()
        {
            _textPages0 = Assets.FontsLoader.StatPageLoads;
            _textTicks0 = Assets.FontsLoader.StatPageTicks;
            _textAscii0 = Assets.FontsLoader.StatAsciiLoads;
            _textStrings0 = ClilocStrings();
        }

        private static string TextStats() =>
            $"text: unicode pages read {Assets.FontsLoader.StatPageLoads - _textPages0} ({(Assets.FontsLoader.StatPageTicks - _textTicks0) * 1000.0 / Stopwatch.Frequency:0.000} ms), " +
            $"ASCII fonts read {Assets.FontsLoader.StatAsciiLoads - _textAscii0}, cliloc strings created {ClilocStrings() - _textStrings0}; " +
            $"since startup: unicode pages {Assets.FontsLoader.StatPageLoads} ({Assets.FontsLoader.StatPageTicks * 1000.0 / Stopwatch.Frequency:0.000} ms), ASCII fonts {Assets.FontsLoader.StatAsciiLoads}, cliloc strings {ClilocStrings()}";

        private static void RenderTooltips(World world, int count)
        {
            var profile = Configuration.ProfileManager.CurrentProfile;
            byte font = profile?.TooltipFont ?? 1;
            ushort hue = profile?.TooltipTextHue ?? 0xFFFF;
            var fonts = Client.Game.UO.FileManager.Fonts;
            int shown = 0;

            for (int i = 0; i < count; i++)
            {
                if (NearestWithProperties(world, i) is not Game.GameObjects.Entity e || !world.OPL.TryGetNameAndData(e.Serial, out string name, out string data))
                {
                    break;
                }

                // Tooltip.ReadProperties' html and Tooltip.Draw's layout
                string html = $"<basefont color=\"yellow\">{name}<basefont color=\"#FFFFFFFF\">" + (string.IsNullOrEmpty(data) ? "" : "\n" + data);
                fonts.SetUseHTML(true);
                fonts.RecalculateWidthByInfo = true;
                int width = Math.Min(600, fonts.GetWidthUnicode(font, html));
                width = Math.Min(600, fonts.GetWidthExUnicode(font, html, width, Assets.TEXT_ALIGN_TYPE.TS_CENTER, (ushort)FontStyle.BlackBorder));
                var rt = RenderedText.Create(html, hue, font, true, FontStyle.BlackBorder, Assets.TEXT_ALIGN_TYPE.TS_CENTER, width, 5, true, true);
                fonts.RecalculateWidthByInfo = false;
                fonts.SetUseHTML(false);
                rt.Destroy();
                shown++;
            }

            Log.Info($"[bench-gumpopen] tooltips: {shown} rendered");
        }

        // gump picking: each gump's picker answers on a 2-px grid (one bit per point, FNV-1a hashed; compare two builds'
        // runs), then a click-through check: hit-testing a plain gump showing the paperdoll at a
        // transparent and at a visible texel must find nothing and the picture.
        private static void GumpPickCheck(World world)
        {
            var gumps = Client.Game.UO.Gumps;

            foreach (uint id in new uint[] { 0x07D0, 0x08AC, 0x2A6C, 0x003C, 0x0802, 0x2C00, 0x0A3C })
            {
                ref readonly var info = ref gumps.GetGump(id);
                int w = info.UV.Width, h = info.UV.Height, set = 0;
                uint hash = 2166136261;

                for (int y = -1; y <= h; y += 2)
                {
                    for (int x = -1; x <= w; x += 2)
                    {
                        bool hit = gumps.PixelCheck(id, x, y);
                        set += hit ? 1 : 0;
                        hash = (hash ^ (hit ? 1u : 0u)) * 16777619;
                    }
                }

                Log.Info($"[bench-gumppick] 0x{id:X4} {w}x{h}: {set} visible grid points, hash {hash:X8}");
            }

            const ushort Pic = 0x07D0;
            var g = new Game.UI.Gumps.Gump(world, 0, 0) { X = 600, Y = 100 };
            g.Width = gumps.GetGump(Pic).UV.Width;
            g.Height = gumps.GetGump(Pic).UV.Height;
            g.Add(new Game.UI.Controls.GumpPic(0, 0, Pic, 0));
            Game.Managers.UIManager.Add(g);
            ref readonly var pd = ref gumps.GetGump(Pic);
            (int X, int Y) clear = (-1, -1), solid = (-1, -1);

            for (int y = 0; y < pd.UV.Height && (clear.X < 0 || solid.X < 0); y++)
            {
                for (int x = 0; x < pd.UV.Width; x++)
                {
                    if (gumps.PixelCheck(Pic, x, y))
                    {
                        if (solid.X < 0) solid = (x, y);
                    }
                    else if (clear.X < 0)
                    {
                        clear = (x, y);
                    }
                }
            }

            Game.UI.Controls.Control atClear = null, atSolid = null;
            g.HitTest(new Microsoft.Xna.Framework.Point(g.X + clear.X, g.Y + clear.Y), ref atClear);
            g.HitTest(new Microsoft.Xna.Framework.Point(g.X + solid.X, g.Y + solid.Y), ref atSolid);
            Log.Info($"[bench-gumppick] click-through 0x{Pic:X4}: transparent texel {clear} hits {atClear?.GetType().Name ?? "nothing"}, visible texel {solid} hits {atSolid?.GetType().Name ?? "nothing"}");
            g.Dispose();
        }

        private static void OpenPics(World world, string list)
        {
            var g = new Game.UI.Gumps.Gump(world, 0, 0) { X = 600, Y = 100, CanMove = true, CanCloseWithRightClick = true };
            int x = 0;
            var ids = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(list.Split(',', StringSplitOptions.RemoveEmptyEntries), h => (uint)Convert.ToUInt16(h, 16)));
            // what the server gump path does before building its controls (GumpFactory.PrefetchLayoutGumps)
            Client.Game.UO.Gumps.Prefetch(ids);

            foreach (var id in ids)
            {
                var pic = new Game.UI.Controls.GumpPic(x, 0, (ushort)id, 0);
                g.Add(pic);
                x += 20;
            }

            Game.Managers.UIManager.Add(g);
        }

        private static void UiSceneFrame(GameController game, Game.Scenes.GameScene gs, World world, long now)
        {
            double t = (now - _planStart) / (double)Stopwatch.Frequency;
            int phase = (int)(t % 14);
            double f = t % 1;
            var ui = Game.Managers.UIManager.Gumps;

            if (phase != _uiPhase)
            {
                UiPhaseExit(world, gs);
                _uiPhase = phase;
                UiPhaseEnter(world, phase);
            }

            Microsoft.Xna.Framework.Point mouse;

            switch (phase)
            {
                case 0:
                    mouse = new Microsoft.Xna.Framework.Point(640 + (int)(220 * Math.Cos(Math.PI * 2 * f)), 360 + (int)(150 * Math.Sin(Math.PI * 2 * f)));

                    break;

                case 1:
                case 2:
                    mouse = new Microsoft.Xna.Framework.Point(40 + (int)(220 * (t % 14 - 1) / 2), 300);

                    break;

                case 3:
                case 4:
                    mouse = BackpackItemPoint(world) ?? new Microsoft.Xna.Framework.Point(340, 220);

                    break;

                case 5:
                case 6:
                    foreach (var g in ui)
                    {
                        if (g is Game.UI.Gumps.JournalGump)
                        {
                            g.X = 500 + (int)(60 * Math.Sin(Math.PI * (t % 14 - 5)));
                        }
                    }

                    mouse = new Microsoft.Xna.Framework.Point(900, 640);

                    break;

                case 8:
                case 9:
                    mouse = new Microsoft.Xna.Framework.Point(100 + (int)(1000 * (t % 14 - 8) / 2), 250 + (int)(200 * Math.Sin(Math.PI * 2 * f)));

                    break;

                case 11:
                    if (_uiHits != 0)
                    {
                        world.Writer.SetHits(world.Player, world.Player.HitsMax, (ushort)Math.Max(1, world.Player.HitsMax * (0.5 + 0.5 * Math.Sin(Math.PI * 2 * f))));
                    }

                    mouse = new Microsoft.Xna.Framework.Point(600, 80);

                    break;

                case 12:
                    if (gs != null)
                    {
                        gs.Camera.Zoom = ((int)(t * 4) & 1) == 0 ? 1f : 1.25f;
                    }

                    mouse = new Microsoft.Xna.Framework.Point(700, 500);

                    break;

                case 13:
                    mouse = new Microsoft.Xna.Framework.Point(400 + (int)(200 * f), 300);

                    break;

                default:
                    mouse = new Microsoft.Xna.Framework.Point(1000, 650);

                    break;
            }

            Input.Mouse.Override = mouse;
            Input.Mouse.Position = mouse;
        }

        private static void UiPhaseEnter(World world, int phase)
        {
            switch (phase)
            {
                case 7:
                    if (Game.Managers.UIManager.SystemChat?.TextBoxControl is { } box)
                    {
                        box.SetKeyboardFocus();
                    }

                    break;

                case 8:
                    if (world.Player.FindItemByLayer(Game.Data.Layer.Backpack) is { } pack && world.State.FirstChild(pack) is Game.GameObjects.Item first
                        && !Client.Game.UO.GameCursor.ItemHold.Enabled && GameActions.PickUp(world, first.Serial, 0, 0, 1))
                    {
                        _uiHeld = first.Serial;
                        Log.Info($"[bench-ui] holding 0x{first.Graphic:X4} on the cursor");
                    }

                    break;

                case 10:
                    DropHeld(world);

                    break;

                case 11:
                    _uiHits = world.Player.Hits;

                    break;

                case 13:
                    GameActions.OpenWorldMap(world);

                    break;
            }

            Log.Info($"[bench-ui] phase {phase}, mouse over {Game.Managers.UIManager.MouseOverControl?.GetType().Name ?? "world"}" +
                     $"{(Game.Managers.UIManager.KeyboardFocusControl != null ? ", keyboard focus " + Game.Managers.UIManager.KeyboardFocusControl.GetType().Name : "")}" +
                     $"{(Game.Managers.UIManager.GetGump<Game.UI.Gumps.WorldMapGump>() != null ? ", world map open" : "")}");
        }

        private static void UiPhaseExit(World world, Game.Scenes.GameScene gs)
        {
            switch (_uiPhase)
            {
                case 7:
                    Game.Managers.UIManager.KeyboardFocusControl = null;

                    break;

                case 11:
                    if (_uiHits != 0)
                    {
                        world.Writer.SetHits(world.Player, world.Player.HitsMax, _uiHits);
                        _uiHits = 0;
                    }

                    break;

                case 12:
                    if (gs != null)
                    {
                        gs.Camera.Zoom = 1f;
                    }

                    break;

                case 13:
                    Game.Managers.UIManager.GetGump<Game.UI.Gumps.WorldMapGump>()?.Dispose();

                    break;
            }
        }

        private static void UiSceneEnd(World world, Game.Scenes.GameScene gs)
        {
            UiPhaseExit(world, gs);
            DropHeld(world);
            _uiPhase = -1;
            Input.Mouse.Override = null;
        }

        private static void DropHeld(World world)
        {
            if (_uiHeld != 0 && Client.Game.UO.GameCursor.ItemHold.Enabled && world.Player.FindItemByLayer(Game.Data.Layer.Backpack) is { } pack)
            {
                GameActions.DropItem(_uiHeld, 0xFFFF, 0xFFFF, 0, pack.Serial);
            }

            _uiHeld = 0;
        }

        private static Microsoft.Xna.Framework.Point? BackpackItemPoint(World world)
        {
            foreach (var g in Game.Managers.UIManager.Gumps)
            {
                if (g is Game.UI.Gumps.ContainerGump)
                {
                    foreach (var c in g.Children)
                    {
                        if (c is Game.UI.Controls.ItemGump item)
                        {
                            return new Microsoft.Xna.Framework.Point(item.ScreenCoordinateX + item.Width / 2, item.ScreenCoordinateY + item.Height / 2);
                        }
                    }
                }
            }

            return null;
        }

        // The scripted mouse goes through Input.Mouse.Override: the OS cursor isn't moved, so the machine's mouse stays usable
        // while a bench runs. Override is cleared as soon as nothing is held.
        private static void HoldMouse(GameController game)
        {
            Input.Mouse.Override = _mouse;

            if (_mouse.HasValue && game.Scene is Game.Scenes.GameScene scene)
            {
                Input.Mouse.Position = _mouse.Value;
                Input.Mouse.PositionF = new Microsoft.Xna.Framework.Vector2(_mouse.Value.X + 0.5f, _mouse.Value.Y + 0.5f);
                scene.Camera.Update(true, Time.Delta, _mouse.Value);
                SelectedObject.TranslatedMousePositionByViewport = scene.MouseToWorld();
            }
        }

        private static Game.GameObjects.GameObject FindGroundItem(World world)
        {
            Game.GameObjects.Item best = null;

            foreach (var item in world.Items.Values)
            {
                if (item.OnGround && !item.IsMulti && item.Distance < 8 && Client.Game.UO.Arts.GetArt(item.DisplayedGraphic).UV.Height > 10
                    && (best == null || item.Distance < best.Distance))
                {
                    best = item;
                }
            }

            return best;
        }

        private static void PickAt(Game.Scenes.GameScene gs, Game.GameObjects.GameObject obj, string what)
        {
            _pickWhat = what;
            _pickObject = obj;
            _pickObjectKey = new PickKey(obj);

            if (gs == null || obj == null)
            {
                _mouse = null;
                Log.Info($"[bench-ui] pick {what}: no target");

                return;
            }

            // the Gpu prepare may have skipped this object while the camera moved
            gs.RefreshScreenPosition(obj);
            var p = obj.RealScreenPosition;
            var target = obj is Game.GameObjects.Mobile
                ? new Microsoft.Xna.Framework.Point(p.X + 22, p.Y - 15)
                : StaticPoint(obj);
            _pickTarget = target;
            _mouse = gs.Camera.WorldToScreen(target, true);
            Log.Info($"[bench-ui] pick {what}: {obj.GetType().Name} 0x{obj.Graphic:X4} at {obj.X},{obj.Y},{obj.Z}, world point {target}");
        }

        private static Microsoft.Xna.Framework.Point StaticPoint(Game.GameObjects.GameObject obj)
        {
            var uv = Client.Game.UO.Arts.GetArt(obj.Graphic).UV;
            var b = Client.Game.UO.Arts.GetRealArtBounds(obj.Graphic);
            int x0 = obj.RealScreenPosition.X - ((uv.Width >> 1) - 22);
            int y0 = obj.RealScreenPosition.Y - (uv.Height - 44);

            return new Microsoft.Xna.Framework.Point(x0 + b.X + b.Width / 2, y0 + b.Y + b.Height / 2);
        }

        private static void LogPick(bool click = false)
        {
            if (_pickObject != null && !_pickObjectKey.Matches(_pickObject))
            {
                Log.Info($"[bench-ui] pixel pick ({_pickWhat}): the target changed since it was aimed at (reused or destroyed); not picked");
            }
            else if (_pickObject != null && _pickTarget.HasValue)
            {
                var t = _pickTarget.Value;
                SelectedObject.TranslatedMousePositionByViewport = t;
                bool hit = _pickObject.CheckMouseSelection();
                SelectedObject.TranslatedMousePositionByViewport = new Microsoft.Xna.Framework.Point(t.X, t.Y - 300);
                bool miss = _pickObject.CheckMouseSelection();
                Log.Info($"[bench-ui] pixel pick ({_pickWhat}) on the sprite: {hit}; 300 px above it: {miss}");
            }

            var o = SelectedObject.Object;
            string desc = o is Game.GameObjects.GameObject go ? $"{go.GetType().Name} 0x{go.Graphic:X4} at {go.X},{go.Y},{go.Z}" : o?.GetType().Name ?? "nothing";
            Log.Info($"[bench-ui] under the mouse ({_pickWhat}, world {SelectedObject.TranslatedMousePositionByViewport}, target {_pickTarget}): {desc}" +
                     $" | overWorld {Game.Managers.UIManager.IsMouseOverWorld}, control {Game.Managers.UIManager.MouseOverControl?.GetType().Name}, mouse {Input.Mouse.Position}");

            if (click && o is Game.GameObjects.Entity clicked)
            {
                GameActions.SingleClick(Client.Game.UO.World, clicked.Serial);
                Log.Info($"[bench-pick] clicked 0x{clicked.Serial:X8}");
            }

            _mouse = null;
            _pickTarget = null;
        }

        private static Game.GameObjects.GameObject FindStatic(World world)
        {
            var player = world.Player;

            for (int r = 1; r < 6; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        var o = world.Map.OpenTile(player.X + dx, player.Y + dy, true, out var reader);

                        for (; o != null; o = reader.Next())
                        {
                            if (o is Game.GameObjects.Static st && Client.Game.UO.Arts.GetArt(st.Graphic).UV.Height > 40)
                            {
                                return st;
                            }
                        }
                    }
                }
            }

            return null;
        }

        private static void ApplySize(GameController game)
        {
            if (Environment.GetEnvironmentVariable("CUO_BENCH_TOPMOST") == "1")
            {
                // an occluded window gets its presents throttled by the compositor
                SDL3.SDL.SDL_SetWindowAlwaysOnTop(game.Window.Handle, true);
                SDL3.SDL.SDL_RaiseWindow(game.Window.Handle);
            }

            if (string.IsNullOrEmpty(_size))
            {
                return;
            }

            if (_size == "max")
            {
                if (!game.IsWindowMaximized())
                {
                    game.MaximizeWindow();
                }
            }
            else
            {
                string[] parts = _size.Split('x');
                int pw = int.Parse(parts[0]), ph = int.Parse(parts[1]);

                if (game.IsWindowMaximized())
                {
                    game.RestoreWindow();
                }

                // after a restore from maximised the window is already back at its old size, but the backbuffer
                // keeps the maximised size until it is set again
                if (game.Window.ClientBounds.Width != pw || game.Window.ClientBounds.Height != ph ||
                    game.GraphicsHost.RequestedWidth != pw || game.GraphicsHost.RequestedHeight != ph)
                {
                    game.SetWindowSize(pw, ph);
                }
            }

            if (Configuration.ProfileManager.CurrentProfile is { } profile)
            {
                profile.GameWindowFullSize = true;
            }

            if (Game.Managers.UIManager.GetGump<Game.UI.Gumps.WorldViewportGump>() is { } vp)
            {
                vp.ResizeGameWindow(new Microsoft.Xna.Framework.Point(game.Window.ClientBounds.Width, game.Window.ClientBounds.Height));
                vp.SetGameWindowPosition(new Microsoft.Xna.Framework.Point(-5, -5));

                if (_viewport is { } r && Configuration.ProfileManager.CurrentProfile is { } vpProfile)
                {
                    vpProfile.GameWindowFullSize = false;
                    vp.SetViewportSize(new Microsoft.Xna.Framework.Point(r.Width, r.Height));
                    vp.SetGameWindowPosition(new Microsoft.Xna.Framework.Point(r.X - Game.UI.Gumps.WorldViewportGump.BORDER_WIDTH,
                        r.Y - Game.UI.Gumps.WorldViewportGump.BORDER_WIDTH));
                }
            }
        }

        // viewport: plan step (ApplySize keeps it at every spot)
        private static Microsoft.Xna.Framework.Rectangle? _viewport;

        private static void LogSize(GameController game)
        {
            var cb = game.Window.ClientBounds;
            var cam = (game.Scene as Game.Scenes.GameScene)?.Camera.Bounds;
            Log.Info(
                $"[bench] window client {cb.Width}x{cb.Height}, backbuffer {game.GraphicsHost.RequestedWidth}x{game.GraphicsHost.RequestedHeight}, " +
                $"dpi scale {game.DpiScale:0.00}, camera {cam}, vsync {game.GraphicsHost.VSync}, fps setting {Configuration.Settings.GlobalSettings.FPS}, present_at_display_rate {Configuration.Settings.GlobalSettings.PresentAtDisplayRate}"
            );
        }

        // Client-side effects for render checks: effect:x y z:graphic[:blend] (FixedXYZ, endless),
        // moving:x y z:x y z:graphic[:blend] (a moving effect between two points).
        private static void SpawnBenchEffect(World world, string entry)
        {
            string[] p = entry.Split(':');
            bool moving = p[0] == "moving";
            int[] a = Array.ConvertAll(p[1].Trim().Split(' '), int.Parse);
            int[] b = moving ? Array.ConvertAll(p[2].Trim().Split(' '), int.Parse) : a;
            int gi = moving ? 3 : 2;
            ushort graphic = Convert.ToUInt16(p[gi], 16);
            var blend = p.Length > gi + 1 ? (GraphicEffectBlendMode)int.Parse(p[gi + 1]) : GraphicEffectBlendMode.Normal;

            world.SpawnEffect(
                moving ? GraphicEffectType.Moving : GraphicEffectType.FixedXYZ,
                0,
                0,
                graphic,
                0,
                (ushort)a[0],
                (ushort)a[1],
                (sbyte)a[2],
                (ushort)b[0],
                (ushort)b[1],
                (sbyte)b[2],
                (byte)(moving ? 2 : 10),
                0,
                false,
                false,
                false,
                blend
            );

            Log.Info($"[bench] {entry}: spawned");
        }

        private static int _scanCols, _scanRows, _scanLeft, _scanPhase, _scanFrames, _scanSame, _scanDiff, _scanEmpty;
        private static ulong _scanLastPresent;
        private static ulong _flipLastPresent;
        // pickscan (T7b part 2b): picking from the extract's records (SpritePickTable.ReadOverride) off, then on
        private static string _scanOff;

        private static string Describe(object o)
        {
            return o is Game.GameObjects.GameObject g ? $"{g.GetType().Name} 0x{g.Graphic:X4} at {g.X},{g.Y},{g.Z}" : o?.GetType().Name ?? "nothing";
        }

        // pickscan: per grid point, 3 frames with pick_records off, then 3 frames with it on
        private static void UpdatePickScan(GameController game, Game.Scenes.GameScene gs)
        {
            // Picking is produced by Draw. Polling Updates between two presents must not advance the comparison.
            if (_scanLastPresent == game.PresentedFrameCount) return;
            _scanLastPresent = game.PresentedFrameCount;
            if (gs == null)
            {
                EndPickScan();

                return;
            }

            int index = _scanCols * _scanRows - _scanLeft;
            var b = gs.Camera.Bounds;
            _mouse = new Microsoft.Xna.Framework.Point(
                b.X + (int)((index % _scanCols + 0.5f) * b.Width / _scanCols),
                b.Y + (int)((index / _scanCols + 0.5f) * b.Height / _scanRows)
            );
            HoldMouse(game);
            _scanFrames++;

            if (_scanPhase == 0)
            {
                Game.Scenes.SpritePickTable.ReadOverride = false;

                if (_scanFrames >= 3)
                {
                    _scanOff = Describe(SelectedObject.Object);
                    Game.Scenes.SpritePickTable.ReadOverride = true;
                    _scanPhase = 1;
                    _scanFrames = 0;
                }
            }
            else if (_scanPhase == 1)
            {
                if (_scanFrames >= 3)
                {
                    string on = Describe(SelectedObject.Object);

                    if (on == _scanOff)
                    {
                        _scanSame++;
                        _scanEmpty += on == "nothing" ? 1 : 0;
                    }
                    else
                    {
                        _scanDiff++;
                        Log.Info($"[bench-scan] point {index} mouse {_mouse}: pick_records off picks {_scanOff}, pick_records on picks {on}");
                    }

                    _scanPhase = 0;
                    _scanFrames = 0;

                    if (--_scanLeft == 0)
                    {
                        Log.Info($"[bench-scan] done (pick_records): {_scanSame} same ({_scanEmpty} of them nothing), {_scanDiff} different");
                        EndPickScan();
                    }
                }
            }
        }

        // the "texts" hover is over: the scripted mouse is released (Override cleared), nothing stays held
        private static void EndTextHover()
        {
            _textHover = false;
            _mouse = null;
            Input.Mouse.Override = null;
        }

        private static void EndPickScan()
        {
            Game.Scenes.SpritePickTable.ReadOverride = null;
            _scanLeft = 0;
            _mouse = null;
            Input.Mouse.Override = null;
        }

        // name:x y:zoom measures a fixed spot; name:travel teleports between towns every 2 s; name:walk paths back and forth near Britain.
        // equipsrv, every step: open the backpack, find (or add, staff command) hats in it, then alternately wear the next
        // candidate and the starting hat, each swap through the server: the worn hat is picked up and dropped into the
        // backpack, the new one picked up and equipped. restore: only bring the starting hat back.
        private static void EquipServerFrame(World world, long now, long sec, bool restore)
        {
            Game.GameObjects.Item pack = world.Player.FindItemByLayer(Layer.Backpack);

            if (pack == null)
            {
                _travelAt = now + sec;

                return;
            }

            Game.GameObjects.Item worn = world.Player.FindItemByLayer(Layer.Helmet);

            switch (_esState)
            {
                case 0:
                    GameActions.DoubleClick(world, pack.Serial);
                    _esOriginal = worn?.Serial ?? 0;
                    _esIndex = _esSwaps = _esConfirmed = _esSeeded = _esCollects = 0;
                    _esTarget = 0;
                    _esRestoreCap = 0;
                    _esState = 1;
                    _travelAt = now + sec;

                    break;

                case 1:
                    _esCandCount = 0;

                    foreach (Game.GameObjects.Item item in world.State.Children(pack))
                    {
                        if (item.ItemData.IsWearable && item.ItemData.Layer == (byte)Layer.Helmet && _esCandCount < _esCands.Length)
                        {
                            _esCands[_esCandCount++] = item.Serial;
                        }
                    }

                    if (_esCandCount < 3 && _esSeeded < _esSeedTypes.Length && _esCollects++ < 8)
                    {
                        GameActions.Say($"[self addtopack {_esSeedTypes[_esSeeded++]}");
                        _travelAt = now + sec / 2;

                        break;
                    }

                    Log.Info($"[bench] equipsrv: {_esCandCount} hats in the backpack, starting hat 0x{_esOriginal:X8}");
                    _esState = _esCandCount > 0 ? 2 : 9;
                    _travelAt = now;

                    break;

                case 2:
                    if (_esTarget != 0 && worn?.Serial == _esTarget)
                    {
                        _esConfirmed++;
                    }

                    if (restore)
                    {
                        _esTarget = _esOriginal;
                    }
                    else
                    {
                        // the candidates in turn, the starting hat after each (none: the candidates only)
                        _esTarget = _esOriginal != 0 && (_esIndex & 1) == 1 ? _esOriginal : _esCands[(_esIndex >> (_esOriginal != 0 ? 1 : 0)) % _esCandCount];
                        _esIndex++;
                    }

                    if (worn != null && worn.Serial != _esTarget)
                    {
                        EquipServerLift(world, worn.Serial, 4);
                        _travelAt = now;

                        break;
                    }

                    _esState = 3;
                    _travelAt = now;

                    break;

                case 3:
                    if (_esTarget != 0 && worn?.Serial != _esTarget && EquipServerLift(world, _esTarget, 5))
                    {
                        _travelAt = now;

                        break;
                    }

                    _esState = 2;
                    _travelAt = now + sec * 3 / 5;

                    break;

                case 4:
                case 5:
                    // the drop (4) or equip (5) goes out once the client has removed the lifted item (World.ObjectToRemove,
                    // the frame after the pick up): sent in the pick-up frame, the server's answer (0x25/0x2E) arrived
                    // before that removal and the removal then deleted the item the server had just placed
                    if (world.ObjectToRemove == _esHeld && _esHeldFrames++ < 120)
                    {
                        break;
                    }

                    if (_esState == 4)
                    {
                        GameActions.DropItem(_esHeld, 0xFFFF, 0xFFFF, 0, pack.Serial);
                        _esState = 3;
                        _travelAt = now + sec * 2 / 5;
                    }
                    else
                    {
                        GameActions.Equip(world);
                        _esSwaps++;
                        _esState = 2;
                        _travelAt = now + sec * 3 / 5;
                    }

                    // a drop or equip the client refused to send (no hold) must not leave the cursor holding the item
                    if (Client.Game.UO.GameCursor.ItemHold.Enabled)
                    {
                        Client.Game.UO.GameCursor.ItemHold.Clear();
                    }

                    _esHeld = 0;

                    break;

                default:
                    _travelAt = now + sec;

                    break;
            }
        }

        // equipsrv: lifts the item (0x07); the drop or equip follows in state next once the client removed it
        private static bool EquipServerLift(World world, uint serial, int next)
        {
            if (!GameActions.PickUp(world, serial, 0, 0))
            {
                return false;
            }

            _esHeld = serial;
            _esHeldFrames = 0;
            _esState = next;

            return true;
        }

        private static bool EquipServerRestored(World world, long now, long sec)
        {
            Game.GameObjects.Item worn = world.Player.FindItemByLayer(Layer.Helmet);
            bool done = _esState == 0 || _esState == 9 || (_esOriginal == 0 ? worn == null : worn?.Serial == _esOriginal);

            if (_esRestoreCap == 0)
            {
                _esRestoreCap = now + sec * 8;
            }

            if (!done && now < _esRestoreCap)
            {
                if (now >= _travelAt)
                {
                    if (_esOriginal == 0 && worn != null && _esState != 4)
                    {
                        // no starting hat: take the last one off (lift now, drop into the backpack in a later frame)
                        EquipServerLift(world, worn.Serial, 4);
                        _travelAt = now;
                    }
                    else
                    {
                        EquipServerFrame(world, now, sec, true);
                    }
                }

                return false;
            }

            Log.Info($"[bench] equipsrv: {_esSwaps} equip requests, {_esConfirmed} confirmed by the server, starting hat {(done ? "restored" : "NOT restored")}");
            _esState = 0;

            return true;
        }

        private static void UpdatePlan(GameController game, long now)
        {
            var world = game.UO.World;
            bool inGame = world?.InGame ?? false;

            // the "texts" hover ends at its deadline or when the game is left (a disconnect): checked before the
            // out-of-game return, so the scripted mouse never stays on the login screen
            if (_textHover && (!inGame || now >= _textHoverUntil))
            {
                EndTextHover();
            }

            if (!inGame)
            {
                return;
            }

            long sec = Stopwatch.Frequency;
            var gs = game.Scene as Game.Scenes.GameScene;
            Game.BenchEffects.Tick(world);

            if (_textHover)
            {
                // the "texts" entry keeps the (scripted) mouse on an NPC so its tooltip stays up for the screenshot
                HoldMouse(game);
            }

            if (_flipLeft > 0)
            {
                if (_flipWalk && !world.Player.Pathfinder.AutoWalking && now >= _travelAt)
                {
                    _walkBack = !_walkBack;
                    world.Player.Pathfinder.WalkTo(_walkBack ? 1475 : 1495, _walkBack ? 1650 : 1629, world.Player.Z, 0);
                    _travelAt = now + sec / 2;
                }

                bool framePresented = _flipLastPresent != game.PresentedFrameCount;
                _flipLastPresent = game.PresentedFrameCount;
                if (framePresented && ++_flipFrame >= _flipEvery)
                {
                    _flipFrame = 0;
                    _flipLeft--;
                    _flipTotal++;
                    var gset = Configuration.Settings.GlobalSettings;
                    RendererStartup.TrySwitch(_flipLeft == 0 || !gset.UseGpuWorldRenderer ? "gpu" : "legacy", out _);

                    if (_flipLeft == 0)
                    {
                        world.Player.Pathfinder.StopAutoWalk();
                        Log.Info($"[bench] flip done: {_flipTotal} world renderer toggles so far, now {gset.WorldRenderer} (gpu available: {game.GetGpuWorld() != null})");
                        _stepAt = now + sec * 2;
                    }
                }

                return;
            }

            if (_scanLeft > 0)
            {
                UpdatePickScan(game, gs);

                return;
            }

            if (_step == 4)
            {
                FixTeleportZ(world);
                _planFrames++;
                string mode = _planMode;

                if (mode == "travel" && now >= _travelAt)
                {
                    var (tx, ty) = _travel[_travelIndex++ % _travel.Length];
                    GameActions.Say($"[go {tx} {ty}");
                    _travelAt = now + sec * 2;
                }
                else if (mode == "ltravel" && now >= _travelAt)
                {
                    // client-only teleports between towns (no staff account needed): the server keeps the real position
                    var (tx, ty) = _travel[_travelIndex++ % _travel.Length];
                    LocalTeleport(world, gs, tx, ty);
                    StartTeleportShots();
                    _travelAt = now + sec * 2;
                }
                else if ((mode == "reinit" || mode == "reinitrt" || mode == "lsreinit") && now >= _travelAt)
                {
                    if (_planFrames > 1)
                    {
                        Log.Info($"[bench] {mode}: dropping the GPU world pass{(mode == "reinitrt" ? " and the world render target" : "")}");
                        game.DebugRecreateGpuWorld(mode == "reinitrt");
                        StartTeleportShots();
                    }

                    _travelAt = now + sec * 2;
                }
                else if (mode == "glide" && now >= _travelAt)
                {
                    // client-only fast travel: one tile east every 40 ms (25 tiles/s) from Britain, a new chunk column every 8 tiles
                    if (_glideX == 0)
                    {
                        _glideX = 1300;
                    }

                    LocalTeleport(world, gs, ++_glideX, 1640);
                    _travelAt = now + sec / 25;
                }
                else if (mode == "bodies" && now >= _travelAt)
                {
                    // first sight of many bodies: swap the player's body (local only) to a body not drawn yet, every 50 ms
                    var anims = game.UO.FileManager.Animations;

                    if (_bodyRestore == 0)
                    {
                        _bodyRestore = world.Player.Graphic;
                    }

                    // CUO_BENCH_BODIES_WRAP=1: start over after the last body (anim_atlas_lru gates: bodies whose pages were evicted load again)
                    if (_bodiesWrap && _bodyNext >= anims.BodyCount - 1)
                    {
                        _bodyNext = 0;
                    }

                    while (++_bodyNext < anims.BodyCount)
                    {
                        ref readonly var body = ref anims.GetBody((ushort)_bodyNext);

                        if (body.ActionCount > 0 && (int)body.Type != (int)Assets.AnimationGroupsType.Equipment && anims.TryGetDirection((ushort)_bodyNext, 0, 4, out _))
                        {
                            // a local body swap, as a server body change (the record is the graphic's only copy)
                            world.Writer.SetMobileGraphic(world.Player, (ushort)_bodyNext, checkBody: false);
                            _bodiesShown++;

                            break;
                        }
                    }

                    _travelAt = now + sec / 20;
                }
                else if (mode == "equip" && now >= _travelAt)
                {
                    // new equipment on a visible human (local only): the first equipped item (not backpack, hair, beard,
                    // mount) takes the next wearable graphic every 500 ms, as a server equip change of its look
                    Game.GameObjects.Item target = null;

                    foreach (Game.GameObjects.Item item in world.State.Children(world.Player))
                    {
                        if (item.Layer != Game.Data.Layer.Backpack && item.Layer != Game.Data.Layer.Hair && item.Layer != Game.Data.Layer.Beard
                            && item.Layer != Game.Data.Layer.Mount && item.Layer != Game.Data.Layer.Bank && (target == null || item.Layer < target.Layer))
                        {
                            target = item;
                        }
                    }

                    if (target != null && _equipNext < _equipGraphics.Length)
                    {
                        world.Writer.SetLocalItemLook(target, _equipGraphics[_equipNext++], target.Hue);
                        _equipShown++;
                    }

                    _travelAt = now + sec / 2;
                }
                else if (mode == "equipsrv" && now >= _travelAt)
                {
                    EquipServerFrame(world, now, sec, false);
                }
                else if (mode == "lswalk" && !world.Player.Pathfinder.AutoWalking && now >= _travelAt)
                {
                    // the large-scale scene's lane (tools/large-scale/make_scene.py): end to end through 2,000 mobiles
                    _walkBack = !_walkBack;
                    world.Player.Pathfinder.WalkTo(_walkBack ? 5141 : 5171, 2150, world.Player.Z, 0);
                    _travelAt = now + sec / 2;
                }
                else if (mode == "walk" && !world.Player.Pathfinder.AutoWalking && now >= _travelAt)
                {
                    _walkBack = !_walkBack;
                    world.Player.Pathfinder.WalkTo(_walkBack ? 1475 : 1495, _walkBack ? 1650 : 1629, world.Player.Z, 0);
                    _travelAt = now + sec / 2;
                }
                else if (mode == "bwalk" && !world.Player.Pathfinder.AutoWalking && now >= _travelAt)
                {
                    // right after the teleport: walk north-south across a region edge (y 1536), two chunk edges and a
                    // 40 -> 30 slope, logging where each leg ends against the map's land z
                    if (_bwalkDenies < 0)
                    {
                        _bwalkDenies = world.Player.Walker.ServerDenies;
                    }
                    else
                    {
                        sbyte land = world.Map.GetTileZ(world.Player.X, world.Player.Y);
                        Log.Info($"[bench] bwalk leg {_bwalkLegs} ended at {world.Player.X},{world.Player.Y},{world.Player.Z} (land z {land}), server denies {world.Player.Walker.ServerDenies - _bwalkDenies}");
                    }

                    _bwalkLegs++;
                    world.Player.Pathfinder.WalkTo(1495, _bwalkLegs % 2 == 1 ? 1542 : 1528, world.Player.Z, 0);
                    _travelAt = now + sec / 4;
                }

                else if (mode == "gumpopen" || mode == "lsgumpopen")
                {
                    GumpOpenFrame(game, world, now);
                }
                else if (mode == "ui")
                {
                    UiSceneFrame(game, gs, world, now);
                }

                TeleportShot(game);

                if (FrameStats ? ClassicUO.FrameStats.WindowsReported - _windowsAtStart >= _planWindows : now >= _stepAt)
                {
                    // equipsrv: the step ends once the starting hat is worn again (at most 8 s later)
                    if (mode == "equipsrv" && !EquipServerRestored(world, now, sec))
                    {
                        return;
                    }

                    ClassicUO.FrameStats.StopWindow();
                    world.Player.Pathfinder.StopAutoWalk();

                    if (mode == "ui")
                    {
                        UiSceneEnd(world, gs);
                    }

                    if (mode == "equip")
                    {
                        Log.Info($"[bench] equip: {_equipShown} equipment looks shown");
                    }

                    if (_bodyRestore != 0)
                    {
                        world.Writer.SetMobileGraphic(world.Player, _bodyRestore, checkBody: false);
                        _bodyRestore = 0;
                        Log.Info($"[bench] bodies: {_bodiesShown} bodies shown, up to body {_bodyNext}");
                    }

                    Log.Info($"[bench] {_plan[_planIndex]} done at {world.Player.X},{world.Player.Y},{world.Player.Z}, mobiles {world.Mobiles.Count}, items {world.Items.Count}, " +
                             $"{_planFrames * (double)sec / (now - _planStart):0} loops/s, {(game.PresentedFrameCount - _presentsAtStart) * (double)sec / (now - _planStart):0} presented fps, {(Renderer.UltimaBatcher2D.EffectApplies - _appliesAtStart) / (double)Math.Max(1UL, game.PresentedFrameCount - _presentsAtStart):0.0} effect applies/present");
                    LogSettle(gs, _plan[_planIndex]);
                    Game.Scenes.LightFrameLog.Stop();
                    _planIndex++;
                    _step = 1;
                    _stepAt = now + sec;
                }

                return;
            }

            if (now < _stepAt)
            {
                return;
            }

            switch (_step)
            {
                case 0:
                    ApplySize(game);
                    _step = 1;
                    _stepAt = now + sec * 5;

                    break;

                case 1:
                    if (_planIndex >= _plan.Length)
                    {
                        LogSettle(gs, "plan done");
                        Log.Info("[bench] plan done");
                        Log.Info($"[pack] decodes: {Uo.Pack.PackDecodeCounts.Summary()}");
                        _step = 99;

                        if (_exit)
                        {
                            game.Exit();
                        }

                        return;
                    }

                    if (_plan[_planIndex].StartsWith("presentcap:"))
                    {
                        Configuration.Settings.GlobalSettings.PresentAtDisplayRate = _plan[_planIndex] == "presentcap:on";
                        Log.Info($"[bench] present_at_display_rate {Configuration.Settings.GlobalSettings.PresentAtDisplayRate}");
                        _planIndex++;
                        break;
                    }

                    if (_plan[_planIndex].StartsWith("set:"))
                    {
                        ClassicUO.Game.EcsSessionDriver.ExecuteSetting("setting", _plan[_planIndex].Substring(4).Split('=', 2));
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("vsync:"))
                    {
                        game.SetVSync(_plan[_planIndex] == "vsync:on");
                        Log.Info($"[bench] vsync {game.GraphicsHost.VSync}, present interval {game.PresentIntervalText}, present mode {game.PresentMode}");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("altlights:") && Configuration.ProfileManager.CurrentProfile is { } altProfile)
                    {
                        altProfile.UseAlternativeLights = _plan[_planIndex] == "altlights:on";
                        Log.Info($"[bench] alternative lights {altProfile.UseAlternativeLights}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("lightframes:"))
                    {
                        // waits in place until the probe has logged its frames (Game.Scenes.LightFrameLog)
                        if (!Game.Scenes.LightFrameLog.Active && !_lightFramesStarted)
                        {
                            Game.Scenes.LightFrameLog.Start(int.Parse(_plan[_planIndex].Substring(12)));
                            _lightFramesStarted = true;
                        }
                        else if (!Game.Scenes.LightFrameLog.Active)
                        {
                            _lightFramesStarted = false;
                            _planIndex++;
                        }

                        _stepAt = now + sec / 10;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("light:") && Configuration.ProfileManager.CurrentProfile is { } lightProfile)
                    {
                        string level = _plan[_planIndex].Substring(6);
                        lightProfile.UseCustomLightLevel = level != "off";

                        if (lightProfile.UseCustomLightLevel)
                        {
                            lightProfile.LightLevel = (byte)Convert.ToInt32(level, 16);
                            lightProfile.LightLevelType = 0;
                            world.Light.Overall = lightProfile.LightLevel;
                            world.Light.Personal = 0;
                        }

                        Log.Info($"[bench] light {level}");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex] == "gumpok")
                    {
                        // answers OK (button 1) on the frontmost server gump, e.g. a staff command's confirmation
                        foreach (var g in Game.Managers.UIManager.Gumps)
                        {
                            if (g.ServerSerial != 0 && g.GetType() == typeof(Game.UI.Gumps.Gump))
                            {
                                Log.Info($"[bench] gump 0x{g.ServerSerial:X8}: OK");
                                g.OnButtonClick(1);

                                break;
                            }
                        }

                        _planIndex++;
                        _stepAt = now + sec * 3;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("size:"))
                    {
                        _size = _plan[_planIndex].Substring(5).Trim();
                        ApplySize(game);
                        Log.Info($"[bench] size {_size}");
                        _planIndex++;
                        _stepAt = now + sec * 3;

                        break;
                    }

                    // viewport:W H X Y (after size:): the game viewport W x H at X,Y (UI units) instead of filling the window, kept
                    // at every spot; viewport:off fills the window again. ui_border_bake timing needs a border around it.
                    if (_plan[_planIndex].StartsWith("viewport:"))
                    {
                        string[] v = _plan[_planIndex].Substring(9).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        _viewport = v.Length == 4 ? new Microsoft.Xna.Framework.Rectangle(int.Parse(v[2]), int.Parse(v[3]), int.Parse(v[0]), int.Parse(v[1])) : null;
                        ApplySize(game);
                        Log.Info($"[bench] viewport {(_viewport.HasValue ? _viewport.Value.ToString() : "fills the window")}");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("flip:"))
                    {
                        // flip:N[:frames[:walk]] toggles the world renderer N times, every `frames` frames (default 1), ending on gpu
                        string[] f = _plan[_planIndex].Split(':');
                        _flipLeft = Math.Max(1, int.Parse(f[1]));
                        _flipEvery = f.Length > 2 ? Math.Max(1, int.Parse(f[2])) : 1;
                        _flipWalk = f.Length > 3 && f[3] == "walk";
                        _flipFrame = 0;
                        Log.Info($"[bench] flip {_flipLeft} toggles every {_flipEvery} frame(s){(_flipWalk ? ", walking" : "")}");
                        _planIndex++;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("prepdetail:"))
                    {
                        ClassicUO.FrameStats.PrepDetail = ClassicUO.FrameStats.On && _plan[_planIndex] == "prepdetail:on";
                        Log.Info($"[bench] world prepare detail timing {ClassicUO.FrameStats.PrepDetail}");
                        _planIndex++;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("pickscan:") && gs != null)
                    {
                        // pickscan:CxR:pick_records hovers a C x R grid over the game view; at each point the selection with
                        // pick_records off and then on must be the same object
                        if (!_plan[_planIndex].EndsWith(":pick_records"))
                        {
                            // the skip mode compared the baked-object skipping off and on; that switch is retired
                            Log.Info($"[bench-scan] {_plan[_planIndex]} skipped: only the pick_records mode is left");
                            _planIndex++;

                            break;
                        }

                        string[] g = _plan[_planIndex].Substring(9).Split(':')[0].Split('x');
                        _scanCols = int.Parse(g[0]);
                        _scanRows = int.Parse(g[1]);
                        _scanLeft = _scanCols * _scanRows;
                        _scanPhase = 0;
                        _scanFrames = 0;
                        _scanLastPresent = game.PresentedFrameCount;
                        _scanSame = _scanDiff = _scanEmpty = 0;
                        Log.Info($"[bench-scan] {_plan[_planIndex]} at {world.Player.X},{world.Player.Y},{world.Player.Z} zoom {gs.Camera.Zoom:0.0}");
                        _planIndex++;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("cot:") && Configuration.ProfileManager.CurrentProfile is { } cotProfile)
                    {
                        string[] cotArgs = _plan[_planIndex].Split(':');
                        cotProfile.UseCircleOfTransparency = cotArgs[1] == "on";
                        if (cotArgs.Length > 2)
                        {
                            if (cotArgs[2] is "full" or "gradient") cotProfile.CircleOfTransparencyType = cotArgs[2] == "gradient" ? 1 : 0;
                            else Log.Warn($"[bench] {_plan[_planIndex]}: unknown circle of transparency type '{cotArgs[2]}' (full|gradient); type kept");
                        }
                        if (cotArgs.Length > 3 && int.TryParse(cotArgs[3], out int cotRadius))
                            cotProfile.CircleOfTransparencyRadius = Math.Clamp(cotRadius, Constants.MIN_CIRCLE_OF_TRANSPARENCY_RADIUS, Constants.MAX_CIRCLE_OF_TRANSPARENCY_RADIUS);
                        Log.Info($"[bench] circle of transparency {cotProfile.UseCircleOfTransparency} (type {cotProfile.CircleOfTransparencyType}, radius {cotProfile.CircleOfTransparencyRadius})");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    // the Gpu prepare's baked-object skipping and ground-item cache switches and W5's text skip, retired with their
                    // off paths: older plans still name them, so they are skipped
                    if (_plan[_planIndex].StartsWith("gpuskip:") || _plan[_planIndex].StartsWith("itemcache:") ||
                        _plan[_planIndex].StartsWith("itemmixed:") || _plan[_planIndex].StartsWith("fxserve:") ||
                        _plan[_planIndex].StartsWith("w5:") || _plan[_planIndex].StartsWith("textskip:") ||
                        _plan[_planIndex].StartsWith("uicache:"))
                    {
                        Log.Info($"[bench] {_plan[_planIndex]} skipped: that switch has no off path any more");
                        _planIndex++;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("minimized:"))
                    {
                        GameController.DevForceMinimized = _plan[_planIndex] == "minimized:on";
                        Log.Info($"[bench] simulated minimized window (skip_draw_when_minimized={Configuration.Settings.GlobalSettings.SkipDrawWhenMinimized}): {GameController.DevForceMinimized}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("inactive:"))
                    {
                        FocusRule.ForceInactive = _plan[_planIndex] == "inactive:on";
                        Log.Info($"[bench] simulated inactive window: {FocusRule.ForceInactive}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("skipmin:"))
                    {
                        Configuration.Settings.GlobalSettings.SkipDrawWhenMinimized = _plan[_planIndex] == "skipmin:on";
                        Log.Info($"[bench] skip draw when minimized: {Configuration.Settings.GlobalSettings.SkipDrawWhenMinimized}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("world:"))
                    {
                        LogSettle(gs, _plan[_planIndex]);
                        RendererStartup.TrySwitch(_plan[_planIndex].Substring(6), out _);
                        Log.Info($"[bench] world renderer {Configuration.Settings.GlobalSettings.WorldRenderer} (gpu available: {game.GetGpuWorld() != null})");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("itemhue:") || _plan[_planIndex].StartsWith("eqhue:") || _plan[_planIndex].StartsWith("ghost:"))
                    {
                        // local-only hue checks: the nearest ground items get these hues (comma-separated);
                        // ghost:on|off swaps the player's body for a ghost (the death screen's gray world)
                        string arg = _plan[_planIndex].Substring(_plan[_planIndex].IndexOf(':') + 1);

                        if (_plan[_planIndex].StartsWith("ghost:"))
                        {
                            if (arg == "on" && !world.Player.IsDead)
                            {
                                _ghostRestore = world.Player.Graphic;
                                world.Writer.SetMobileGraphic(world.Player, 0x0192, checkBody: false);
                            }
                            else if (arg == "off" && _ghostRestore != 0)
                            {
                                world.Writer.SetMobileGraphic(world.Player, _ghostRestore, checkBody: false);
                            }
                        }
                        else
                        {
                            string[] hues = arg.Split(',');
                            var items = new System.Collections.Generic.List<Game.GameObjects.Item>();

                            bool equipped = _plan[_planIndex].StartsWith("eqhue:");

                            if (equipped)
                            {
                                // eqhue: the player's equipped items (not backpack, hair, beard) get the hues in turn, for
                                // paperdoll hue checks (bit 15 set = partial hue, as the server sends it)
                                foreach (Game.GameObjects.Item item in world.State.Children(world.Player))
                                {
                                    if (item.Layer != Game.Data.Layer.Backpack && item.Layer != Game.Data.Layer.Hair && item.Layer != Game.Data.Layer.Beard)
                                    {
                                        items.Add(item);
                                    }
                                }
                            }
                            else
                            {
                                foreach (var item in world.Items.Values)
                                {
                                    if (item.OnGround && !item.IsMulti && item.Distance < 6)
                                    {
                                        items.Add(item);
                                    }
                                }

                                items.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Serial.CompareTo(b.Serial));
                            }

                            for (int i = 0; i < hues.Length && i < items.Count; i++)
                            {
                                world.Writer.SetLocalItemLook(items[i], items[i].Graphic, Convert.ToUInt16(hues[i], 16));
                                Log.Info($"[bench] item 0x{items[i].Graphic:X4} at {items[i].X},{items[i].Y},{items[i].Z} hue 0x{items[i].Hue:X4}");
                            }

                            if (equipped)
                            {
                                Game.Managers.UIManager.GetGump<Game.UI.Gumps.PaperDollGump>(world.Player.Serial)?.RequestUpdateContents();
                            }
                        }

                        Log.Info($"[bench] {_plan[_planIndex]}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex] == "gumps")
                    {
                        if (!_gumpsOpened)
                        {
                            // the paperdoll and backpack come from the server; place them all on the next pass
                            GameActions.OpenPaperdoll(world, world.Player.Serial);
                            GameActions.OpenBackpack(world);
                            GameActions.OpenJournal(world);
                            GameActions.OpenStatusBar(world);
                            _gumpsOpened = true;
                            _stepAt = now + sec * 3;

                            break;
                        }

                        foreach (var g in Game.Managers.UIManager.Gumps)
                        {
                            switch (g)
                            {
                                case Game.UI.Gumps.PaperDollGump: g.X = 20; g.Y = 150; break;
                                case Game.UI.Gumps.ContainerGump: g.X = 300; g.Y = 150; break;
                                case Game.UI.Gumps.StatusGumpBase: g.X = 520; g.Y = 40; break;
                                case Game.UI.Gumps.JournalGump: g.X = 500; g.Y = 260; break;
                            }
                        }

                        Log.Info("[bench] gumps: paperdoll, backpack, journal, status");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex] == "texts")
                    {
                        if (!_textsOpened)
                        {
                            // text-heavy UI for pack/MUL screenshots: the journal, every name overhead (the server's
                            // replies to single clicks), the help gump (server html with cliloc text), then a tooltip
                            GameActions.OpenJournal(world);
                            GameActions.AllNames(world);
                            GameActions.RequestHelp();
                            _textsOpened = true;
                            _stepAt = now + sec * 3;

                            break;
                        }

                        foreach (var g in Game.Managers.UIManager.Gumps)
                        {
                            switch (g)
                            {
                                case Game.UI.Gumps.JournalGump: g.X = 20; g.Y = 560; break;
                                case Game.UI.Gumps.Gump sg when sg.GetType() == typeof(Game.UI.Gumps.Gump) && sg.ServerSerial != 0: sg.X = 700; sg.Y = 60; break;
                            }
                        }

                        if (Configuration.ProfileManager.CurrentProfile is { } tipProfile)
                        {
                            tipProfile.UseTooltip = true;
                            tipProfile.TooltipDelayBeforeDisplay = 0;
                        }

                        var tipTarget = NearestWithProperties(world);
                        PickAt(gs, tipTarget, "tooltip");
                        _textHover = tipTarget != null;
                        _textHoverUntil = now + sec * 10;
                        Log.Info($"[bench] texts: journal, names, help gump, tooltip of {(tipTarget != null ? $"0x{((Game.GameObjects.Entity)tipTarget).Serial:X8}" : "nothing")}; gumps open: {string.Join(",", System.Linq.Enumerable.Select(Game.Managers.UIManager.Gumps, gg => gg.GetType().Name))}");
                        _planIndex++;
                        _stepAt = now + sec * 2;

                        break;
                    }

                    if (_plan[_planIndex] == "minimap")
                    {
                        // the minimap rewrites its atlas slot in place while drawing when the player moves (UI cache check)
                        GameActions.OpenMiniMap(world);
                        // DevBench runs after UIManager.Update: the new gump would draw before its first Update builds the map
                        // (a NullReferenceException in CreateMiniMapTexture), so update it once here
                        Game.Managers.UIManager.GetGump<Game.UI.Gumps.MiniMapGump>()?.Update();
                        Log.Info("[bench] minimap");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex] == "healthbars")
                    {
                        // health bars for the player and the nearest three mobiles, in a column at the right edge (the
                        // typical-UI scene of the UI cache and batcher work: world-driven gumps)
                        var mobiles = new System.Collections.Generic.List<Game.GameObjects.Mobile>();

                        foreach (var m in world.Mobiles.Values)
                        {
                            if (m != world.Player && !m.IsDestroyed)
                            {
                                mobiles.Add(m);
                            }
                        }

                        mobiles.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                        mobiles.Insert(0, world.Player);
                        int y = 40;

                        for (int i = 0; i < mobiles.Count && i < 4; i++)
                        {
                            Game.Managers.UIManager.Add(new Game.UI.Gumps.HealthBarGump(world, mobiles[i]) { X = 1080, Y = y });
                            y += 60;
                        }

                        Log.Info($"[bench] healthbars: {Math.Min(4, mobiles.Count)}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("lightgear:") && world.Player is { } lightPlayer)
                    {
                        // Local checker fixture: a real equipment funnel transition, no shard item or mouse input.
                        const uint lightSerial = 0x7FFFFE71;
                        bool equip = _plan[_planIndex] == "lightgear:on";
                        if (equip)
                        {
                            Layer layer = lightPlayer.FindItemByLayer(Layer.OneHanded) == null ? Layer.OneHanded : Layer.TwoHanded;
                            if (lightPlayer.FindItemByLayer(layer) == null)
                            {
                                var torch = world.Writer.Equip(lightSerial, 0x0A12, layer, lightPlayer.Serial, 0, out _, out _);
                                if (torch != null && ReferenceEquals(lightPlayer.FindItemByLayer(layer), torch))
                                    Log.Info($"[bench] lightgear equipped torch on {layer}");
                                else Log.Warn("[bench] lightgear equipment transition refused");
                            }
                            else Log.Warn("[bench] lightgear unavailable: both hands occupied");
                        }
                        else if (world.FindItem(lightSerial) is { } lightItem)
                        {
                            world.Writer.RemoveWorldItem(lightItem, out _);
                            Log.Info("[bench] lightgear unequipped torch");
                        }
                        _planIndex++;
                        _stepAt = now + sec;
                        break;
                    }

                    if (_plan[_planIndex].StartsWith("season:"))
                    {
                        var season = Enum.Parse<Game.Managers.Season>(_plan[_planIndex].Substring(7), true);
                        world.ChangeSeason(season, 0);
                        Log.Info($"[bench] season {season}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("chair:"))
                    {
                        // local-only seat check: chair:hex puts a client-side item with that graphic under the player (who
                        // sits on it if it's in the chair table), chair:off removes it
                        const uint chairSerial = 0x7FFFFF00;
                        string arg = _plan[_planIndex].Substring(6);

                        if (arg == "off")
                        {
                            world.RemoveItem(chairSerial, true);
                        }
                        else
                        {
                            var chair = world.GetOrCreateItem(chairSerial);

                            // T9 S10: a dev-only position write outside the funnel (no packet places a local item), exempt
                            // from CUO_FUNNEL_CHECK by scope like the teleport's
                            using (FunnelCheck.DevWrite())
                            {
                                chair.X = world.Player.X;
                                chair.Y = world.Player.Y;
                                chair.Z = world.Player.Z;
                            }

                            world.Writer.SetLocalItemLook(chair, Convert.ToUInt16(arg, 16), chair.Hue);
                            chair.CheckGraphicChange();

                            using (FunnelCheck.DevWrite())
                            {
                                chair.SetInWorldTile(chair.X, chair.Y, chair.Z);
                            }

                            world.Ecs.Sync(chair);
                        }

                        Log.Info($"[bench] {_plan[_planIndex]} at {world.Player.X},{world.Player.Y},{world.Player.Z}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("water:"))
                    {
                        // the animated water option (AnimatedWaterEffect); Legacy builds its chunk meshes with the value at
                        // build time, so set it before going to the spot
                        if (Configuration.ProfileManager.CurrentProfile is { } waterProfile)
                        {
                            waterProfile.AnimatedWaterEffect = _plan[_planIndex] == "water:on";
                        }

                        Log.Info($"[bench] {_plan[_planIndex]}");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("outrange:") || _plan[_planIndex].StartsWith("range:"))
                    {
                        // outrange:on|off = the NoColorObjectsOutOfRange option; range:N = the client view range, as the
                        // server's 0xC8 sets it (local only)
                        if (_plan[_planIndex].StartsWith("outrange:"))
                        {
                            if (Configuration.ProfileManager.CurrentProfile is { } rangeProfile)
                            {
                                rangeProfile.NoColorObjectsOutOfRange = _plan[_planIndex] == "outrange:on";
                            }
                        }
                        else if (byte.TryParse(_plan[_planIndex].Substring(6), out byte range))
                        {
                            world.ClientViewRange = range;
                        }

                        Log.Info($"[bench] {_plan[_planIndex]} (view range {world.ClientViewRange}, out-of-range tint {Configuration.ProfileManager.CurrentProfile?.NoColorObjectsOutOfRange})");
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("shot:"))
                    {
                        if (!string.IsNullOrEmpty(_shots))
                        {
                            string renderer = game.GetGpuWorld() != null ? "gpu" : "legacy";
                            game.RequestWorldShot(System.IO.Path.Combine(_shots, $"{_plan[_planIndex].Substring(5)}_{renderer}.png"));
                        }

                        if (_textHover)
                        {
                            // the shot is taken on the next frame; release the scripted mouse a second later
                            _textHoverUntil = Math.Min(_textHoverUntil, now + sec);
                        }

                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("effects:"))
                    {
                        Game.BenchEffects.Spawn(world, _plan[_planIndex]);
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("effect:") || _plan[_planIndex].StartsWith("moving:"))
                    {
                        SpawnBenchEffect(world, _plan[_planIndex]);
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("ecsdump:"))
                    {
                        EcsInspector.Dump(world, _plan[_planIndex].Substring(8));
                        _planIndex++;
                        _stepAt = now + sec;

                        break;
                    }

                    if (_plan[_planIndex].StartsWith("say:"))
                    {
                        GameActions.Say(_plan[_planIndex].Substring(4));
                        Log.Info($"[bench] said {_plan[_planIndex].Substring(4)}");
                        _planIndex++;
                        _stepAt = now + sec * 4;

                        break;
                    }

                    ApplySize(game);

                    string[] p = _plan[_planIndex].Split(':');
                    string mode = p[1].Trim();
                    float zoom = p.Length > 2 ? float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : 1f;

                    if (gs != null)
                    {
                        gs.Camera.Zoom = zoom;
                    }

                    CheckerStep(null);
                    // walk / lswalk: every entry starts with the same leg. The direction used to carry over from the entry
                    // before, so arms in different plan positions walked the lane in a different phase (vmw-cost round 2:
                    // the middle arm of an off/on/onw triple saw another part of the large scene in each window)
                    _walkBack = false;
                    // the same for the other moving modes: travel/ltravel restart the route, glide its line, bwalk its leg parity
                    // and server-deny baseline
                    _travelIndex = 0;
                    _glideX = 0;
                    _bwalkLegs = 0;
                    _bwalkDenies = -1;

                    if (world.Player != null && world.Player.Pathfinder.AutoWalking)
                    {
                        world.Player.Pathfinder.StopAutoWalk();
                    }

                    GameActions.Say(mode == "bwalk" ? "[go 1495 1528" : mode == "lswalk" || mode == "lsreinit" || mode == "lsgumpopen" ? "[go 5156 2150" : mode == "travel" || mode == "walk" || mode == "bodies" || mode == "equip" || mode == "equipsrv" || mode == "ltravel" || mode == "glide" || mode == "reinit" || mode == "reinitrt" || mode == "ui" || mode == "gumpopen" ? "[go 1495 1629" : $"[go {mode}");
                    _step = 2;
                    _stepAt = now + sec * 8;

                    break;

                case 2:
                    LogSize(game);

                    if (!_noShot)
                    {
                        game.TakeScreenshot();
                    }

                    if (!string.IsNullOrEmpty(_shots))
                    {
                        string renderer = game.GetGpuWorld() != null ? "gpu" : "legacy";
                        game.RequestWorldShot(System.IO.Path.Combine(_shots, $"{_plan[_planIndex].Split(':')[0].Trim()}_{renderer}.png"));
                    }

                    Log.Info($"[bench] {_plan[_planIndex]} at {world.Player.X},{world.Player.Y},{world.Player.Z} zoom {gs?.Camera.Zoom:0.0}, mobiles {world.Mobiles.Count}, items {world.Items.Count}; measuring");
                    _windowsAtStart = ClassicUO.FrameStats.WindowsReported;

                    if (_lightFramesScene > 0)
                    {
                        Game.Scenes.LightFrameLog.Start(_lightFramesScene);
                    }

                    _travelAt = now;
                    _planStart = now;
                    _planFrames = 0;
                    _appliesAtStart = Renderer.UltimaBatcher2D.EffectApplies;
                    _presentsAtStart = game.PresentedFrameCount;
                    _planMode = _plan[_planIndex].Split(':')[1].Trim(); // read every measured frame: split once
                    _stepAt = now + sec * 5 * _planWindows;

                    if (FrameStats)
                    {
                        ClassicUO.FrameStats.StartWindow(_plan[_planIndex].Split(':')[0].Trim());
                    }

                    _step = 4;

                    break;
            }
        }
    }
}
#else
namespace ClassicUO
{
    // the release build's DevBench: never enabled, so FrameStats and every bench hook stay off.
    internal static class DevBench
    {
        public static readonly bool FrameStats = false;

        public static bool Enabled => false;

        public static void Update(GameController game)
        {
        }
    }
}
#endif
