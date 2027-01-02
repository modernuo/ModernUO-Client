// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MUOC.Configuration.Json;
using Microsoft.Xna.Framework;

namespace MUOC.Configuration
{
    [JsonSourceGenerationOptions(WriteIndented = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(Settings), GenerationMode = JsonSourceGenerationMode.Metadata)]
    sealed partial class SettingsJsonContext : JsonSerializerContext
    {
        // horrible fix: https://github.com/ClassicUO/ClassicUO/issues/1663
        public static SettingsJsonContext RealDefault { get; } = new SettingsJsonContext(
            new JsonSerializerOptions()
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
    }

    internal sealed class Settings : IJsonOnDeserializing
    {
        [JsonPropertyName("render_group_metadata")] public bool RenderGroupMetadata { get; set; }
        [JsonPropertyName("cot_gradient_shader")] public bool CotGradientShader { get; set; } = true;
        [JsonPropertyName("render_metadata")] public bool RenderMetadata { get; set; }
        // High-only Custom opt-in; default off until separate visual and budget acceptance.
        [JsonPropertyName("render_animation_phase")] public bool RenderAnimationPhase { get; set; }

#if MUOC_DEVTOOLS
        [JsonPropertyName("replay_schedule")] public bool ReplaySchedule { get; set; }
#endif

        public const string SETTINGS_FILENAME = "settings.json";
        public const int CurrentSettingsVersion = 3;

        [JsonPropertyName("settings_version")] public int SettingsVersion { get; set; } = CurrentSettingsVersion;

        // New objects carry the current version; files without a version predate all migrations.
        void IJsonOnDeserializing.OnDeserializing()
        {
            SettingsVersion = 0;

            // A saved file keeps what it says: a tier key it lacks reads off, as before the Medium default for new installs.
            foreach (GraphicsTiers.Row row in GraphicsTiers.Rows)
            {
                row.Set(this, false);
            }
        }

        // New installs start on the Medium graphics preset (owner 2026-11-23); the preset is not saved, it is read back from the rows.
        public Settings() => GraphicsTiers.Apply(this, QualityTier.Medium);

        internal bool Migrate()
        {
            if (SettingsVersion >= CurrentSettingsVersion)
                return false;

            // Every file is saved with all its keys, so a switch that was off by default is stored as false. Each step applies
            // the new defaults once; a later explicit choice is kept.
            if (SettingsVersion < 1)
            {
                PresentAtDisplayRate = true;
            }

            if (SettingsVersion < 2)
            {
                CotGradientShader = true;
                CotGradientMeshOutside = true;
                EffectPool = true;
                LegacyInstancedSprites = true;
                LegacyFlushLazy = true;
            }

            // owner 2027-01-01: on for everyone but the Low preset, which leaves them off for slow computers
            if (SettingsVersion < 3 && GraphicsTiers.Detect(this) != QualityTier.Low)
            {
                LightOcclusion = true;
                LightBatch = true;
            }

            SettingsVersion = CurrentSettingsVersion;
            return true;
        }

        public static Settings GlobalSettings = new Settings();
        public static string CustomSettingsFilepath = null;


        [JsonPropertyName("username")] public string Username { get; set; } = string.Empty;

        [JsonPropertyName("password")] public string Password { get; set; } = string.Empty;

        [JsonPropertyName("ip")] public string IP { get; set; } = "127.0.0.1";

        [JsonPropertyName("port"), JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] public ushort Port { get; set; } = 2593;

        /**
         * Ignores the login servers relay packet, connects back with the settings IP
         */
        [JsonPropertyName("ignore_relay_ip")] public bool IgnoreRelayIp { get; set; } = false;

        [JsonPropertyName("ultimaonlinedirectory")] public string UltimaOnlineDirectory { get; set; } = "";

        [JsonPropertyName("profilespath")] public string ProfilesPath { get; set; } = string.Empty;

        [JsonPropertyName("clientversion")] public string ClientVersion { get; set; } = string.Empty;

        [JsonPropertyName("lang")] public string Language { get; set; } = "";

        [JsonPropertyName("lastservernum")] public ushort LastServerNum { get; set; } = 1;

        [JsonPropertyName("last_server_name")] public string LastServerName { get; set; } = string.Empty;

        // 0 = uncapped
        [JsonPropertyName("fps")] public int FPS { get; set; } = 0;

        // On for a new settings.json (owner, 2026-11-19); a saved "vsync": false is kept.
        [JsonPropertyName("vsync")] public bool VSync { get; set; } = true;

        [JsonPropertyName("screen_scale")] public float ScreenScale { get; set; } = 1f;

        [JsonConverter(typeof(NullablePoint2Converter))] [JsonPropertyName("window_position")] public Point? WindowPosition { get; set; }
        [JsonConverter(typeof(NullablePoint2Converter))] [JsonPropertyName("window_size")] public Point? WindowSize { get; set; }

        // The monitor the window opens on: an SDL display index (0-based) or a display name (or part of one); the -display
        // argument sets it. Empty: window_position alone decides. An index or name that matches nothing opens on the primary
        // (WindowPlacement).
        [JsonPropertyName("window_display")] public string WindowDisplay { get; set; }

        [JsonPropertyName("is_win_maximized")] public bool IsWindowMaximized { get; set; } = true;

        [JsonPropertyName("saveaccount")] public bool SaveAccount { get; set; }

        [JsonPropertyName("autologin")] public bool AutoLogin { get; set; }

        [JsonPropertyName("reconnect")] public bool Reconnect { get; set; }

        [JsonPropertyName("reconnect_time")] public int ReconnectTime { get; set; } = 1;

        [JsonPropertyName("login_music")] public bool LoginMusic { get; set; } = true;

        [JsonPropertyName("login_music_volume")] public int LoginMusicVolume { get; set; } = 70;

        [JsonPropertyName("run_mouse_in_separate_thread")]
        public bool RunMouseInASeparateThread { get; set; } = true;

        [JsonPropertyName("force_driver")] public byte ForceDriver { get; set; }

        // Folder of the converted asset pack; empty = "pack" next to the client, else in the UO directory.
        [JsonPropertyName("pack")] public string PackDirectory { get; set; }

        // The world renderer setting: "auto" (default: Gpu when the machine supports it, else Legacy), "gpu" (forced: no
        // Gpu world = error and exit) or "compatibility" ("legacy" also accepted; forced). Saved; the Options menu writes it. -worldrenderer overrides it for one run without saving
        // (WorldRendererOverride). RendererSelection decides at startup; WorldRenderer below is the result.
        [JsonPropertyName("world_renderer")] public string WorldRendererSetting { get; set; } = "auto";

        // gpu_art_starvation: grow the Gpu art array within the tier allowance, else fall back to Legacy, retry Gpu later.
        // Default off until its GPU proving gates pass (checker MUOC_GPU_ART_STARVATION_CHECK).
        [JsonPropertyName("gpu_art_starvation")] public bool GpuArtStarvation { get; set; }

