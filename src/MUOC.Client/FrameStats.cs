using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using MUOC.Game.Managers;
using MUOC.Game.UI.Controls;
using MUOC.Renderer;
using MUOC.Utility.Logging;

namespace MUOC
{
    internal enum FramePhase
    {
        Pump,
        Packets,
        SceneUpdate,
        WorldMobiles,
        WorldItems,
        WorldEffectsText,
        WorldEcs,
        SceneUpdateRest,
        UiUpdate,
        UpdateOther,
        Update,
        DrawSetup,
        Lights,
        WorldPrepare,
        PrepSetup,
        PrepWalk,
        PrepGpuMasks,
        PrepHidden,
        PrepFoliageFinish,
        PrepText,
        PrepCaptureMulti,
        PrepCaptureStatic,
        PrepCaptureItem,
        PrepCaptureMobile,
        PrepCaptureOther,
        PrepItemCache,
        PrepCaptureCached,
        PrepRest,
        WalkLand,
        WalkStatic,
        WalkUnmeshed,
        WalkDynamic,
        WalkPosition,
        WalkPick,
        WalkOverride,
        WalkLight,
        WalkFoliage,
        BareWalk,
        WorldDraw,
        SceneDrawUi,
        UiDraw,
        Cursor,
        Composite,
        DrawOther,
        Draw,
        BatcherGpuCalls,
        Present,
        Frame,
        // inside the UI pass (scene DrawUI, UIManager.Draw, cursor): the gump tree walk queueing render lists, and the
        // batcher's FNA time spent on the UI target
        UiTraverse,
        UiFna,
        UiPass,
        // E6: inside world draw, the effects list captured into the world pass
        WorldDrawEffects,
        UiCacheRecord,
        UiCacheCompare,
        // Inclusive chunk loop; band masks and the existing walk/mask/hidden phases are nested within it.
        FillLoop,
        PrepBandMasks,
        PrepZBand,
        ChunkLights,
        GpuSettle,
        // Light searches run in Lights; wall resolution can run during prepare (Gpu) or draw (Legacy).
        LightSearch,
        MwoResolve,
        MwoScan,
        Count
    }

    internal enum FrameCounter
    {
        Items,
        Mobiles,
        Gumps,
        RenderListEntries,
        Flushes,
        DrawCalls,
        AllocBytes,
        GpuInstances,
        GpuDynamic,
        GpuOverrides,
        GpuDrawCalls,
        // world prepare: incremented during the frame, cleared after it
        Tiles,
        Objects,
        PrepareFullRuns,
        PrepareReuseHits,
        BakedLand,
        BakedStatics,
        Unmeshed,
        Dynamic,
        PickTests,
        OverrideCalls,
        HiddenTiles,
        Lights,
        Foliage,
        CaptureMultis,
        CaptureStatics,
        CaptureItems,
        CaptureMobiles,
        CaptureOther,
        GpuMaskRebuilds,
        GpuSkipActive,
        GpuFullTiles,
        GpuWalkTiles,
        GpuEdgeTiles,
        GpuPickTiles,
        // W4 ground-item cache: chunks re-extracted, tiles and items served from it, served tiles walked after a change
        ItemCacheBuilds,
        ItemCacheTiles,
        ItemCacheItems,
        ItemCacheFallbacks,
        // E7: items walked alone on served tiles (animated, corpses, fading...)
        ItemCacheWalked,
        // E6: effects walked alone on served tiles
        ItemCacheFx,
        // map loading (Map.UpdateLoading, MapLoader prefetch): chunks loaded and the time they took, chunks queued at the
        // end of the frame, time the main thread waited for a region decode, regions decoded on the main thread, prefetches
        ChunkLoads,
        ChunkLoadUs,
        // bytes allocated inside chunk loads, collections that started inside one and their pause (Map.LoadChunk)
        ChunkAlloc,
        ChunkGcs,
        ChunkGcUs,
        // map land and statics reused by chunk loads, and retired by evictions (MapObjectRecycler)
        ChunkReused,
        ChunkRetired,
        // bytes allocated by UpdateLoading's mesh builds, chunks allocated because the chunk pool was empty
        ChunkMeshAlloc,
        ChunkNew,
        ChunkMeshUs,
        ChunkQueue,
        RegionWaitUs,
        RegionSyncLoads,
        RegionPrefetches,
        // first-sight art (Art and Texmap): decodes on the main thread (a lookup that had to decode) and their time, worker
        // decodes uploaded and the upload time, worker decodes still pending at the end of the frame
        ArtSyncLoads,
        ArtSyncUs,
        ArtAsyncUploads,
        ArtUploadUs,
        ArtPending,
        // ground items and multi components placed on the map whose art was requested from the workers (FirstSightArt)
        ArtObjectRequests,
        // art lookups that uploaded a finished worker decode instead of decoding again (Art.FrameReadyTakes; 0 without
        // MUOC_DEVTOOLS)
        ArtReadyTakes,
        // first-sight gumps (Renderer.Gumps.Gump): main-thread decodes and their time, worker decodes uploaded and the upload
        // time, worker decodes still pending
        GumpSyncLoads,
        GumpSyncUs,
        GumpAsyncUploads,
        GumpUploadUs,
        GumpPending,
        // the UI pass: batcher flushes and draw calls into the UI targets; B8: 1 when the gumps (cache) target was reused, 1 when
        // the UI target was left untouched too
        UiFlushes,
        UiDrawCalls,
        UiCached,
        UiUntouched,
        // ui_border_bake: back-buffer pixels baked into the border this frame (0: copied as it was)
        UiBorderBakePx,
        // E6: effects in the world's effects list this frame
        Effects,
        // L1 network drain: bytes the socket had ready when the frame drained it, raw bytes read, 4 KB slices read, packets dispatched
        NetAvail,
        NetBytes,
        NetSlices,
        NetPackets,
        // worker decodes in flight (art, texmaps, animation directions; DecodeBudget): the most KiB held at once during the frame,
        // and the requests waiting for budget at the end of the frame
        DecodeInflightKb,
        DecodeWaiting,
        // perf-10 (MUOC_DEVTOOLS only): FindItemByLayer calls on mobiles, and validations of a mobile's WornCache
        // (WorldState.Worn)
        FindByLayer,
        WornChecks,
        // perf-11 (MUOC_DEVTOOLS only): scans of an item's (a corpse's) contents for its child on a layer (WorldState.ChildByLayer
        // and the corpse layer table's builds), and the Items.Get lookups those scans make
        ChildLayerScans,
        ChildLayerGets,
        // evloop-1: main-loop iterations (Update calls) and sleeps or waits since the last drawn frame
        LoopTicks,
        LoopWaits,
        FillListFullRuns,
        FillListReuseHits, // zero at M5 base: no FillGameObjectList reuse path exists yet
        GumpsWalked,
        GumpsReplayed,
        UiVerticesGenerated,
        FnaUploadCalls,
        FnaUploadBytes,
        GlyphQuadsBuilt,
        GlyphQuadsReused,
        GlyphQuads,
        PrepareRuns,
        // text-walk (MUOC_DEVTOOLS only): the world text list as TextRenderer.Draw walks it: nodes, live ones (unexpired, with
        // content), expired ones, ones with no content (destroyed or empty text), ones drawn, and nodes the forward walks
        // (Update, ProcessWorldText(true), Draw) visited in the frame
        TextNodes,
        TextLive,
        TextExpired,
        TextNoContent,
        TextDrawn,
        TextFwdNodes,
        // of the expired ones: owned by a mobile, by an item, by anything else (static, land, none)
        TextExpMobile,
        TextExpItem,
        TextExpOther,
        // ui-walks: controls visited per frame by UIManager.Update (Control.Update), the keyboard-focus search, the hit test and the draw traversal
        UiUpdateVisits,
        UiKeyboardVisits,
        UiHitVisits,
        UiDrawVisits,
        // light_occlusion: lights drawn masked, their occluder sprites, the light pass's batcher flushes and draw calls, and the
        // time the occluder search and the masked draws took (us)
        LightsMasked,
        LightOccluders,
        LightFlushes,
        LightDrawCalls,
        LightSearchUs,
        LightMaskUs,
        // light_occlusion_cache: searches served from cached occluder candidates, and searches that rebuilt an entry
        LoCacheHits,
        LoCacheMisses,
        // light_occlusion_bake: masked glows baked into the atlas this pass, and glows drawn from it
        LoBakes,
        LoBakeDraws,
        // light_occlusion_bake: bakes of glows baked before (key changed or atlas started over), this pass and over the last second
        LoRebakes,
        LoRebakesPerSecond,
        // mobile_wall_order (MUOC_DEVTOOLS only): full scans, tiles and objects they walked, scans served from a mobile's scan
        // cache, scans that found no cap-relevant tile around the mobile (the shared empty scan)
        MwoScans,
        MwoTiles,
        MwoObjects,
        MwoCacheHits,
        MwoEmpty,
        // MobileFrameCache: selections reused and run, Gpu instance recordings and Legacy recordings made this frame
        MobSelectHits,
        MobSelectMisses,
        MobEmitMisses,
        MobLegacyMisses,
        // bytes the session timeline's own work allocated this frame (formatting a window's slow-frame dump); left out of alloc_bytes and alloc_per_frame
        StatsSelfAlloc,
        // drains this frame that stopped at a cap with data still queued on the socket: by the byte cap, the packet cap, the time
        // cap, and the bytes waiting after it (how often a busy scene chunks packet processing)
        NetCapBytes,
        NetCapPackets,
        NetCapTime,
        NetCapWaiting,
        // vm-legacy (view_margin, Legacy walk): chunk-mesh sprites with their anchor in the margin, those of them whose quad
        // misses the view (left out under view_margin_cull), and render-list entries with their anchor in the margin
        VmMarginMesh,
        VmMarginCulled,
        VmMarginList,
        // vm-walk (view_margin_walk, both renderers): margin tiles of the walk's mask left out (or that would be, switch off, with MUOC_VIEW_MARGIN_WHATIF=1),
        // margin objects of walked tiles left out by their box
        VmRingTilesSkipped,
        VmRingObjectsSkipped,
        // vm-body (view_margin_body): mobiles of the walk left out by their body's reach (or that would be, switch off, with MUOC_VIEW_MARGIN_WHATIF=1)
        VmBodyMobilesSkipped,
        // zband (per-chunk Z band): chunks given chunk-level work by the fill, tiles in the walk's and the hidden pass's bands,
        // and walked objects culled by their anchor's y
        FillChunks,
        WalkBandTiles,
        HiddenBandTiles,
        CullY,
        // legacy-sprite-split: batcher sprites by world object kind (RenderLists.SpriteKind), all batcher sprites uploaded,
        // and Legacy chunk-mesh upload bytes (builds, alpha/hue re-uploads, visible indices)
        LegSprLand,
        LegSprStatic,
        LegSprItem,
        LegSprCorpse,
        LegSprMobile,
        LegSprEffect,
        LegSprOther,
        LegSprTotal,
        MeshBuildBytes,
        MeshAlphaBytes,
        MeshIndexBytes,
        LegObjLand,
        LegObjStatic,
        LegObjItem,
        LegObjCorpse,
        LegObjMobile,
        LegObjEffect,
        LegObjOther,
        // legacy_instanced_sprites: sprites uploaded as instances and as quads, flushes forced by a path change, instance bytes uploaded
        LegInstSprites,
        LegQuadSprites,
        LegPathSwitches,
        LegInstBytes,
        BandChunks,
        LoChunks,
        LoTiles,
        LoObjects,
        LoCandidates,
        LightSearchPasses,
        LightCandidateReads,
        LightUniqueCandidates,
        LightResultQueries,
        LightResultHits,
        LightMeasureOverflow,
        EmitterRebuilds,
        EmitterOverflows,
        EmitterVisitedBytes,
        ChunkLightChunks,
        ChunkLightTiles,
        ChunkLightObjects,
        GpuSettleChunks,
        GpuSettleTiles,
        GpuSettleObjects,
        GpuMaskTiles,
        GpuMaskObjects,
        LegResidentItems,
        LegResidentSprites,
        LegResidentRuns,
        LegResidentSlices,
        LegResidentUploadBytes,
        ArtRequiredPages,
        ArtRequiredKiB,
        ArtLiveKiB,
        ArtRetiringKiB,
        ArtAllowanceKiB,
        LandReadyCapReleases,
        // what the graphics device sent and could not skip (GfxCounters): applies of a program with its uniforms, program
        // changes, vertex buffer bindings. legacy_small_flush: the instance flushes (and sprites) sent to the quad path
        LegPassApplies,
        LegTechniqueSets,
        LegStreamBinds,
        LegSmallFlushes,
        LegSmallFlushSprites,
        // graphics_backend sdlgpu: submits of the frame, uploads and drawing (GfxHost.FrameSubmits); 0 on the other backends
        GpuSubmits,
        // 1: that frame was drawn apart and copied to the window (GfxHost.FrameCopied): the average is the share of such frames
        GpuCopiedFrames,
        Count
    }