        // gpu_page_steps: start page arrays small and grow in steps (dev override MUOC_GPU_PAGE_STEPS=1|0).
        // Default off; MUOC_GPU_GROW=0 wins. Leaves art unchanged under gpu_art_starvation; animations still step.
        [JsonPropertyName("gpu_page_steps")] public bool GpuPageSteps { get; set; }

        // gpu_force_point: the Gpu world samples with the point sampler at every scale instead of sharp-bilinear (a diagnostic
        // for tile grid lines; logged in [render-info], GameControllerRenderInfo). Default off.
        [JsonPropertyName("gpu_force_point")] public bool GpuForcePoint { get; set; }

        // Preserve Legacy's full shadow source quad and inset point samples. Default off pending owner visual review;
        // MUOC_GPU_SHADOW_SOURCE_CHECK compares the old and new source mappings.
        [JsonPropertyName("gpu_shadow_source_parity")] public bool GpuShadowSourceParity { get; set; }

        [JsonPropertyName("gpu_tie_order_explicit")] public bool GpuTieOrderExplicit { get; set; }

        /// <summary>-worldrenderer auto|gpu|legacy: this run only, never saved.</summary>
        [JsonIgnore] public static string WorldRendererOverride { get; set; }

        // The world renderer this session uses: "gpu" (Uo.Render on FNA3D's SDL_GPU device) or "legacy" (the FNA batcher).
        // Set once at startup by RendererSelection (never mid-session for players); dev builds (MUOC_DEVTOOLS) can switch it at
        // runtime (-worldrenderer command, DevBench world:/flip:/pick). Not saved.
        [JsonIgnore] public string WorldRenderer { get; set; } = "gpu";

        [JsonIgnore] public bool UseGpuWorldRenderer => string.Equals(WorldRenderer, "gpu", StringComparison.OrdinalIgnoreCase);


        // B8: the UI pass records its draws and leaves the UI targets untouched when they match the last frame's exactly; the
        // cursor goes over a kept copy of the UI (GameController.DrawUiCached). Off = the UI drawn every frame.
        [JsonPropertyName("ui_gump_dirty")] public bool UiGumpDirty { get; set; }
        // a text control keeps the glyph quads of its last draw and reuses them while its layout, atlas, width, font, style,
        // hue and cell are unchanged. MUOC_TEXT_QUAD_CHECK=1 compares them with a fresh build. Default off.
        [JsonPropertyName("text_quad_cache")] public bool TextQuadCache { get; set; }

        // A minimized window skips world prepare, draw and present (GameController.Update); packets, update and audio keep running.
        // Not an ECS path, so there is no MUOC_*_CHECK checker: nothing old to compare against, the draw is simply not run.
        // Default on (owner decision): a minimized window shows nothing, and several clients run at once.
        [JsonPropertyName("skip_draw_when_minimized")] public bool SkipDrawWhenMinimized { get; set; } = true;

        // An inactive (ReduceFPSWhenInactive) or minimized client sleeps 12 ms instead of 1 ms on frames that skip draw, so its
        // Update, input poll and packet drain run about 80 times a second instead of up to 1,000. A packet waits at most one
        // sleep. Not measured yet, so default off.
        [JsonPropertyName("throttle_update_when_inactive")] public bool ThrottleUpdateWhenInactive { get; set; }

        // M1: uncapped, vsync off, without inactive FPS reduction: skip Draw and Present until the display's next deadline.
        // Explicit FPS caps and inactive/minimized policies keep precedence. Unknown refresh uses the original path.
        [JsonPropertyName("present_at_display_rate")] public bool PresentAtDisplayRate { get; set; } = true;

        // vsync-poc: with vsync on (fps 0, window active, event loop) the display-rate schedule and present on change run as
        // for vsync off: unchanged frames skip Draw and Present and the loop waits for the next change instead of blocking in
        // Present every vblank. Off: vsync draws every tick. MUOC_VSYNC_PRESENT_CHECK logs the presents it skips. Default on after
        // a quiet-machine timing pass (quiet idle CPU 55-90 -> 9-19 ms/s, ping RTT p50 5.9 -> 0.12 ms, both renderers).
        [JsonPropertyName("vsync_present_on_change")] public bool VsyncPresentOnChange { get; set; } = true;

        // vsync_mailbox: vsync on presents in mailbox mode where FNA3D's SDL_GPU driver and the window support it (no tearing, no
        // queued frames; Present does not block), else in normal vsync. The display-rate schedule and present on change run as
        // for vsync off, and frames start at a fixed point of the monitor's refresh (RefreshLock), because presents that only
        // match the refresh rate drift against the scanout and show a frame twice or skip one. Where the refresh time is not
        // known (not Windows, monitors at different rates) the schedule runs unlocked. The Options menu shows the mode in
        // force. MUOC_MAILBOX_LOCK=0 turns the lock off and MUOC_PRESENT_MARKER=1 marks frames for research/vblank-probe in
        // developer builds. Default off; meant for the high graphics tiers.
        [JsonPropertyName("vsync_mailbox")] public bool VsyncMailbox { get; set; } = false;

        // present_rate_multiple: presents per monitor refresh while something moves, where Present does not wait for the vblank
        // (vsync_mailbox, or vsync off). Above 1, more frames than the monitor shows are drawn so that a fresh one is always
        // ready; whole numbers only, a fraction would show uneven steps. Weather alone does not count as motion, and a still
        // screen presents on change. MUOC_MOTION_RATE_CHECK logs the extra draws. 1 to 4, default 1. Replaced
        // motion_above_display_rate (3).
        [JsonPropertyName("present_rate_multiple")] public int PresentRateMultiple
        {
            get => _presentRateMultiple;
            set => _presentRateMultiple = Math.Clamp(value, 1, MUOC.Loop.LoopTiming.MaxPresentRateMultiple);
        }

        private int _presentRateMultiple = 1;

        // The event loop (GameController.EventLoopWait; Windows, and Linux with event_loop_linux) waits between frames for the socket, window messages, a wake
        // or the next deadline. This is its longest wait without an Update, for timers the loop does not track (macros,
        // audio streaming). 16 ms keeps Update at 60 Hz or more; a larger value saves wake-ups on idle clients.
        [JsonPropertyName("event_loop_max_wait_ms")] public int EventLoopMaxWaitMs { get; set; } = 16;

        // loop-idle: the event loop gathers the non-visual work Update polls (LoopDue: use queue, delayed click, music refill,
        // driver waits, the ping; input held, a macro, pending decodes and OPL requests keep the cadence above) and, when none
        // of it polls, waits until the next known deadline, at most event_loop_idle_max_wait_ms, instead of at most
        // event_loop_max_wait_ms. Out of game the cadence above stays. MUOC_LOOP_IDLE_CHECK reports deadlines served late. Off:
        // unchanged. Default on after a quiet-machine timing pass (quiet idle loops/s 63 -> 7, CPU about halved on Gpu; ping
        // unchanged within ~20 us; busy and walking unchanged).
        [JsonPropertyName("event_loop_idle_wait")] public bool EventLoopIdleWait { get; set; } = true;

        [JsonPropertyName("event_loop_idle_max_wait_ms")] public int EventLoopIdleMaxWaitMs { get; set; } = 250;