    // Per-phase frame timing for MUOC_FRAMESTATS=1 (MUOC_FRAMESTATS_PHASES=0 keeps only the frame total, to measure hook overhead).
    internal static class FrameStats
    {
        public static readonly bool On = DevBench.FrameStats && (Diagnostics.On || Environment.GetEnvironmentVariable("MUOC_FRAMESTATS_PHASES") != "0");

        // MUOC_FRAMESTATS_PREP=1 (or the DevBench plan entry prepdetail:on) also splits the tile walk into exclusive buckets
        // (Walk*) and times a bare walk of the same tile lists. It takes a timestamp per bucket change, so it adds overhead:
        // compare its world prepare with a run without it.
        public static bool PrepDetail = On && Environment.GetEnvironmentVariable("MUOC_FRAMESTATS_PREP") == "1";

        // MUOC_FRAMESTATS_ALLOC=1 also brackets every Begin/End phase with the main thread's allocated bytes and reports each
        // phase's average B/frame ("alloc_phases"), to find a steady per-frame allocation without a trace (a NativeAOT
        // build has no EventPipe AllocationTick). Nested phases count in their parents too. Dev builds only.
#if MUOC_DEVTOOLS
        public static readonly bool AllocPhases = On && Environment.GetEnvironmentVariable("MUOC_FRAMESTATS_ALLOC") == "1";
#else
        public const bool AllocPhases = false;
#endif

        private const int CAPACITY = 1 << 15;
        private const int PHASES = (int)FramePhase.Count;
        private const int COUNTERS = (int)FrameCounter.Count;

        private static readonly string[] _phaseNames =
        {
            "event pump", "ParsePackets", "GameScene.Update", "  world: mobiles", "  world: items",
            "  world: effects+text", "  world: Ecs.Update", "  scene update rest", "UIManager.Update", "update other", "Update total",
            "draw setup", "lights", "world prepare", "  prep: setup", "  prep: tile walk", "  prep: gpu skip masks", "  prep: gpu hidden collect",
            "  prep: foliage+finish", "  prep: text entities", "  prep: capture multis", "  prep: capture statics",
            "  prep: capture items", "  prep: capture mobiles", "  prep: capture other", "  prep: item cache", "  prep: capture cached", "  prep: rest", "    walk: baked land",
            "    walk: baked statics", "    walk: unmeshed", "    walk: items/mob/fx", "    walk: screen pos", "    walk: picking",
            "    walk: override/mesh", "    walk: lights", "    walk: foliage check", "  (bare list walk)", "world draw", "scene DrawUI", "UIManager.Draw", "cursor", "RT composite",
            "draw other", "Draw total", "  batcher FNA calls", "Present", "frame",
            "  UI tree walk", "  UI batcher FNA", "UI pass total", "  world draw: effects", "UI cache record", "UI cache compare",
            "fill_loop", "prep_band_masks", "prep_zband", "chunk_lights", "gpu_settle", "light_search", "mwo_resolve", "mwo_scan"
        };

        private static readonly string[] _phaseKeys =
        {
            "pump", "packets", "scene_update", "world_mobiles", "world_items", "world_fx_text", "world_ecs", "scene_rest",
            "ui_update", "update_other", "update", "draw_setup", "lights", "world_prepare", "prep_setup", "prep_walk", "prep_gpu_masks", "prep_hidden",
            "prep_foliage_finish", "prep_text", "prep_cap_multi", "prep_cap_static", "prep_cap_item", "prep_cap_mobile", "prep_cap_other",
            "prep_item_cache", "prep_cap_cached", "prep_rest", "walk_land", "walk_static", "walk_unmeshed", "walk_dynamic", "walk_pos", "walk_pick", "walk_override", "walk_light",
            "walk_foliage", "bare_walk", "world_draw", "scene_draw_ui", "ui_draw",
            "cursor", "composite", "draw_other", "draw", "batcher_fna", "present", "frame",
            "ui_traverse", "ui_fna", "ui_pass", "draw_fx", "ui_cache_record", "ui_cache_compare",
            "fill_loop", "prep_band_masks", "prep_zband", "chunk_lights", "gpu_settle", "light_search", "mwo_resolve", "mwo_scan"
        };

        private static readonly string[] _counterKeys = { "items", "mobiles", "gumps", "render_list", "flushes", "draw_calls", "alloc_bytes", "gpu_instances", "gpu_dynamic",
            "gpu_overrides", "gpu_draw_calls", "tiles", "objects", "prepare_full_runs", "prepare_reuse_hits", "baked_land", "baked_statics", "unmeshed", "dynamic", "pick_tests",
            "override_calls", "hidden_tiles", "lights_added", "foliage", "cap_multis", "cap_statics", "cap_items", "cap_mobiles", "cap_other", "gpu_mask_rebuilds",
            "gpu_skip_active", "gpu_full_tiles", "gpu_walk_tiles", "gpu_edge_tiles", "gpu_pick_tiles",
            "item_cache_builds", "item_cache_tiles", "item_cache_items", "item_cache_fallbacks", "item_cache_walked", "item_cache_fx",
            "chunk_loads", "chunk_load_us", "chunk_alloc", "chunk_gc", "chunk_gc_us", "chunk_reused", "chunk_retired", "chunk_mesh_alloc", "chunk_new", "chunk_mesh_us", "chunk_queue", "region_wait_us", "region_sync", "region_prefetch",
            "art_sync", "art_sync_us", "art_async", "art_upload_us", "art_pending", "art_obj", "art_take",
            "gump_sync", "gump_sync_us", "gump_async", "gump_upload_us", "gump_pending",
            "ui_flushes", "ui_draw_calls", "ui_cached", "ui_untouched", "ui_border_bake_px", "effects",
            "net_avail", "net_bytes", "net_slices", "net_packets",
            "decode_inflight_kb", "decode_waiting", "find_by_layer", "worn_checks",
            "child_layer_scans", "child_layer_gets", "loop_ticks", "loop_waits",
            "fill_list_full_runs", "fill_list_reuse_hits", "gumps_walked", "gumps_replayed", "ui_vertices_generated",
            "fna_upload_calls", "fna_upload_bytes", "glyph_quads_built", "glyph_quads_reused", "glyph_quads", "prepare_runs",
            "text_nodes", "text_live", "text_expired", "text_nocontent", "text_drawn", "text_fwd_nodes",
            "text_exp_mobile", "text_exp_item", "text_exp_other",
            "ui_update_visits", "ui_keyboard_visits", "ui_hit_visits", "ui_draw_visits",
            "lights_masked", "light_occluders", "light_flushes", "light_draw_calls", "light_search_us", "light_mask_us",
            "lo_cache_hits", "lo_cache_misses", "lo_bakes", "lo_bake_draws", "lo_rebakes", "lo_rebakes_s",
            "mwo_scans", "mwo_tiles", "mwo_objects", "mwo_cache_hits", "mwo_empty",
            "mob_select_hits", "mob_select_misses", "mob_emit_misses", "mob_legacy_misses", "stats_self_alloc",
            "net_cap_bytes", "net_cap_packets", "net_cap_time", "net_cap_waiting",
            "vm_margin_mesh", "vm_margin_culled", "vm_margin_list", "vm_ring_tiles_skipped", "vm_ring_objects_skipped", "vm_body_mobiles_skipped",
            "fill_chunks", "walk_band_tiles", "hidden_band_tiles", "cull_y",
            "leg_spr_land", "leg_spr_static", "leg_spr_item", "leg_spr_corpse", "leg_spr_mobile", "leg_spr_effect", "leg_spr_other",
            "leg_spr_total", "mesh_build_bytes", "mesh_alpha_bytes", "mesh_index_bytes",
            "leg_obj_land", "leg_obj_static", "leg_obj_item", "leg_obj_corpse", "leg_obj_mobile", "leg_obj_effect", "leg_obj_other",
            "leg_inst_sprites", "leg_quad_sprites", "leg_path_switches", "leg_inst_bytes",
            "band_chunks", "lo_chunks", "lo_tiles", "lo_objects", "lo_candidates",
            "light_search_passes", "light_candidate_reads", "light_unique_candidates", "light_result_queries", "light_result_hits", "light_measure_overflow",
            "emitter_rebuilds", "emitter_overflows", "emitter_visited_bytes",
            "chunk_light_chunks", "chunk_light_tiles", "chunk_light_objects", "gpu_settle_chunks", "gpu_settle_tiles", "gpu_settle_objects", "gpu_mask_tiles", "gpu_mask_objects",
            "leg_resident_items", "leg_resident_sprites", "leg_resident_runs", "leg_resident_slices", "leg_resident_upload_bytes",
            "art_required_pages", "art_required_kib", "art_live_kib", "art_retiring_kib", "art_allowance_kib", "land_ready_cap_releases",
            "leg_pass_applies", "leg_technique_sets", "leg_stream_binds", "leg_small_flushes", "leg_small_flush_sprites", "gpu_submits", "gpu_copied_frames" };
#if MUOC_DEVTOOLS
        private static readonly DevTools.Diagnostics.Rendering.ArtDemandWindow _artWindow = new();