        // gpu-popin-2: a frame presented with a missing sprite or chunk while a load is pending (Gpu: the view was not ready
        // or held; Legacy: decodes pending) is followed by a present as soon as a worker load completes (AssetWake: art,
        // texmap, gump and animation decodes, Gpu page loads and chunk bakes wake the event-loop wait and count as a visual
        // change), with a fallback deadline (AssetWake.FallbackMs). MUOC_ASSET_WAKE_CHECK=1 counts completed loads still
        // missing and presents later than one display interval after a completion. MUOC_ASSET_READY_WAKE=1|0 overrides it
        // in developer builds. Default off.
        [JsonPropertyName("asset_ready_wake")] public bool AssetReadyWake { get; set; }

        // gpu-popin-2: while the player moves, one chunk ring beyond the draw range on the side it moves to is requested
        // ahead: the client's chunk loads (Map.RequestRing, after the visible chunks, inside the chunk budget) and the Gpu
        // world's static art pages (WorldRenderer.PrefetchRing, only while no visible page waits, at most 2 pages a frame;
        // the page LRU keeps its layer budget). Counted by the [popin] chunk_pages/client_queued counters.
        // MUOC_CHUNK_RING_PREFETCH=1|0 overrides it in developer builds. Default off.
        [JsonPropertyName("chunk_ring_prefetch")] public bool ChunkRingPrefetch { get; set; }

        // Keep the last world/light pair while this frame's draw requests still await CPU chunk publication.
        // Default off until land_ready correctness and allocation acceptance.
        [JsonPropertyName("land_ready")] public bool LandReady { get; set; }

        // gpu-popin-2: the WorldWriter operations that place a mobile or item, change a body, graphic or hue, or equip,
        // request the new look's assets on packet arrival (LookPrefetch: the animation direction the draw will use, then
        // the action's other directions on Gpu; mount and equipment; an item's art), at most 16 objects an Update, objects
        // beyond the view range skipped. MUOC_LOOK_PREFETCH_CHECK=1 measures packet-to-complete-draw latency per kind in both
        // states. MUOC_ASSET_PREFETCH_ON_PACKET=1|0 overrides it in developer builds. Default off.
        [JsonPropertyName("asset_prefetch_on_packet")] public bool AssetPrefetchOnPacket { get; set; }

        // mount-fix (owner 2026-11-23: the horse left by a dismount fades in from invisible, a flash every cycle): on, a mobile
        // the server creates starts at alpha 0 and fades in (the upstream behaviour); off, it is drawn at its target alpha
        // from its first frame (full, or 0 above the max Z). Roof, max-Z, translucency and chunk-stream fades are unchanged;
        // items follow item_fade_in. MUOC_MOBILE_FADE_CHECK=1 counts mobiles first drawn below their target and the time until
        // they reach it; MUOC_MOBILE_FADE_IN=1|0 overrides the setting in developer builds. Default off (owner 2026-11-23: the
        // dismount flash); on is kept as an option, its fade timed by fade_time_based.
        [JsonPropertyName("mobile_fade_in")] public bool MobileFadeIn { get; set; }

        // mount-fix (owner 2026-11-23, low priority): mobile_fade_in for items. On: an item the server places in the world starts
        // at alpha 0 and fades in (the upstream behaviour); off, it is drawn at its target alpha from its first frame. Roof, max-Z
        // and chunk-stream fades are unchanged. MUOC_ITEM_FADE_IN=1|0 overrides the setting in developer builds. Default off in
        // every tier (owner 2026-11-24: on is kept as an option to try; it costs walking frames up to 0.16 ms at p95).
        [JsonPropertyName("item_fade_in")] public bool ItemFadeIn { get; set; }

        // mount-fix: object fades (roof, max Z, new objects) catch up the 20 ms steps a long frame missed in every pacing
        // mode, so a fade takes the same ~220 ms at any frame rate; before, only display-paced drawing caught up and an
        // unpaced 12 fps frame took one step (~917 ms). MUOC_FADE_TIME_BASED=1|0 overrides it in developer builds. Default on
        // (owner 2026-11-23): mobile_fade_in stays an option, so its timing has to be right.
        [JsonPropertyName("fade_time_based")] public bool FadeTimeBased { get; set; } = true;

        // mount-fix (owner 2026-11-23: a mobile entering the scene fidgets at once, a crowd in sync): on, a new mobile's
        // record starts with its idle due (IdleDue 0), so its first client-side idle plays on its first update (the upstream
        // behaviour); off, its first idle is drawn at the steady-state residual of the idle delay (0-60 s, mean 23.3 s, Mobile.FirstIdleDue). Later idles are
        // unchanged. MUOC_IDLE_ON_SPAWN=1|0 overrides it in developer builds. Default off (owner 2026-11-23, after quiet timing showed no cost).
        [JsonPropertyName("idle_on_spawn")] public bool IdleOnSpawn { get; set; }

        // light-edges (owner 2026-11-21: trees, roofs and other tall art beside the view popped in whole): the sprite margin.
        // The walk reaches the objects whose art reaches the view from beside it (the chunks' recorded overhang,
        // Chunk.StaticOver*). Its light part is chunk_lights since round 6c. MUOC_VIEW_MARGIN_CHECK=1 logs sprites reaching the
        // view that the walk did not draw; MUOC_VIEW_MARGIN=1|0 overrides the setting in developer builds. Default off.
        [JsonPropertyName("view_margin")] public bool ViewMargin { get; set; }

        [JsonPropertyName("chunk_light_cache")] public bool ChunkLightCache { get; set; }

        // vm-legacy: with view_margin on, the Legacy walk leaves out the chunk-mesh sprites (land, statics, multi pieces) of
        // the margin whose quad misses the view: they would be submitted and drawn off screen (the margin's tiles are walked
        // for the few tall sprites that reach the view). MUOC_VIEW_MARGIN_CHECK=1 also tests every sprite it leaves out against
        // the object's own art box; MUOC_VIEW_MARGIN_CULL=1|0 overrides the setting in developer builds. Default off.
        [JsonPropertyName("view_margin_cull")] public bool ViewMarginCull { get; set; }

        // vm-walk: with view_margin on, the walk visits a margin tile only when an object on it can reach the
        // view (tall or wide statics and multi pieces, stretched land rising past the walk's slack, any dynamic: Chunk.ReachCells
        // and the dynamic index), and processes only the margin objects whose box meets the view (mobiles, corpses and effects
        // always). MUOC_VIEW_MARGIN_WALK_CHECK=1 compares it with the full margin walk; MUOC_VIEW_MARGIN_WALK=1|0 overrides the
        // setting in developer builds. Default off.
        [JsonPropertyName("view_margin_walk")] public bool ViewMarginWalk { get; set; }

        // vm-body (with view_margin): each mobile is tested against the view grown by its own body's reach (its frames,
        // shadow, mount and equipment from the pack's animation index, capped at 320 beside, 300 above and 200 below) instead
        // of the fixed 160/260 px, so humans keep a small margin, large bodies are drawn from further out, and frames reaching
        // below their anchor get a top band. MUOC_VIEW_MARGIN_BODY_CHECK=1 flags a mobile it leaves out that the fixed margin or
        // its current frame would have drawn; MUOC_VIEW_MARGIN_BODY=1|0 overrides the setting in developer builds. Default off.
        [JsonPropertyName("view_margin_body")] public bool ViewMarginBody { get; set; }

        // light-edges: a surface glow's halo (a lit window's beam: light_alpha_fade's class, lightclass.bin, else the
        // emitter's tiledata Wall/Window flags) is not drawn where another static, multi piece or ground item in front of its
        // source covers the source's light point, nor past wall pieces facing away from a lit wall source, so lit windows on a
        // far wall no longer glow through the near wall. Its own emitter, objects on its own tile, translucent tiles, floors
        // and mobiles do not hide it. Radial lights (lamps, candles, torches, fire fields, mobiles' lights) are never masked:
        // the light map multiplies the frame, so they light the objects in front of them (round 7, Luna 1005 513 -30; folded
        // in 2026-11-22). Per masked light, the occluders' drawn sprites go into the light target's stencil
        // (GameSceneLightOcclusion, LightOcclusion.Masks). Both renderers. MUOC_LIGHT_OCCLUSION_CHECK=1 compares the occluders
        // found with a scan of every tile of the drawn chunks and logs any radial light drawn masked; MUOC_LIGHT_OCCLUSION=1|0
        // overrides the setting in developer builds. A Medium tier feature (owner 2026-11-24; with its cache and bake it costs
        // ~0.31 ms at its worst scene, inside Medium's budget): on for a new install through the
        // Medium preset, and switched on once in an older file that is not on the Low preset (settings_version 3).
        [JsonPropertyName("light_occlusion")] public bool LightOcclusion { get; set; }

        // light_occlusion_cache (with light_occlusion): each surface glow keeps the objects its occluder search found able to
        // hide it (in front, not above, an occluder by tiledata), relative to its source, and later frames test only those
        // with the full occluder test, until a chunk the search reached changes (Chunk.OccluderVersion), the light's source or
        // target changes, or the drawn chunks change (LightOcclusionCache). Same occluders as the full search.
        // MUOC_LIGHT_OCCLUSION_CACHE_CHECK=1 runs the full search next to every cached one and logs each difference;
        // MUOC_LIGHT_OCCLUSION_CACHE=1|0 overrides the setting in developer builds. Default on: it only acts with light_occlusion
        // and only saves time (batch-1123, owner 2026-11-23).
        [JsonPropertyName("light_occlusion_cache")] public bool LightOcclusionCache { get; set; } = true;

        // light_occlusion_bake (with light_occlusion, light_occlusion_cache and light_batch): a masked surface glow is drawn once
        // with its occluders cut out into a slot of a 1024 x 1024 atlas (8 MB with its stencil) at the light target's scale and
        // sub-pixel phase, and later frames draw the slot as one plain quad, all baked glows in one batch; re-baked when its
        // light, scale, phase or occluders change. Not with light_alpha_fade's dithered masks or occluders the circle of
        // transparency reaches (LightOcclusionBake). MUOC_LIGHT_OCC_BAKE_CHECK=1 compares the light target with a pass without
        // bakes once a second; MUOC_LIGHT_OCCLUSION_BAKE=1|0 overrides the setting in developer builds. Default on: it only acts with light_occlusion
        // and saves 0.01-0.25 ms against the cache alone (batch-1123, owner 2026-11-23).
        [JsonPropertyName("light_occlusion_bake")] public bool LightOcclusionBake { get; set; } = true;

        // light_occlusion_bake_world_phase (with light_occlusion_bake): a baked glow's key holds the sub-pixel phase of the light's
        // world pixel at the current scale instead of the frame matrix's float phase, whose rounding changes with every camera
        // move at a fractional zoom and re-baked every glow each frame while walking (LightBakeWorldPhase). The camera keeps the
        // world on whole pixels, so the bake is still drawn at the light's own phase. MUOC_LIGHT_OCC_BAKE_CHECK counts the
        // re-bakes the frame phase would have made; MUOC_LIGHT_OCC_BAKE_WORLD_PHASE=1|0 overrides the setting in developer
        // builds. Default on with light_occlusion_bake (owner 2026-11-23).
        [JsonPropertyName("light_occlusion_bake_world_phase")] public bool LightOcclusionBakeWorldPhase { get; set; } = true;

        // light-edges round 6b: a surface glow (a lit window's beam: the light shape's class in the pack's lightclass.bin,
        // else the emitter's tiledata Wall/Window flags) is drawn at its emitter's drawn alpha (circle of transparency, roof
        // fade), so hidden walls leave no floating glows; radial glows (lamps, torches) keep full light. With light_occlusion
        // on, occluder masks are dithered to their drawn alpha instead of cut at 128 (LightAlphaFade). Both renderers.
        // MUOC_LIGHT_ALPHA_FADE_CHECK=1 compares with the unfaded path; MUOC_LIGHT_ALPHA_FADE=1|0 overrides the setting in
        // developer builds. Default off.
        [JsonPropertyName("light_alpha_fade")] public bool LightAlphaFade { get; set; }

        // light-edges round 6c (owner 2026-11-22: zoomed out with every light in range drawn, the light pass lagged): a
        // light farther from the player than light_range_tiles (0 = auto: just past the zoom-1 view plus
        // the largest halo) is dropped, fading over its last 2 tiles, and at most light_budget lights are kept (the ranked
        // list's best), the lowest-ranked 16 fading by rank (LightRange). Both renderers. MUOC_LIGHT_RANGE_CHECK=1 checks the
        // kept, dropped and faded lights against the rule; MUOC_LIGHT_RANGE=1|0 overrides the setting in developer builds.
        // Default off.
        [JsonPropertyName("light_range")] public bool LightRange { get; set; }

        [JsonPropertyName("light_range_tiles")] public int LightRangeTiles { get; set; }

        [JsonPropertyName("light_budget")] public int LightBudget { get; set; } = MUOC.Game.Scenes.LightRange.DefaultBudget;

        // light-edges round 6c: with light_occlusion on, the light pass collects every light's occluders first, draws the
        // lights with none in one batch without the stencil, then the occluded ones with their masks as before (additive
        // blending: the same light target). Both renderers. MUOC_LIGHT_BATCH_CHECK=1 renders the per-light path beside it once
        // a second and compares the light targets pixel by pixel; MUOC_LIGHT_BATCH=1|0 overrides the setting in developer
        // builds. Medium tier, with light_occlusion.
        [JsonPropertyName("light_batch")] public bool LightBatch { get; set; }

        // Legacy renderer: world pass sprites (RenderLists' world lists, with the world pass's own text and gumps) go up as 44-byte instances
        // expanded in the vertex shader instead of 192-byte quads; the UI pass stays on quads. Pixel-identical by construction. MUOC_LEGACY_INSTANCED_CHECK=1 builds
        // the quad beside every instance and compares the bytes; MUOC_LEGACY_INSTANCED=1|0 overrides the setting in developer builds. Default on.
        [JsonPropertyName("legacy_instanced_sprites")] public bool LegacyInstancedSprites { get; set; } = true;
        [JsonPropertyName("legacy_chunk_items")] public bool LegacyChunkItems { get; set; }