        [Conditional("MUOC_DEVTOOLS")]
        internal static void ArtDemandSample(int pages, long bytes, long liveBytes, long retiringBytes, long allowanceBytes, bool starved)
        {
            if (!On || !_recording) return;
            _artWindow.Record(pages, bytes, liveBytes, retiringBytes, starved);
            Set(FrameCounter.ArtRequiredPages, pages);
            Set(FrameCounter.ArtRequiredKiB, (int)Math.Min(int.MaxValue, bytes >> 10));
            Set(FrameCounter.ArtLiveKiB, (int)Math.Min(int.MaxValue, liveBytes >> 10));
            Set(FrameCounter.ArtRetiringKiB, (int)Math.Min(int.MaxValue, retiringBytes >> 10));
            Set(FrameCounter.ArtAllowanceKiB, (int)Math.Min(int.MaxValue, allowanceBytes >> 10));
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void ArtTransition(bool retry)
        {
            if (!On || !_recording) return;
            if (retry) _artWindow.Retries++; else _artWindow.Fallbacks++;
        }
#endif

        private static readonly long[] _start = new long[PHASES];
        private static readonly long[] _acc = new long[PHASES];
#if MUOC_DEVTOOLS
        // only with the allocation probe on (null otherwise)
        private static readonly long[] _allocStart = AllocPhases ? new long[PHASES] : null;
        private static readonly long[] _allocAcc = AllocPhases ? new long[PHASES] : null;
#endif
#if MUOC_DEVTOOLS
        private static int[] _cur = new int[COUNTERS];
        // Packet-side equipment readers count without running a frame. Detach their storage so replay
        // keeps useful counters without touching a live window or adding a scope check to every Inc.
        internal static Action IsolateReplayCounters()
        {
            int[] previous = _cur;
            _cur = new int[COUNTERS];
            return () => _cur = previous;
        }
#else
        private static readonly int[] _cur = new int[COUNTERS];
#endif
        private static readonly float[][] _phase = CreateArrays<float>(PHASES);
        private static readonly int[][] _counter = CreateArrays<int>(COUNTERS);
        private static readonly float[] _sortScratch = DevBench.FrameStats && !Diagnostics.On ? new float[CAPACITY] : null;
        private static readonly int[] _sortScratchI = DevBench.FrameStats && !Diagnostics.On ? new int[CAPACITY] : null;

        private static int _count;
        private static long _lastEnd, _windowStart, _endDrawStart, _allocThread, _allocTotalStart, _allocSelfWindow;
        private static long _pumpFrom;
        private static int _gc0, _gc1, _gc2;
        private static TimeSpan _pauseStart;
        private static bool _recording;
        private static string _tag = "";
        private static int _tagId;
        private static int _windowIndex;

        private static T[][] CreateArrays<T>(int n)
        {
            if (!DevBench.FrameStats || Diagnostics.On)
            {
                return Array.Empty<T[]>();
            }

            var a = new T[n][];

            for (int i = 0; i < n; i++)
            {
                a[i] = new T[CAPACITY];
            }

            return a;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Begin(FramePhase phase)
        {
            if (On)
            {
                long now = Stopwatch.GetTimestamp();
                _start[(int)phase] = now;
                if (phase == FramePhase.Update && _pumpFrom != 0)
                    _acc[(int)FramePhase.Pump] += now - _pumpFrom;
#if MUOC_DEVTOOLS
                if (AllocPhases)
                {
                    _allocStart[(int)phase] = GC.GetAllocatedBytesForCurrentThread();
                }
#endif
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void End(FramePhase phase)
        {
            if (On)
            {
                long now = Stopwatch.GetTimestamp();
                _acc[(int)phase] += now - _start[(int)phase];
                if (phase == FramePhase.Update) _pumpFrom = now;
#if MUOC_DEVTOOLS
                if (AllocPhases)
                {
                    _allocAcc[(int)phase] += GC.GetAllocatedBytesForCurrentThread() - _allocStart[(int)phase];
                }
#endif
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Set(FrameCounter counter, int value)
        {
            if (On)
            {
                _cur[(int)counter] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Stamp()
        {
            return On ? Stopwatch.GetTimestamp() : 0;
        }

        // Adds the time since `since` (a Stamp()) to phase and returns now.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long AddSince(FramePhase phase, long since)
        {
            if (On)
            {
                long now = Stopwatch.GetTimestamp();
                _acc[(int)phase] += now - since;

                return now;
            }

            return 0;
        }

        // Adds a Stopwatch tick count measured elsewhere (the batcher's FNA ticks) to phase.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void AddTicks(FramePhase phase, long ticks)
        {
            if (On)
            {
                _acc[(int)phase] += ticks;
            }
        }

        /// <summary>A network drain's cap result (<see cref="Network.NetClient.LastDrainCap"/>: 0 none, 1 bytes, 2 packets, 3 time) and
        /// the socket bytes still waiting after it.</summary>
        public static void NoteDrainCap(int cap, int waiting)
        {
            if (On && cap != 0)
            {
                _cur[(int)FrameCounter.NetCapBytes + cap - 1]++;
                _cur[(int)FrameCounter.NetCapWaiting] = waiting;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Inc(FrameCounter counter)
        {
            if (On)
            {
                _cur[(int)counter]++;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Add(FrameCounter counter, int value)
        {
            if (On)
            {
                _cur[(int)counter] += value;
            }
        }

        public static bool Detail
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => On && PrepDetail;
        }

        // Detail mode's exclusive walk buckets: charges the time since the last switch to the current bucket, makes `bucket`
        // current and returns the previous one (FramePhase.Count = none), so a nested duty can switch back.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FramePhase Enter(FramePhase bucket)
        {
            if (On && PrepDetail && bucket != _bucket)
            {
                return Switch(bucket);
            }

            return bucket;
        }

        public const FramePhase NoBucket = FramePhase.Count;
        private static FramePhase _bucket = NoBucket;
        private static long _bucketAt;

        private static FramePhase Switch(FramePhase bucket)
        {
            long now = Stopwatch.GetTimestamp();
            FramePhase prev = _bucket;

            if (prev != FramePhase.Count)
            {
                _acc[(int)prev] += now - _bucketAt;
            }

            _bucket = bucket;
            _bucketAt = now;
            _bucketEntries[(int)bucket]++;

            return prev;
        }

        // detail mode: switches into each bucket during the window, to subtract the timestamps' own cost
        private static readonly long[] _bucketEntries = new long[PHASES + 1];

        // Starts a measurement window; Window() ends it and logs the summary.
        public static void StartWindow(string tag)
        {
#if MUOC_DEVTOOLS
            _artWindow.Reset();
#endif
            _tag = tag ?? "";
            _tagId = SlowFrameStats.TagId(_tag);
            _recording = true;
            _windowStart = 0;
            // [gc] lines cover collections from here on, not ones from before the window
            _gcSeen = GC.CollectionCount(0);
        }

        public static bool Recording => _recording;

        public static int WindowsReported => _windowIndex;

#if MUOC_DEVTOOLS
        internal static event Action<string, double> WindowReported;
#endif

        public static void StopWindow()
        {
            if (_recording && _count > 0)
            {
                Report(Stopwatch.GetTimestamp());
            }

            _recording = false;
        }

        /// <param name="windowWait">See <see cref="MUOC.Graphics.GfxHost.WindowWait"/>: ticks of the drawing that belong to the
        /// present.</param>
        /// <param name="inComposite">The part of them in the composite. The rest is before it: the text of the death screen.</param>
        public static void BeforeEndDraw(long windowWait, long inComposite)
        {
            _endDrawStart = Stopwatch.GetTimestamp() - windowWait;
            AddTicks(FramePhase.Composite, -inComposite);
            AddTicks(FramePhase.Draw, -windowWait);
            UltimaBatcher2D.FrameGpuTicks -= windowWait; // the first draw on the back buffer waits
        }

        public static void AfterEndDraw()
        {
            long now = Stopwatch.GetTimestamp();
            _pumpFrom = now;
#if MUOC_DEVTOOLS
            if (Diagnostics.On)
            {
                CompletePhases();
                _acc[(int)FramePhase.Present] = now - _endDrawStart;
                _acc[(int)FramePhase.Frame] = _lastEnd == 0 ? 0 : now - _lastEnd;
                Diagnostics.Frame(now, now - _endDrawStart, _acc, _cur);
                _lastEnd = now;
                Array.Clear(_acc);
                ClearFrameCounters();
                UltimaBatcher2D.ResetFrameCounters();
                return;
            }
#endif
#if MUOC_DEVTOOLS
            // the timeline's slow-frame line allocates once per frame over 8 ms: instrumentation, not the game's
            long selfFrom = GC.GetAllocatedBytesForCurrentThread();
            SessionTick(now);
            long self = GC.GetAllocatedBytesForCurrentThread() - selfFrom;
            _allocSelfWindow += self;
#else
            const long self = 0;
#endif

            if (!_recording)
            {
                _lastEnd = now;
                Array.Clear(_acc);
                ClearFrameCounters();
                UltimaBatcher2D.ResetFrameCounters();

                return;
            }

            if (_windowStart == 0)
            {
                _windowStart = now;
                _lastEnd = now;
                _count = 0;
                _allocThread = GC.GetAllocatedBytesForCurrentThread();
                _allocTotalStart = GC.GetTotalAllocatedBytes(precise: true);
                _allocSelfWindow = 0;
                _gc0 = GC.CollectionCount(0);
                _gcSeen = _gc0; // the [gc] lines and the window's gc counts start at the same frame
                _gc1 = GC.CollectionCount(1);
                _gc2 = GC.CollectionCount(2);
                _pauseStart = GC.GetTotalPauseDuration();
                Array.Clear(_bucketEntries);
#if MUOC_DEVTOOLS
                if (AllocPhases)
                {
                    Array.Clear(_allocAcc);
                }
#endif
                Array.Clear(_acc);
                ClearFrameCounters();
                UltimaBatcher2D.ResetFrameCounters();

                return;
            }

            if (_count < CAPACITY)
            {
                double toMs = 1000.0 / Stopwatch.Frequency;
                int i = _count++;

                _acc[(int)FramePhase.Present] = now - _endDrawStart;
                _acc[(int)FramePhase.Frame] = now - _lastEnd;

                if (On) CompletePhases();

                long alloc = GC.GetAllocatedBytesForCurrentThread();
                _cur[(int)FrameCounter.AllocBytes] = (int)Math.Min(int.MaxValue, alloc - _allocThread - self);
                _cur[(int)FrameCounter.StatsSelfAlloc] = (int)Math.Min(int.MaxValue, self);
                _allocThread = alloc;

                if (GC.CollectionCount(0) != _gcSeen)
                {
                    LogGc(now - _lastEnd);
                }

                for (int p = 0; p < PHASES; p++)
                {
                    _phase[p][i] = (float)(_acc[p] * toMs);
                }

                for (int c = 0; c < COUNTERS; c++)
                {
                    _counter[c][i] = _cur[c];
                }
            }

            Array.Clear(_acc);
            ClearFrameCounters();
            UltimaBatcher2D.ResetFrameCounters();
            _lastEnd = now;

            if ((now - _windowStart) * 1000.0 / Stopwatch.Frequency >= 5000)
            {
                Report(now);
                _windowStart = 0;
                _lastEnd = Stopwatch.GetTimestamp();
            }
        }

        private static void CompletePhases()
        {
            _acc[(int)FramePhase.SceneUpdateRest] = _acc[(int)FramePhase.SceneUpdate] - _acc[(int)FramePhase.WorldMobiles] -
                                                    _acc[(int)FramePhase.WorldItems] - _acc[(int)FramePhase.WorldEffectsText] -
                                                    _acc[(int)FramePhase.WorldEcs];
            _acc[(int)FramePhase.UpdateOther] = _acc[(int)FramePhase.Update] - _acc[(int)FramePhase.Packets] -
                                                _acc[(int)FramePhase.SceneUpdate] -
                                                _acc[(int)FramePhase.UiUpdate];
            _acc[(int)FramePhase.DrawOther] = _acc[(int)FramePhase.Draw] - _acc[(int)FramePhase.DrawSetup] - _acc[(int)FramePhase.Lights] -
                                              _acc[(int)FramePhase.WorldPrepare] - _acc[(int)FramePhase.WorldDraw] -
                                              _acc[(int)FramePhase.SceneDrawUi] - _acc[(int)FramePhase.UiDraw] -
                                              _acc[(int)FramePhase.Cursor] - _acc[(int)FramePhase.Composite];
            _acc[(int)FramePhase.BatcherGpuCalls] = UltimaBatcher2D.FrameGpuTicks;
            _acc[(int)FramePhase.PrepRest] = _acc[(int)FramePhase.WorldPrepare] - _acc[(int)FramePhase.PrepSetup] - _acc[(int)FramePhase.PrepWalk] - _acc[(int)FramePhase.PrepGpuMasks] -
                                             _acc[(int)FramePhase.PrepHidden] - _acc[(int)FramePhase.PrepFoliageFinish] -
                                             _acc[(int)FramePhase.PrepText] - _acc[(int)FramePhase.PrepCaptureMulti] -
                                             _acc[(int)FramePhase.PrepCaptureStatic] - _acc[(int)FramePhase.PrepCaptureItem] -
                                             _acc[(int)FramePhase.PrepCaptureMobile] - _acc[(int)FramePhase.PrepCaptureOther] -
                                             _acc[(int)FramePhase.PrepItemCache] - _acc[(int)FramePhase.PrepCaptureCached] -
                                             _acc[(int)FramePhase.GpuSettle] - _acc[(int)FramePhase.PrepZBand] -
                                             _acc[(int)FramePhase.PrepBandMasks];

            _cur[(int)FrameCounter.Flushes] = UltimaBatcher2D.FrameFlushes;
            _cur[(int)FrameCounter.DrawCalls] = UltimaBatcher2D.FrameDrawCalls;
            _cur[(int)FrameCounter.FnaUploadCalls] = UltimaBatcher2D.FrameUploadCalls;
            _cur[(int)FrameCounter.FnaUploadBytes] = UltimaBatcher2D.FrameUploadBytes;

            for (int k = 0; k < UltimaBatcher2D.FrameSpriteSplit.Length; k++)
            {
                _cur[(int)FrameCounter.LegSprLand + k] = UltimaBatcher2D.FrameSpriteSplit[k];
                _cur[(int)FrameCounter.LegObjLand + k] = UltimaBatcher2D.FrameObjectSplit[k];
            }

            _cur[(int)FrameCounter.LegSprTotal] = UltimaBatcher2D.FrameUploadSprites;
            _cur[(int)FrameCounter.LegInstSprites] = UltimaBatcher2D.FrameInstancedSprites;
            _cur[(int)FrameCounter.LegQuadSprites] = UltimaBatcher2D.FrameQuadSprites;
            _cur[(int)FrameCounter.LegPathSwitches] = UltimaBatcher2D.FramePathSwitches;
            _cur[(int)FrameCounter.LegInstBytes] = UltimaBatcher2D.FrameInstanceBytes;
            _cur[(int)FrameCounter.LegPassApplies] = UltimaBatcher2D.FramePassApplies;
            _cur[(int)FrameCounter.LegTechniqueSets] = UltimaBatcher2D.FrameTechniqueSets;
            _cur[(int)FrameCounter.LegStreamBinds] = UltimaBatcher2D.FrameStreamBinds;
            _cur[(int)FrameCounter.LegSmallFlushes] = UltimaBatcher2D.FrameSmallFlushes;
            _cur[(int)FrameCounter.LegSmallFlushSprites] = UltimaBatcher2D.FrameSmallFlushSprites;
            _cur[(int)FrameCounter.MeshBuildBytes] = UltimaBatcher2D.FrameMeshBuildBytes;
            _cur[(int)FrameCounter.MeshAlphaBytes] = UltimaBatcher2D.FrameMeshAlphaBytes;
            _cur[(int)FrameCounter.MeshIndexBytes] = UltimaBatcher2D.FrameMeshIndexBytes;
            _cur[(int)FrameCounter.Gumps] = UIManager.Gumps.Count;
            SampleMapLoading();
#if MUOC_DEVTOOLS
            Game.Scenes.MobileWallOrder.FlushFrameCounters();
#endif
        }

        private static int _lastSync, _lastPrefetch;
        private static long _lastWaitTicks;

        private static int _gcSeen;

        /// <summary>Set by GameScene's draw: this frame's world was held (WorldSettleGate) or not drawn, so a hitch in it is
        /// not seen as a stalled world. Cleared after every frame.</summary>
        public static bool WorldHeld;

        /// <summary>Set by GameScene when it presents a world frame: until the first one after a login, frames are the login's
        /// (not played). Reset when the session ends (logout or disconnect).</summary>
        public static bool WorldShown;

#if MUOC_DEVTOOLS
        // Session timeline (MUOC_FRAMESTATS=1), independent of the plan's windows: every collection and every frame over 8 ms
        // from the first in-game frame on, marked login, held (the world was held this frame) or play, and summaries at +40 s
        // and +60 s. The login warm-up collections happen before the first plan window, where the [gc] lines don't look.
        // Totals come from deltas of CollectionCount and GetTotalPauseDuration (several collections can fall in one frame);
        // the per-collection detail is the latest one GetGCMemoryInfo sampled. A new login starts a new timeline.
        private static long _sessionStart, _sessionLast;
        private static int _sessionGcSeen0, _sessionGcSeen1, _sessionGcSeen2, _sessionGcs, _sessionGc1, _sessionGc2, _sessionGcsPlay,
            _sessionSlowPlay, _sessionSlowHeld, _sessionNextSummary, _sessionNextPools;
        private static double _sessionPause, _sessionPausePlay, _sessionSlowPlayMax;
        private static TimeSpan _sessionPauseSeen;

        private static bool _sessionAfterReport;

        // event loop: the loop's waits since the last present, each up to the time it asked for (an oversleep stays in the
        // frame). With present-on-change an idle frame follows a long wait on purpose; counted, every such frame was a "slow
        // frame" and its log line allocated on every present (evloop-4 alloc-g/alloc-l, switch on)
        private static long _sessionWaitTicks;
#endif

        /// <summary>The loop waited <paramref name="ticks"/> (Stopwatch) for the next present, wake or timer.</summary>
        [Conditional("MUOC_DEVTOOLS")]
        public static void NoteLoopWait(long ticks)
        {
#if MUOC_DEVTOOLS
            _sessionWaitTicks += ticks;
#endif
        }

        /// <summary>A frame's time for the session timeline: the present-to-present interval without the loop's waits.</summary>
        internal static double BusyFrameMs(long intervalTicks, long waitTicks, long frequency)
            => Math.Max(0, intervalTicks - waitTicks) * 1000.0 / frequency;

#if MUOC_DEVTOOLS
        // The session timeline's log lines ([gcs] per collection and summaries, [bufpools], [objpools]) are dev tooling:
        // compiled out of nodev builds, where DevBench.FrameStats is always false and this never ran.
        // the baseline for the next frame: everything up to the end of this one
        private static void SessionBaseline()
        {
            _sessionGcSeen0 = GC.CollectionCount(0);
            _sessionGcSeen1 = GC.CollectionCount(1);
            _sessionGcSeen2 = GC.CollectionCount(2);
            _sessionPauseSeen = GC.GetTotalPauseDuration();
        }

        private static void SessionTick(long now)
        {
            bool inGame = Client.Game?.UO?.World?.InGame ?? false;

            if (!inGame)
            {
                if (_sessionStart != 0)
                {
                    // logout or disconnect: the next login starts a new timeline, and its first frames are login frames again
                    FlushSlowFrames("session");
                    Log.Info("[gcs] session ended");
                    _sessionStart = 0;
                    WorldShown = false;
                }

                WorldHeld = false;
                _sessionAfterReport = false;
                _poolMap = -1;
                _poolAfterAt = -1;
                _sessionLast = now;
                _sessionWaitTicks = 0;
                SessionBaseline();

                return;
            }

            // before the first presented world frame (the login), a frame counts as held: nothing of the world is shown yet
            bool held = WorldHeld || !WorldShown;
            string kind = !WorldShown ? "login" : WorldHeld ? "held" : "play";
            WorldHeld = false;
            // the window report (string building and logging, 20-30 ms) ran after the previous frame's end: not the game's
            bool afterReport = _sessionAfterReport;
            _sessionAfterReport = false;
            var inv = CultureInfo.InvariantCulture;

            if (_sessionStart == 0)
            {
                // the first in-game frame: the baseline was taken at the end of the previous (login) frame, so this frame's
                // collections (Legacy's warm-up collection runs in it) are counted
                _sessionStart = now;
                _sessionGcs = _sessionGc1 = _sessionGc2 = _sessionGcsPlay = _sessionSlowPlay = _sessionSlowHeld = 0;
                _sessionPause = _sessionPausePlay = _sessionSlowPlayMax = 0;
                _sessionNextSummary = 40;
                _sessionNextPools = 20;
                Log.Info(string.Format(inv, "[gcs] in game: collections before gen0 {0} gen1 {1} gen2 {2}, pause {3:0.0} ms, heap {4:0.0} MB, allocated {5:0} MB",
                    _sessionGcSeen0, _sessionGcSeen1, _sessionGcSeen2, _sessionPauseSeen.TotalMilliseconds,
                    GC.GetGCMemoryInfo(GCKind.Any).HeapSizeBytes / 1048576.0, GC.GetTotalAllocatedBytes() / 1048576.0));
            }

            double t = (now - _sessionStart) / (double)Stopwatch.Frequency;
            double frameMs = BusyFrameMs(now - _sessionLast, _sessionWaitTicks, Stopwatch.Frequency);
            _sessionLast = now;
            _sessionWaitTicks = 0;
            PoolTeleportTick(t, inv);
            int seen0 = GC.CollectionCount(0);

            if (seen0 != _sessionGcSeen0)
            {
                int count = seen0 - _sessionGcSeen0, count1 = GC.CollectionCount(1) - _sessionGcSeen1, count2 = GC.CollectionCount(2) - _sessionGcSeen2;
                double pause = (GC.GetTotalPauseDuration() - _sessionPauseSeen).TotalMilliseconds;
                _sessionGcs += count;
                _sessionGc1 += count1;
                _sessionGc2 += count2;
                _sessionPause += pause;

                if (!held)
                {
                    _sessionGcsPlay += count;
                    _sessionPausePlay += pause;
                }

                GCMemoryInfo gi = GC.GetGCMemoryInfo(GCKind.Any);
                ReadOnlySpan<TimeSpan> pauses = gi.PauseDurations;
                double lastPause = pauses.Length > 0 ? pauses[0].TotalMilliseconds + (pauses.Length > 1 ? pauses[1].TotalMilliseconds : 0) : 0;

                Log.Info(string.Format(inv, "[gcs] +{0:0.00}s {1} collection{2} (gen1+ {3}, gen2 {4}), pause {5:0.00} ms, frame {6:0.00} ms, {7}, tag {8}; latest sampled #{9} gen{10}{11}{12} pause {13:0.00} ms, promoted {14:0.00} MB, heap {15:0.0} MB",
                    t, count, count > 1 ? "s" : "", count1, count2, pause, frameMs, kind, _recording ? _tag : "-",
                    gi.Index, gi.Generation, gi.Compacted ? " compacting" : "", gi.Concurrent ? " concurrent" : "", lastPause,
                    gi.PromotedBytes / 1048576.0, gi.HeapSizeBytes / 1048576.0));
            }

            if (frameMs > 8 && afterReport)
            {
                SlowFrameStats.NoteAfterReport();
            }
            else if (frameMs > 8)
            {
                if (held)
                {
                    _sessionSlowHeld++;
                }
                else
                {
                    _sessionSlowPlay++;
                    _sessionSlowPlayMax = Math.Max(_sessionSlowPlayMax, frameMs);
                }

                // in memory, formatted by FlushSlowFrames (window report, summary, session end, exit): a log line here ran a
                // string.Format and a locked console write on the game thread for every slow frame
                SlowFrameStats.Record(t, frameMs, !held ? SlowFrameKind.Play : WorldShown ? SlowFrameKind.Held : SlowFrameKind.Login, _recording ? _tagId : 0);
            }

            if (t >= _sessionNextSummary && _sessionNextSummary <= 60)
            {
                Log.Info(string.Format(inv, "[gcs] summary +{0}s: collections {1} (gen1+ {2}, gen2 {3}), pause {4:0.0} ms; in play frames {5} ({6:0.0} ms); frames over 8 ms: play {7} (max {8:0.0} ms), held or login {9}",
                    _sessionNextSummary, _sessionGcs, _sessionGc1, _sessionGc2, _sessionPause, _sessionGcsPlay, _sessionPausePlay, _sessionSlowPlay, _sessionSlowPlayMax, _sessionSlowHeld));
                _sessionNextSummary += 20;
                FlushSlowFrames("session");
            }

            if (t >= _sessionNextPools)
            {
                _sessionNextPools += _sessionNextPools < 120 ? 20 : 60;
                var world = Client.Game?.UO?.World;
                var recycler = world?.MapRecycler;
                Log.Info(string.Format(inv, "[gcs] pools +{0:0}s: chunks created {1}, pooled {2}; lands new {3}, pooled {4}; statics new {5}, pooled {6}; statics mesh capacity (sprites:chunks){7}",
                    t, Game.Map.Chunk.TotalCreated, world?.ChunkPool.Count ?? 0, Game.GameObjects.Land.TotalNew, recycler?.PooledLands ?? 0,
                    Game.GameObjects.Static.TotalNew, recycler?.PooledStatics ?? 0, Game.Map.Chunk.DescribeMeshCapacities(world, world?.Map)));
                var maps = Client.Game?.UO?.FileManager?.Maps;
                Log.Info(string.Format(inv, "[bufpools] +{0:0}s: {1} | renderedText pooled {2}/{3} miss {4} drop {5} | region prefetch dropped {6} | bake trimmed {7}",
                    t, Uo.Buffers.PoolStats.Format(), Game.RenderedText.PoolCount, Game.RenderedText.PoolMax,
                    Game.RenderedText.PoolMisses, Game.RenderedText.PoolDropped, maps?.PendingDropped ?? 0, Uo.Render.BakeJob.TrimmedJobs));
                var items = world?.ItemPoolIfCreated;
                Log.Info(string.Format(inv, "[objpools] +{0:0}s: items {1}/{2} offered {3} reused {4} dropped {5} overflow {6} | chunks {7}/{8} | lands {9}/{10} statics {11}/{12} | frameCache {13}/{14} miss {15} drop {16} | wornCache {17}/{18} miss {19} drop {20} | tileEntries {21:0.00}/{22:0.00} MB hw {23:0.00} miss {24} drop {25}",
                    t, items?.Count ?? 0, Game.ItemPool.MaxPooled, items?.Offered ?? 0, items?.Reused ?? 0, items?.Dropped ?? 0, items?.Overflow ?? 0,
                    world?.ChunkPool.Count ?? 0, Game.Constants.PREDICTABLE_CHUNKS,
                    recycler?.PooledLands ?? 0, Game.Map.MapObjectRecycler.MaxLands, recycler?.PooledStatics ?? 0, Game.Map.MapObjectRecycler.MaxStatics,
                    Game.MobileFrameCache.PoolCount, Game.MobileFrameCache.PoolMax, Game.MobileFrameCache.PoolMisses, Game.MobileFrameCache.PoolDropped,
                    Game.WornCache.PoolCount, Game.WornCache.PoolMax, Game.WornCache.PoolMisses, Game.WornCache.PoolDropped,
                    Game.Map.DynamicTileIndex.EntryPool.PooledBytes / 1048576.0, Game.Map.DynamicTileIndex.EntryPool.MaxPooledBytes / 1048576.0,
                    Game.Map.DynamicTileIndex.EntryPool.HighWaterBytes / 1048576.0, Game.Map.DynamicTileIndex.EntryPool.Misses, Game.Map.DynamicTileIndex.EntryPool.Dropped));
                Game.MobileFrameCache.LogRetention();
                _sessionAfterReport = true;
            }

            SessionBaseline();
        }

        // the large pool at each teleport (a facet change or a jump of more than 32 tiles): at the jump (what the old area
        // holds) and 5 s later (after the region swap), the evidence for the per-use caps (LargePoolCaps)
        private static int _poolMap = -1, _poolX, _poolY;
        private static double _poolAfterAt = -1;

        private static void PoolTeleportTick(double t, CultureInfo inv)
        {
            var world = Client.Game?.UO?.World;
            var player = world?.Player;

            if (player == null)
            {
                return;
            }

            int map = world.MapIndex, x = player.X, y = player.Y;

            if (_poolMap >= 0 && (map != _poolMap || Math.Max(Math.Abs(x - _poolX), Math.Abs(y - _poolY)) > 32))
            {
                Log.Info(string.Format(inv, "[bufpools] teleport +{0:0.0}s map {1} -> {2} ({3},{4}): {5}", t, _poolMap, map, x, y, Uo.Buffers.PoolStats.Format()));
                _poolAfterAt = t + 5;
            }
            else if (_poolAfterAt >= 0 && t >= _poolAfterAt)
            {
                _poolAfterAt = -1;
                Log.Info(string.Format(inv, "[bufpools] teleport+5s +{0:0.0}s: {1}", t, Uo.Buffers.PoolStats.Format()));
            }

            _poolMap = map;
            _poolX = x;
            _poolY = y;
        }
#endif

        // one line per garbage collection seen at the end of a recorded frame: what kind, how long, what it kept
        private static void LogGc(long frameTicks)
        {
            int seen = GC.CollectionCount(0);
            int missed = seen - _gcSeen - 1;
            _gcSeen = seen;
            GCMemoryInfo gi = GC.GetGCMemoryInfo(GCKind.Any);
            ReadOnlySpan<TimeSpan> pauses = gi.PauseDurations;
            ReadOnlySpan<GCGenerationInfo> gens = gi.GenerationInfo;
            var inv = CultureInfo.InvariantCulture;
            const double MB = 1024.0 * 1024.0;
            string sizes = "";

            for (int g = 0; g < gens.Length; g++)
            {
                sizes += string.Format(inv, " g{0} {1:0.0}->{2:0.0}", g, gens[g].SizeBeforeBytes / MB, gens[g].SizeAfterBytes / MB);
            }

            Log.Info(string.Format(inv, "[gc] {0} #{1} gen{2}{3}{4} pause {5:0.00} ms, promoted {6:0.00} MB, heap {7:0.0} MB, pinned {8}, frame {9:0.00} ms{10} (MB){11}",
                _tag, gi.Index, gi.Generation, gi.Compacted ? " compacting" : "", gi.Concurrent ? " concurrent" : "",
                pauses.Length > 0 ? pauses[0].TotalMilliseconds + (pauses.Length > 1 ? pauses[1].TotalMilliseconds : 0) : 0,
                gi.PromotedBytes / MB, gi.HeapSizeBytes / MB, gi.PinnedObjectsCount, frameTicks * 1000.0 / Stopwatch.Frequency, sizes,
                missed > 0 ? $", {missed} more since the last line" : ""));
        }

        private static void SampleMapLoading()
        {
            double toUs = 1e6 / Stopwatch.Frequency;
            _cur[(int)FrameCounter.ChunkLoads] = Game.Map.Map.FrameChunkLoads;
            _cur[(int)FrameCounter.ChunkLoadUs] = (int)(Game.Map.Map.FrameChunkLoadTicks * toUs);
            _cur[(int)FrameCounter.ChunkMeshUs] = (int)(Game.Map.Map.FrameMeshTicks * toUs);
            _cur[(int)FrameCounter.ChunkAlloc] = (int)Math.Min(int.MaxValue, Game.Map.Map.FrameChunkLoadBytes);
            _cur[(int)FrameCounter.ChunkGcs] = Game.Map.Map.FrameChunkLoadGcs;
            _cur[(int)FrameCounter.ChunkGcUs] = (int)(Game.Map.Map.FrameChunkLoadGcTicks / 10);
            Game.Map.Map.FrameChunkLoads = 0;
            Game.Map.Map.FrameChunkLoadTicks = 0;
            Game.Map.Map.FrameChunkLoadBytes = 0;
            Game.Map.Map.FrameChunkLoadGcs = 0;
            Game.Map.Map.FrameChunkLoadGcTicks = 0;
            _cur[(int)FrameCounter.ChunkReused] = Game.Map.MapObjectRecycler.FrameReused;
            _cur[(int)FrameCounter.ChunkRetired] = Game.Map.MapObjectRecycler.FrameRetired;
            Game.Map.MapObjectRecycler.FrameReused = Game.Map.MapObjectRecycler.FrameRetired = 0;
            _cur[(int)FrameCounter.ChunkMeshAlloc] = (int)Math.Min(int.MaxValue, Game.Map.Map.FrameMeshBytes);
            _cur[(int)FrameCounter.ChunkNew] = Game.Map.Chunk.Created;
            Game.Map.Map.FrameMeshBytes = 0;
            Game.Map.Chunk.Created = 0;
            Game.Map.Map.FrameMeshTicks = 0;
            _cur[(int)FrameCounter.ChunkQueue] = Client.Game?.UO?.World?.Map?.QueuedChunks ?? 0;

            var maps = Client.Game?.UO?.FileManager?.Maps;

            if (maps != null)
            {
                _cur[(int)FrameCounter.RegionWaitUs] = (int)((maps.PrefetchWaitTicks - _lastWaitTicks) * toUs);
                _cur[(int)FrameCounter.RegionSyncLoads] = maps.SyncLoads - _lastSync;
                _cur[(int)FrameCounter.RegionPrefetches] = maps.PrefetchesStarted - _lastPrefetch;
                _lastWaitTicks = maps.PrefetchWaitTicks;
                _lastSync = maps.SyncLoads;
                _lastPrefetch = maps.PrefetchesStarted;
            }

            _cur[(int)FrameCounter.ArtSyncLoads] = Renderer.Arts.Art.FrameSyncLoads;
            _cur[(int)FrameCounter.ArtSyncUs] = (int)(Renderer.Arts.Art.FrameSyncTicks * toUs);
            _cur[(int)FrameCounter.ArtAsyncUploads] = Renderer.Arts.Art.FrameAsyncUploads;
            _cur[(int)FrameCounter.ArtUploadUs] = (int)(Renderer.Arts.Art.FrameUploadTicks * toUs);
            _cur[(int)FrameCounter.ArtPending] = (Client.Game?.UO?.Arts?.PendingDecodes ?? 0) + (Client.Game?.UO?.Texmaps?.PendingDecodes ?? 0);
            _cur[(int)FrameCounter.ArtObjectRequests] = Game.Map.FirstSightArt.FrameObjectRequests;
            Game.Map.FirstSightArt.FrameObjectRequests = 0;
#if MUOC_DEVTOOLS
            _cur[(int)FrameCounter.ArtReadyTakes] = Renderer.Arts.Art.FrameReadyTakes;
            Renderer.Arts.Art.FrameReadyTakes = 0;
#endif
            Renderer.Arts.Art.FrameSyncLoads = Renderer.Arts.Art.FrameAsyncUploads = 0;
            Renderer.Arts.Art.FrameSyncTicks = Renderer.Arts.Art.FrameUploadTicks = 0;
            _cur[(int)FrameCounter.GumpSyncLoads] = Renderer.Gumps.Gump.FrameSyncLoads;
            _cur[(int)FrameCounter.GumpSyncUs] = (int)(Renderer.Gumps.Gump.FrameSyncTicks * toUs);
            _cur[(int)FrameCounter.GumpAsyncUploads] = Renderer.Gumps.Gump.FrameAsyncUploads;
            _cur[(int)FrameCounter.GumpUploadUs] = (int)(Renderer.Gumps.Gump.FrameUploadTicks * toUs);
            _cur[(int)FrameCounter.GumpPending] = Client.Game?.UO?.Gumps?.PendingDecodes ?? 0;
            Renderer.Gumps.Gump.FrameSyncLoads = Renderer.Gumps.Gump.FrameAsyncUploads = 0;
            Renderer.Gumps.Gump.FrameSyncTicks = Renderer.Gumps.Gump.FrameUploadTicks = 0;
            _cur[(int)FrameCounter.DecodeInflightKb] = (int)(Renderer.DecodeBudget.Shared.TakeFramePeak() >> 10);
            _cur[(int)FrameCounter.DecodeWaiting] = Renderer.DecodeBudget.Shared.Waiting;
        }

        private static void ClearFrameCounters()
        {
            if (On)
            {
                SampleMapLoading(); // so frames that are not recorded do not pile up into the next recorded one
            }

            Array.Clear(_cur, (int)FrameCounter.Tiles, COUNTERS - (int)FrameCounter.Tiles);
        }

        // The slow frames since the last flush as text; runs in the window report, a summary, a session end and at process exit
        private static long FlushSlowFrames(string scope)
        {
            long totalBeforeFlush = GC.GetTotalAllocatedBytes(precise: true);
            var sb = new StringBuilder(1024);

            if (SlowFrameStats.Flush(sb, scope))
            {
                Log.Info(sb.ToString());
            }

            return totalBeforeFlush;
        }

        private static bool _exitHooked;

        private static void Report(long now)
        {
            int gc0 = GC.CollectionCount(0) - _gc0, gc1 = GC.CollectionCount(1) - _gc1, gc2 = GC.CollectionCount(2) - _gc2;
            double pauseMs = (GC.GetTotalPauseDuration() - _pauseStart).TotalMilliseconds;
            // Both endpoints use the precise all-thread counter; formatting/flush bytes belong to the report.
            long allocTotal = FlushSlowFrames("window") - _allocTotalStart - _allocSelfWindow;
            if (!_exitHooked)
            {
                _exitHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => FlushSlowFrames("exit");
            }

#if MUOC_DEVTOOLS
            _sessionAfterReport = true;
#endif
            double seconds = (now - _windowStart) / (double)Stopwatch.Frequency;
            int n = _count;
            _windowIndex++;

            var sb = new StringBuilder(4096);
            var json = new StringBuilder(4096);
            var inv = CultureInfo.InvariantCulture;

            sb.Append(inv, $"[framestats] {_tag} window {_windowIndex}: {n} presented frames in {seconds:0.00} s = {n / seconds:0} presented fps; ")
              .Append(inv, $"gc gen0 {gc0} gen1 {gc1} gen2 {gc2}, pause {pauseMs:0.00} ms, alloc {allocTotal / Math.Max(1, n)} B/frame (all threads)\n")
              .Append("  phase                      avg      p50      p95      p99      max  (ms)\n");

            json.Append(inv, $"FRAMESTATS {{\"tag\":\"{_tag}\",\"window\":{_windowIndex},\"frames\":{n},\"seconds\":{seconds:0.000},\"fps\":{n / seconds:0.0},")
                .Append(inv, $"\"phases_on\":{(On ? "true" : "false")},\"prep_detail\":{(Detail ? "true" : "false")},\"gc0\":{gc0},\"gc1\":{gc1},\"gc2\":{gc2},\"gc_pause_ms\":{pauseMs:0.000},")
                .Append(inv, $"\"alloc_per_frame\":{allocTotal / Math.Max(1, n)},\"phases\":{{");

            // per-phase window max, appended as its own key at the end so parsers that index the phase arrays keep working
            var maxes = new StringBuilder(1024);
            bool first = true;

            for (int p = 0; p < PHASES; p++)
            {
                if (!On && p != (int)FramePhase.Frame && p != (int)FramePhase.Present)
                {
                    continue;
                }

                Stats(_phase[p], n, _sortScratch, out double avg, out double p50, out double p95, out double p99, out double pmax);
                sb.Append(inv, $"  {_phaseNames[p],-24} {avg,7:0.000}  {p50,7:0.000}  {p95,7:0.000}  {p99,7:0.000}  {pmax,7:0.000}\n");
                json.Append(first ? "" : ",").Append(inv, $"\"{_phaseKeys[p]}\":[{avg:0.0000},{p50:0.0000},{p95:0.0000},{p99:0.0000}]");
                maxes.Append(first ? "" : ",").Append(inv, $"\"{_phaseKeys[p]}\":{pmax:0.0000}");
                first = false;
            }

            if (Detail)
            {
                json.Append("},\"bucket_entries\":{");
                first = true;

                for (int p = (int)FramePhase.WalkLand; p <= (int)FramePhase.WalkFoliage; p++)
                {
                    json.Append(first ? "" : ",").Append(inv, $"\"{_phaseKeys[p]}\":{_bucketEntries[p] / (double)Math.Max(1, n):0.0}");
                    first = false;
                }
            }

            json.Append("}");
#if MUOC_DEVTOOLS
            MUOC.Rendering.Diagnostics.FrameWorkTiming.Append(sb, json, _phase[(int)FramePhase.Frame], _phase[(int)FramePhase.Present], _phase[(int)FramePhase.Update], _phase[(int)FramePhase.Draw], n, _sortScratch, On);
            if (AllocPhases)
            {
                json.Append(",\"alloc_phases\":{");
                first = true;

                for (int p = 0; p < PHASES; p++)
                {
                    if (_allocAcc[p] != 0)
                    {
                        json.Append(first ? "" : ",").Append(inv, $"\"{_phaseKeys[p]}\":{_allocAcc[p] / (double)Math.Max(1, n):0.0}");
                        first = false;
                    }
                }

                json.Append("}");
            }
#endif

            // frame-time tail: the worst frame, hitch counts, and the phases that dominated the worst frame
            var frames = _phase[(int)FramePhase.Frame];
            var presents = _phase[(int)FramePhase.Present];
            int worst = 0, hitch8 = 0, hitch16 = 0, cpuHitch8 = 0, cpuHitch16 = 0, worstWork = 0, workHitch8 = 0, workHitch16 = 0;
            double cpuMax = 0, workMax = 0;

            for (int i = 0; i < n; i++)
            {
                if (frames[i] > frames[worst])
                {
                    worst = i;
                }

                if (frames[i] > 8f)
                {
                    hitch8++;
                }

                if (frames[i] > 16f)
                {
                    hitch16++;
                }

                // the frame without Present: GPU/compositor waits (other windows, the driver) are not CPU hitches
                double cpu = frames[i] - presents[i];
                cpuMax = Math.Max(cpuMax, cpu);
                cpuHitch8 += cpu > 8 ? 1 : 0;
                cpuHitch16 += cpu > 16 ? 1 : 0;

                // Update + Draw only: the client's own work (loading shows up here, in world prepare or update); stalls
                // outside every phase (the OS not scheduling the window, focus changes) do not
                if (On)
                {
                    double work = _phase[(int)FramePhase.Update][i] + _phase[(int)FramePhase.Draw][i];

                    if (work > workMax)
                    {
                        workMax = work;
                        worstWork = i;
                    }

                    workHitch8 += work > 8 ? 1 : 0;
                    workHitch16 += work > 16 ? 1 : 0;
                }
            }

            double frameMax = n > 0 ? frames[worst] : 0;

            string Top(int frame)
            {
                if (!On || n == 0)
                {
                    return "";
                }

                Span<int> selected = stackalloc int[3];
                SelectTopPhases(_phase, frame, selected);
                var top = new StringBuilder();
                for (int k = 0; k < selected.Length; k++)
                {
                    int best = selected[k];
                    top.Append(inv, $"{(k > 0 ? " " : "")}{_phaseKeys[best]}={_phase[best][frame]:0.00}");
                }

                return top.ToString();
            }

            string topFrame = Top(worst), topWork = Top(worstWork);
            sb.Append(inv, $"  frame max {frameMax:0.00} ms, hitches >8 ms {hitch8}, >16 ms {hitch16}; without Present: max {cpuMax:0.00} ms, >8 ms {cpuHitch8}, >16 ms {cpuHitch16}; worst frame: {topFrame}\n");
            sb.Append(inv, $"  Update+Draw max {workMax:0.00} ms, >8 ms {workHitch8}, >16 ms {workHitch16}; worst: {topWork}\n");
            json.Append(inv, $",\"frame_max\":{frameMax:0.000},\"hitch8\":{hitch8},\"hitch16\":{hitch16},\"cpu_max\":{cpuMax:0.000},\"cpu_hitch8\":{cpuHitch8},\"cpu_hitch16\":{cpuHitch16},\"worst\":\"{topFrame}\"");
            json.Append(inv, $",\"effects_freeze\":{(Game.AnimFreeze.Effects ? "true" : "false")},\"anim_freeze\":{(Game.AnimFreeze.On ? "true" : "false")}");
            json.Append(inv, $",\"work_max\":{workMax:0.000},\"work_hitch8\":{workHitch8},\"work_hitch16\":{workHitch16},\"worst_work\":\"{topWork}\"");

            json.Append(",\"counts\":{");
            sb.Append("  count                      avg      p50      p95      max\n");
            first = true;

            for (int c = 0; c < COUNTERS; c++)
            {
                if (!On && c != (int)FrameCounter.AllocBytes)
                {
                    continue;
                }

                StatsI(_counter[c], n, _sortScratchI, out double avg, out int p50, out int p95, out int max);
                sb.Append(inv, $"  {_counterKeys[c],-24} {avg,7:0.0}  {p50,7}  {p95,7}  {max,7}\n");
                long sum = 0;

                for (int i = 0, m = Math.Min(n, _counter[c].Length); i < m; i++)
                {
                    sum += _counter[c][i];
                }

                // [avg, p50, p95, max, sum over the window]
                json.Append(first ? "" : ",").Append(inv, $"\"{_counterKeys[c]}\":[{avg:0.0},{p50},{p95},{max},{sum}]");
                first = false;
            }

            if (On)
            {
                int controls = 0;

                foreach (var g in UIManager.Gumps)
                {
                    controls += CountControls(g);
                }

                sb.Append(inv, $"  controls (at report)     {controls}\n");
                json.Append(inv, $"}},\"controls\":{controls}");
            }
            else
            {
                json.Append("}");
            }

#if MUOC_DEVTOOLS
            sb.Append(inv, $"  art demand peak {_artWindow.PeakRequiredPages} pages / {_artWindow.PeakRequiredBytes} bytes; live peak {_artWindow.PeakLiveBytes}, retiring peak {_artWindow.PeakRetiringBytes}; starved frames {_artWindow.StarvedFrames}, fallbacks {_artWindow.Fallbacks}, retries {_artWindow.Retries}\n");
            json.Append(inv, $",\"gpu_art_peak_required_pages\":{_artWindow.PeakRequiredPages},\"gpu_art_peak_required_bytes\":{_artWindow.PeakRequiredBytes},\"gpu_art_peak_live_bytes\":{_artWindow.PeakLiveBytes},\"gpu_art_peak_retiring_bytes\":{_artWindow.PeakRetiringBytes},\"gpu_art_starved_frames\":{_artWindow.StarvedFrames},\"gpu_art_fallbacks\":{_artWindow.Fallbacks},\"gpu_art_retries\":{_artWindow.Retries}");
            _artWindow.Reset();
#endif
            json.Append(",\"phases_max\":{").Append(maxes).Append("}}");

            Log.Info(sb.ToString());
            Log.Info(json.ToString());
            _count = 0;
#if MUOC_DEVTOOLS
            WindowReported?.Invoke(_tag, seconds);
#endif
        }

        internal static void SelectTopPhases(float[][] phases, int frame, Span<int> selected)
        {
            for (int k = 0; k < selected.Length; k++)
            {
                int best = -1;
                for (int p = 0; p < (int)FramePhase.Frame; p++)
                {
                    if (p == (int)FramePhase.Update || p == (int)FramePhase.Draw || p == (int)FramePhase.SceneUpdate || selected[..k].Contains(p))
                    {
                        continue;
                    }

                    if (best < 0 || phases[p][frame] > phases[best][frame])
                    {
                        best = p;
                    }
                }

                selected[k] = best;
            }
        }

        private static int CountControls(Control c)
        {
            int n = 1;

            foreach (var child in c.Children)
            {
                n += CountControls(child);
            }

            return n;
        }

        private static void Stats(float[] values, int n, float[] scratch, out double avg, out double p50, out double p95, out double p99, out double max)
        {
            avg = p50 = p95 = p99 = max = 0;

            if (n == 0)
            {
                return;
            }

            double sum = 0;

            for (int i = 0; i < n; i++)
            {
                sum += values[i];
            }

            Array.Copy(values, scratch, n);
            Array.Sort(scratch, 0, n);
            avg = sum / n;
            p50 = scratch[n / 2];
            p95 = scratch[(int)(n * 0.95)];
            p99 = scratch[(int)(n * 0.99)];
            max = scratch[n - 1];
        }

        private static void StatsI(int[] values, int n, int[] scratch, out double avg, out int p50, out int p95, out int max)
        {
            avg = 0;
            p50 = p95 = max = 0;

            if (n == 0)
            {
                return;
            }

            long sum = 0;

            for (int i = 0; i < n; i++)
            {
                sum += values[i];
            }

            Array.Copy(values, scratch, n);
            Array.Sort(scratch, 0, n);
            avg = sum / (double)n;
            p50 = scratch[n / 2];
            p95 = scratch[(int)(n * 0.95)];
            max = scratch[n - 1];
        }
    }
}