        // Legacy renderer, instance flushes (LegacyFlush, Batcher2D.LazyPass.cs). legacy_flush_lazy: the instanced technique stays
        // applied after an instance flush until a quad, mesh or direct draw needs the other one, so back-to-back instance flushes
        // skip the restore, the re-apply and the quad stream bind. legacy_small_flush: an instance flush of at most this many
        // sprites, drawn while the normal technique is applied, goes up as the same quads instead (0: off). Same draws and
        // pixels. MUOC_LEGACY_FLUSH_CHECK=1 checks the applied pass at every draw; MUOC_LEGACY_FLUSH_LAZY=1|0 and
        // MUOC_LEGACY_SMALL_FLUSH=<n> override the settings in developer builds. Default on, 0.
        [JsonPropertyName("legacy_flush_lazy")] public bool LegacyFlushLazy { get; set; } = true;
        // clamped on load and on every write, so the replay inventory's non-negative shape holds whatever the file says
        [JsonPropertyName("legacy_small_flush")] public int LegacySmallFlush
        {
            get => _legacySmallFlush;
            set => _legacySmallFlush = MUOC.Game.Scenes.LegacyFlush.Clamp(value);
        }

        private int _legacySmallFlush;

        // worldmap-audit P-1: with the world map open, the event loop polls at event_loop_max_wait_ms only while a map image
        // loads (task running or image not yet uploaded); otherwise the gump's work is deadlines (the 250 ms party/guild
        // query, the 1 s stale-entity prune) and packets and input wake it as before. Off: an open map keeps the loop at the
        // event_loop_max_wait_ms cadence (perf-opportunities "World map gump open keeps the 16 ms loop cadence").
        // MUOC_WORLDMAP_IDLE_CHECK reports map state that changed after an idle wait it was not planned for, and late map work;
        // MUOC_WORLDMAP_IDLE_LOOP=1|0 overrides the setting in developer builds. Default off.
        [JsonPropertyName("worldmap_idle_loop")] public bool WorldMapIdleLoop { get; set; }

        // world_map_tiles: the world map is drawn from 512 x 512 tiles built in the background for the part on screen
        // (MapTileStore), instead of one texture of the whole facet from a PNG cache. Zoomed out it shows averaged, gently
        // sharpened levels. Textures: at most 16 MB up to a 1000 x 800 map, growing to 32 MB at 2560 x 1440. Read when the
        // map opens or changes facet; MUOC_WORLD_MAP_TILES=1|0 overrides it in developer builds,
        // MUOC_WORLD_MAP_TILES_CHECK=1 compares each 1:1 tile with the old image.
        // Default off.
        [JsonPropertyName("world_map_tiles")] public bool WorldMapTiles { get; set; }

        // world_map_ground_textures: with world_map_tiles, a zoom of 2 or more shows the land's own textures, 2 to 8 pixels a
        // cell (GroundDetail), instead of enlarged cells of one colour; statics keep their one colour. Averaged textures stay
        // in memory: 336 bytes for each land texture seen, about 1 MB for all of them. Read when the map opens;
        // MUOC_WORLD_MAP_GROUND_TEXTURES=1|0 overrides it in developer builds. Default on.
        [JsonPropertyName("world_map_ground_textures")] public bool WorldMapGroundTextures { get; set; } = true;

        // loop-linux: the event loop on Linux, waiting in epoll (LinuxEpollLoopWaiter: socket, wake eventfd, timerfd deadline,
        // X11/Wayland display fd, SDL event watch) instead of the legacy loop's Sleep(1) and spin. Read once at startup; the
        // log names the waiter ("main loop: Event (epoll-x11)"). Off: Linux runs the legacy loop. No effect on other OSes.
        [JsonPropertyName("event_loop_linux")] public bool EventLoopLinux { get; set; }

        // loop-macos: the event loop on macOS (MacLoopWaiter: SDL's Cocoa wait, ended by a kqueue over the socket and the
        // cross-thread wake through a main run-loop source). Off: macOS runs the legacy loop, as before. MUOC_EVENT_LOOP_MACOS=1|0
        // overrides it in developer builds. Windows ignores it.
        [JsonPropertyName("event_loop_macos")] public bool EventLoopMacOS { get; set; }

        // fna-removal phase 2: the window, the event pump and the frame loop are ours (SdlGameHost) instead of those of FNA's
        // Game (FnaGameHost); FNA still draws. Read once at startup; the log says "window host: own" or "window host: FNA".
        // MUOC_OWN_WINDOW=1|0 overrides it in developer builds.
        [JsonPropertyName("own_window")] public bool OwnWindow { get; set; }

        // fna-removal phases 3 and 5: what draws. "fna" (default), "gles": OpenGL ES 3.0 of our own (GlesHost), "sdlgpu": SDL_GPU
        // of our own (SdlGpuHost; Direct3D 12, then Vulkan; Metal on macOS), or "auto": the first of these that starts. All need
        // own_window, and gles also world_renderer "compatibility"; otherwise, or if the drivers refuse, FNA starts, with a
        // message unless it is "auto". force_driver 2 leaves only Vulkan to "sdlgpu" and "auto", and 1 only OpenGL ES to "auto".
        // vsync_mailbox has no effect with OpenGL ES. Read once at startup (RendererSelection.ChooseBackend and Steps); the log
        // says "graphics backend: ...". MUOC_GRAPHICS_BACKEND=fna|gles|sdlgpu|auto overrides it in developer builds.
        [JsonPropertyName("graphics_backend")] public string GraphicsBackend { get; set; } = "fna";

        // performance_log: a "[perf]" line in the log each minute (frame times, memory, collections, Gpu pages), one for each very
        // slow frame, and the settings that are not the defaults (PerformanceLog). For reports of testers; in every build. Read
        // once at startup. Default off.
        [JsonPropertyName("performance_log")] public bool PerformanceLog { get; set; }

        // fna-removal phase 6: after a loss of the graphics device (a driver reset, or work that SDL_GPU refused) the client makes a
        // new one on a new window and goes on (GameController.RecreateDevice, DeviceRecreateRule). Off: it stays connected and
        // draws nothing until it is closed. With graphics_backend "gles" and "sdlgpu". What was in the textures
        // is made again. Read at each loss; the log lines begin with "[device-lost]".
        [JsonPropertyName("device_recreate")] public bool DeviceRecreate { get; set; }

        // fna-removal: sound plays through SDL3's audio streams (SdlSoundOutput) instead of FNA's FAudio (FnaSoundOutput), which
        // is then not started. Read once at startup; the log says "sound output: SDL" or "sound output: FNA". Default off.
        [JsonPropertyName("sdl_audio")] public bool SdlAudio { get; set; }

        // perf-4: the static art of a container's contents and of the paperdoll's equipment slots decodes on the art workers
        // before the gump builds its item controls (ContentsArt: a request when an item goes into an open container, a
        // bounded batch wait in ContainerGump/PaperDollGump.UpdateContents) instead of one main-thread decode per sprite.
        // Read at every use (MUOC_ART_CONTAINER_PREFETCH=1|0 overrides it in developer builds). Default off.
        [JsonPropertyName("art_container_prefetch")] public bool ArtContainerPrefetch { get; set; }

        // buffer-pools: gump worker decodes are counted in their own 32 MiB decode budget (DecodeBudget.Gumps) and wait for
        // room there, so a burst of large gumps cannot hold an unbounded amount of pooled pixels, and UI decodes never wait
        // behind world decodes. Off: gump decodes are not counted, as before. Read at startup (MUOC_GUMP_DECODE_BUDGET=1|0
        // overrides it in developer builds); MUOC_GUMP_BUDGET_CHECK=1 compares held and admitted bytes. Default off.
        [JsonPropertyName("gump_decode_budget")] public bool GumpDecodeBudget { get; set; }

        // gump-system G3: server gumps (0xB0/0xDD) parse their layout in one pass over the string into token ranges (GumpLayout)
        // and build the controls by entry kind, instead of two tokenizer passes that make a string per token and a list per
        // entry. Read at every open; MUOC_GUMP_LAYOUT_V2=1|0 overrides it in developer builds, MUOC_GUMP_LAYOUT_CHECK=1 compares
        // each parse and built tree with the old path. Default off.
        [JsonPropertyName("gump_layout_v2")] public bool GumpLayoutV2 { get; set; }

        // gump-system G4 (needs gump_layout_v2): the parsed layouts of the last 32 server gumps by (gump id, layout), so a resend
        // of the same layout skips the parse. Read at every open; MUOC_GUMP_LAYOUT_CACHE=1|0 overrides it in developer builds;
        // MUOC_GUMP_LAYOUT_CHECK=1 checks every hit against the old tokenizer. Default off.
        [JsonPropertyName("gump_layout_cache")] public bool GumpLayoutCache { get; set; }

        // gump-system Q1 (b) (needs gump_layout_v2): a server gump resent with the open gump's layout keeps its controls and
        // only the text lines that changed are patched in; typed text, checkbox/radio states, html scroll and the page survive
        // the refresh (a text entry whose own line changed takes the server's value). Off: the gump is rebuilt, as before.
        // Read at every open; MUOC_GUMP_RESEND_PATCH=1|0 overrides it in developer builds, MUOC_GUMP_RESEND_CHECK=1 compares
        // each patched gump with an old-path rebuild. Default off.
        [JsonPropertyName("gump_resend_patch")] public bool GumpResendPatch { get; set; }

        // pa-itemprep: the world fill's item branch reads the graphic and the flags from the item's packed ItemDrawRow (one
        // record lookup) instead of the Graphic and Flags getters (ItemPrep). MUOC_ITEM_PREP_ROWS=1|0 overrides it in developer
        // builds, MUOC_ITEM_PREP_CHECK=1 checks it. Default off.
        [JsonPropertyName("item_prep_rows")] public bool ItemPrepRows { get; set; }

        // pa-itemprep: an art item's pick test rejects a mouse outside every box its pack sprite can be tested in before it
        // looks up the stored draw offset (ItemPick). MUOC_ITEM_PICK_EARLY_REJECT=1|0 overrides it in developer builds,
        // MUOC_ITEM_PICK_CHECK=1 checks it. Default off.
        [JsonPropertyName("item_pick_early_reject")] public bool ItemPickEarlyReject { get; set; }


        // anim-count: while the Gpu world renderer draws, the animation advance reads a mobile's frame count from the pack's
        // animation tables (AnimFrameCount) instead of the Legacy frame cache, which decodes and uploads the direction into the
        // RGBA8 anim atlas that the Gpu world never samples (Legacy keeps the cache read). Read once at startup
        // (MUOC_ANIM_FRAME_COUNT_TABLES=1|0 overrides it in developer builds; MUOC_ANIM_FRAME_COUNT_CHECK=1 compares both counts
        // at every call). Default off.
        [JsonPropertyName("anim_frame_count_tables")] public bool AnimFrameCountTables { get; set; }

        // cache-lru: the Legacy animation atlas (RGBA8 pages, 64 MiB each) frees its least recently used pages above a byte
        // budget that grows a page on thrash while memory allows and shrinks after minutes without (sooner when unfocused);
        // evicted directions load again on use (AnimAtlasLru). Read once at startup (MUOC_ANIM_LRU=1|0 and the
        // MUOC_ANIM_LRU_* sizes override it in developer builds; MUOC_ANIM_LRU_CHECK=1 checks reloads and freed pages).
        // Default off: the atlas only grows.
        [JsonPropertyName("anim_atlas_lru")] public bool AnimAtlasLru { get; set; }

        // atlas-lru: the Art, Gump, Texmap, Light and font glyph atlases free their least recently used pages above a
        // budget per atlas, with anim_atlas_lru's policy (AtlasLruSetup); evicted sprites load again on use, and the glyph
        // caches drop the entries of a freed page (bounds the coloured-glyph cache). Read once at startup (MUOC_ATLAS_LRU=1|0
        // and the MUOC_ATLAS_LRU_* sizes override it in developer builds; MUOC_ATLAS_LRU_CHECK=1 checks reloads and draws).
        // Default on (owner, 2026-12-14): off, the atlases only grow for the whole session.
        [JsonPropertyName("atlas_lru")] public bool AtlasLru { get; set; } = true;

        // shared-tables: cliloc tables are read in place from read-only memory every instance shares (SharedTableCache):
        // a raw record straight from the pack file, a compressed one from a per-user cache file it is decompressed into
        // once (keyed by the pack's manifest hash), instead of a heap copy per process. Read once at startup
        // (MUOC_SHARED_CLILOC=1|0 overrides it in developer builds; MUOC_SHARED_CLILOC_CHECK=1 compares every lookup with the
        // heap path's). Default off.
        [JsonPropertyName("shared_cliloc")] public bool SharedCliloc { get; set; }

        // art_layout_cache: art is read from the client's own copy of the pack's art pages, laid out in id order again
        // (ArtLayoutCache). A pack updated in place keeps new art on its newest pages, which adds art pages to a screen. The
        // copy is built in the background, only for a pack that needs it, and used from the next start on; the pack is not
        // changed. Read once at startup (MUOC_ART_LAYOUT_CACHE=1|0 overrides it in developer builds; MUOC_ART_LAYOUT_CHECK=1
        // compares every decoded sprite with the pack's). Default off.
        [JsonPropertyName("art_layout_cache")] public bool ArtLayoutCache { get; set; }

        // opl-spread: property-list requests (0xD6) leave at this many serials per second from a queue ordered hovered/gump
        // first, then by distance from the player (OplRequestQueue), and requests for removed objects are dropped. 0 = off:
        // one list, 15 per frame. Read once at startup (MUOC_OPL_REQUEST_BUDGET=<n> overrides it in developer builds;
        // MUOC_OPL_SPREAD_CHECK=1 checks every send against the requests). Default off.
        [JsonPropertyName("opl_request_budget")] public int OplRequestBudget { get; set; }

        // clip-1: the world walk skips only an object over its max Z instead of ending the tile's walk there (the tile list is
        // in PriorityZ order, not PriorityZ + height, so the old rule dropped lower objects after a tall one). Read at every
        // cut (MUOC_WALK_MAXZ=1|0 overrides it and MUOC_WALK_MAXZ_CHECK=1 compares the drawn set with the old walk's, in
        // developer builds; WalkMaxZ). Default off.
        [JsonPropertyName("walk_maxz_continue")] public bool WalkMaxZContinue { get; set; }

        // clip-2: per-pixel geometric depth by shape class instead of one depth key per sprite (feet and large bodies
        // through walls; Game/Scenes/DepthModel). Both renderers (Legacy since clip-4). MUOC_DEPTH_MODEL=1|0 overrides it in developer
        // builds. Default off.
        [JsonPropertyName("depth_model")] public bool DepthModel { get; set; }

        // Independent land q-surface; all world sprites keep their existing object depth keys.
        [JsonPropertyName("land_surface_clip")] public bool LandSurfaceClip { get; set; }

        // A mobile under a water surface (a wet static above its z on its tile) is drawn submerged: with depth_model, wet flats
        // drop 0.1 tile sums instead of FlatDrop's 1.5 (the waterline at the true height); without it, the mobile's strips all
        // take + 1 (no floating feet under the V-cut). Game/Scenes/WetSurfaceDepth. MUOC_WET_SURFACE_DEPTH=1|0 overrides it and
        // MUOC_WET_DEPTH_CHECK=1 logs the mobiles under a wet surface, in developer builds. Default off.
        [JsonPropertyName("wet_surface_depth")] public bool WetSurfaceDepth { get; set; }

        // Depth key mode (depth_model off): a mobile's strips below its anchor row (feet, robe hem, hooves) are capped just behind
        // a wall ahead of it (one or two diagonals, its height holding the mobile's z, its in-front half over the strip), so they
        // no longer show on the wall's face. Game/Scenes/MobileWallOrder. MUOC_MOBILE_WALL_ORDER=1|0 overrides it and
        // MUOC_MOBILE_WALL_ORDER_CHECK=1 logs every strip it moves, in developer builds. Default off.
        [JsonPropertyName("mobile_wall_order")] public bool MobileWallOrder { get; set; }

        // Depth key mode: the rows of a mobile's strip below its anchor that stay on its own tile's diamond take + 0.75 instead
        // of + 2, so they draw under a mobile one diagonal ahead (a horse's hooves no longer show through a player standing
        // south of it) and still over the land and statics there. Game/Scenes/MobileStripOrder. MUOC_MOBILE_STRIP_ORDER=1|0
        // overrides it and MUOC_MOBILE_STRIP_CHECK=1 compares every split with the old add, in developer builds. Default off.
        [JsonPropertyName("mobile_strip_order")] public bool MobileStripOrder { get; set; }
        [JsonPropertyName("effect_mobile_order")] public bool EffectMobileOrder { get; set; }

        // Of two objects under the cursor, the one drawn in front is selected: they are compared by their drawn depth there
        // (a mobile's and an item's strips and adds from their extract's records, the + 0.5 of land, statics and art) instead
        // of the bare base key. Game/Scenes/PickDrawnOrder. MUOC_PICK_DRAWN_ORDER=1|0 overrides it and MUOC_PICK_ORDER_CHECK=1
        // logs the picks the two compares choose differently, in developer builds. Default off.
        [JsonPropertyName("pick_drawn_order")] public bool PickDrawnOrder { get; set; }

        // Objects of equal depth keep one order whatever else is in the view and whenever they arrived: see-through sprites
        // win against opaque ones in every frame, not only while an effect shows, and a tile's floor items lie under its
        // symbols and rugs. Game/Scenes/StableTieOrder. MUOC_STABLE_TIE_ORDER=1|0 overrides it in developer builds. Default off.
        [JsonPropertyName("stable_tie_order")] public bool StableTieOrder { get; set; }

        // A server that sets character list flag 0x10000 gets the pack's alternate season art (the "New Legacy" trees), in both
        // renderers; what blocks is season_blocking. Game/Managers/SeasonalGraphics. In developer builds MUOC_SEASONAL_GRAPHICS=1|0
        // overrides it, =force also acts as if the flag were set, and MUOC_SEASONAL_GRAPHICS_CHECK=1 compares every answer with
        // the old path. Default on: without the flag, or without the art in the pack, nothing changes.
        [JsonPropertyName("seasonal_graphics")] public bool SeasonalGraphics { get; set; } = true;

        // What blocks, and the graphic a static is targeted with. "season": what the season shows, as in the EA client and
        // ModernUO; "map": what is on the map, for servers that do not know the season (UOAlive, ServUO). Does not change what
        // is drawn. Game/Managers/SeasonBlocking. MUOC_SEASON_BLOCKING=season|map overrides it in developer builds.
        [JsonPropertyName("season_blocking")] public string SeasonBlocking { get; set; } = "season";

        // Winter as ClassicUO draws it: dead plants and snow, on what the newer season art leaves as it is, or without that art
        // on everything. Only a look. Off: as in the EA client. In Options, so no developer override.
        [JsonPropertyName("classicuo_winter")] public bool ClassicUOWinter { get; set; } = true;

        // step_drain: a non-local mobile's step lasts its learned server pace (never longer than the table time; faster
        // only when the pace is clearly faster), with a bounded drain of a real backlog, instead of the table time and the
        // "mounted when steps are queued" guess (Game/Ecs/StepDrain). MUOC_STEP_DRAIN=1|0 overrides it and
        // MUOC_STEP_DRAIN_CHECK=1 compares the old timing with the new, in developer builds. Default off.
        [JsonPropertyName("step_drain")] public bool StepDrain { get; set; }

        // step_pace_slow (with step_drain on): a mobile whose learned pace is slower than the table time walks each step
        // over that pace (at most StepDrain.SLOW_MAX_MS) with its walk frames slowed to match, instead of finishing the tile
        // at the table time and standing until the next move restarts the walk at frame 0. MUOC_STEP_PACE_SLOW=1|0 overrides
        // it and MUOC_STEP_PACE_SLOW_CHECK=1 logs the old and new duration of every step that differs, in developer builds.
        // Default off.
        [JsonPropertyName("step_pace_slow")] public bool StepPaceSlow { get; set; }

        // effect_pool: the effects a world drops (duration, arrival, range, clear) are reused for the next effect packets
        // instead of allocating one per packet (EffectPool; 2 s quarantine, 256 per kind). MUOC_EFFECT_POOL=1|0 overrides it in
        // developer builds. Default on.
        [JsonPropertyName("effect_pool")] public bool EffectPool { get; set; } = true;

        // cot_gradient_mesh_outside: under Legacy with the Gradient circle of transparency, a meshed static or multi piece
        // outside the circle (gradient alpha 255) stays an opaque chunk-mesh sprite instead of going to the per-object
        // transparent list, so that list holds the pieces inside the circle, not every CoT-eligible wall in view.
        // MUOC_COT_MESH_OUTSIDE_CHECK=1 compares each routing with the old path's alpha, in developer builds. Default on.
        [JsonPropertyName("cot_gradient_mesh_outside")] public bool CotGradientMeshOutside { get; set; } = true;

        // mobile_reentry_step: a mobile removed at the edge of range (range sweep or 0x1D) less than ReentryStep.WINDOW_MS ago
        // that comes back one tile from where it was is created on that old tile and walks the step in, instead of appearing
        // on the new tile (Game/Ecs/ReentryStep). MUOC_REENTRY_STEP=1|0 overrides it and MUOC_REENTRY_STEP_CHECK=1 logs every
        // return with the old placement and the new, in developer builds. Default off.
        [JsonPropertyName("mobile_reentry_step")] public bool MobileReentryStep { get; set; }

        // span_reader (net-rework step 2): packets are read with ModernUO's SpanReader and built with its SpanWriter instead of
        // StackDataReader / StackDataWriter (Network/NetReader, NetWriter, SpanBuffers). A packet a handler reads past its end
        // then ends the connection, logged with its bytes. Read once at startup (MUOC_SPAN_READER=1|0 overrides it and
        // MUOC_SPAN_READER_CHECK=1 runs both readers and writers and logs differences, in developer builds). Default on
        // (2026-11-21: per-packet and pipe tests pass unchanged in both states; the old path stays for a while).
        [JsonPropertyName("span_reader")] public bool SpanReader { get; set; } = true;

        // net_ring (net-rework step 3): received bytes are decoded into a double-mapped ring per connection and framed and read
        // in place; sends go through a bounded ring that ends the connection when the socket takes nothing for 5 s
        // (Network/NetRing, NetRings). Read once at startup (MUOC_NET_RING=1|0 overrides it and MUOC_NET_RING_CHECK=1 frames
        // every slice with the CircularBuffer path too and logs differences, in developer builds). A platform that cannot map
        // the ring keeps the CircularBuffer path (one log line). Default off.
        [JsonPropertyName("net_ring")] public bool NetRing { get; set; }

        // text_string_cache: server Cp1252 strings are decoded through a bounded cache keyed by their bytes (1024 sets x 2
        // ways, strings up to 64 bytes), so repeated names and lines allocate nothing (Game/TextStringCache). MUOC_TEXT_STRING_CACHE=1|0
        // overrides it and MUOC_TEXT_CACHE_CHECK=1 compares every cached string with a fresh decode, in developer builds.
        // Default on (2026-11-20: 85.6 % hit rate, ~166 KiB per tour not allocated, ~45 KiB held per client, at most ~0.3 MB).
        [JsonPropertyName("text_string_cache")] public bool TextStringCache { get; set; } = true;

        [JsonPropertyName("encryption")] public byte Encryption { get; set; }

        [JsonPropertyName("files_override")] public string OverrideFile { get; set; }

        // pack_signature: what the start does with a pack whose manifest.sig is missing, damaged, wrong or by a key that
        // pack_keys does not list: "off" (the file is not opened), "warn" (the client starts and says so) or "require" (the
        // client does not start). An unknown word counts as warn. Read once at startup (Game/PackTrust). Default off.
        [JsonPropertyName("pack_signature")] public string PackSignatureSetting { get; set; } = "off";

        // The fingerprints (p256:<64 hex>) of the keys a pack signature is trusted from, shipped by a shard's launcher or
        // download. Nothing adds to it by itself. Used when pack_signature is not off.
        [JsonPropertyName("pack_keys")] public string[] PackKeys { get; set; } = [];

        // Answer a shard that asks which pack the client runs (the manifest's hash and the state of the file check).
        // Default off.
        [JsonPropertyName("pack_report")] public bool PackReport { get; set; }

        // loose_files: false, the client reads nothing from files_override, the UO folder or beside the client (Clilocs.txt,
        // Sounds/, the text and def tables); the pack's own loose/ folder is still read. For a shard's closed client, with
        // pack_signature require; independent of it. Read once at startup. Default on.
        [JsonPropertyName("loose_files")] public bool LooseFiles { get; set; } = true;

        public static string GetSettingsFilepath()
        {
            if (CustomSettingsFilepath != null)
            {
                if (Path.IsPathRooted(CustomSettingsFilepath))
                {
                    return CustomSettingsFilepath;
                }

                return Path.Combine(CUOEnviroment.ExecutablePath, CustomSettingsFilepath);
            }

            return Path.Combine(CUOEnviroment.ExecutablePath, SETTINGS_FILENAME);
        }


        /// <summary>
        /// The language preference as configured (settings.json or -language; "" when unset), or null before the language
        /// is chosen. <see cref="Language"/> then holds the effective language of this run (the preference when it is
        /// available, else the OS's choice); <see cref="Save"/> writes this preference unchanged, so a language chosen
        /// from the OS is never saved and a preference that is unavailable this run is kept for the next.
        /// </summary>
        internal static string ConfiguredLanguage;

        /// <summary>The languages of the pack, for the options; empty before <see cref="ApplyLanguage"/>.</summary>
        internal static IReadOnlyCollection<string> AvailableLanguages = Array.Empty<string>();

        /// <summary>
        /// Startup: chooses the effective language from <paramref name="configured"/> and the available cliloc languages
        /// (<paramref name="choose"/> is <see cref="OsLanguage.Select"/>), keeping the preference for <see cref="Save"/>.
        /// </summary>
        internal static void ApplyLanguage(Settings settings, IReadOnlyCollection<string> available, Func<string, IReadOnlyCollection<string>, string> choose)
        {
            ConfiguredLanguage = settings.Language ?? string.Empty;
            settings.Language = choose(ConfiguredLanguage, available);
            AvailableLanguages = available ?? Array.Empty<string>();
        }

        /// <summary>
        /// The options: saves another language preference ("" follows the system). This run keeps its language, as the
        /// texts are loaded once at the start.
        /// </summary>
        internal void ChooseLanguage(string code)
        {
            ConfiguredLanguage = code;
            Save();
        }

        /// <summary>Test seam, null in production: called before every save.</summary>
        internal static Action Saving;

        public void Save()
        {
            Saving?.Invoke();

            // Make a copy of the settings object that we will use in the saving process
            var json = JsonSerializer.Serialize(this, SettingsJsonContext.RealDefault.Settings);
            var settingsToSave = JsonSerializer.Deserialize(json, SettingsJsonContext.RealDefault.Settings);

            // Make sure we don't save username and password if `saveaccount` flag is not set
            // NOTE: Even if we pass username and password via command-line arguments they won't be saved
            if (!settingsToSave.SaveAccount)
            {
                settingsToSave.Username = string.Empty;
                settingsToSave.Password = string.Empty;
            }

            settingsToSave.ProfilesPath = string.Empty;

            // The configured language, not this run's effective one: a language chosen from the OS stays unset (the next
            // run follows the OS again), and a preference that is unavailable now is kept
            if (ConfiguredLanguage != null)
            {
                settingsToSave.Language = ConfiguredLanguage;
            }

            // NOTE: We can do any other settings clean-ups here before we save them

            ConfigurationResolver.Save(settingsToSave, GetSettingsFilepath(), SettingsJsonContext.RealDefault.Settings);
        }
    }
}
