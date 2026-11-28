// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ClassicUO.Configuration;

namespace ClassicUO.Replay;

internal enum ReplaySettingImpact : byte { InputChanging, RenderingOnly }
internal sealed record ReplaySettingClassification(string Property, ReplaySettingImpact Impact, string Evidence);

internal static class ReplaySettingClassifications
{
    // Setup-time inventory. Unknown keys remain input-changing until their readers are audited.
    internal static readonly IReadOnlyDictionary<string, ReplaySettingClassification> Entries =
        new ReadOnlyDictionary<string, ReplaySettingClassification>(new Dictionary<string, ReplaySettingClassification>(StringComparer.Ordinal)
        {
            ["cot_gradient_shader"] = new(nameof(Settings.CotGradientShader), ReplaySettingImpact.InputChanging, "Game/Scenes/GameSceneGpuPrepare.cs:321: Changes GpuWalkReason and which statics enter the object walk."),
            ["settings_version"] = new(nameof(Settings.SettingsVersion), ReplaySettingImpact.InputChanging, "Configuration/Settings.cs:47: Selects migration defaults, including presentation cadence; conservatively binds configuration interpretation."),
            ["username"] = new(nameof(Settings.Username), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:85: Selects account and hence world/session state (excluded secret)."),
            ["password"] = new(nameof(Settings.Password), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:85: Authenticates the selected world session (excluded secret)."),
            ["ip"] = new(nameof(Settings.IP), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:313: Selects the server supplying world state."),
            ["port"] = new(nameof(Settings.Port), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:313: Selects the server endpoint supplying world state."),
            ["ignore_relay_ip"] = new(nameof(Settings.IgnoreRelayIp), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:697: Changes the relay endpoint supplying world state."),
            ["ultimaonlinedirectory"] = new(nameof(Settings.UltimaOnlineDirectory), ReplaySettingImpact.InputChanging, "AssetSource.cs:24: Selects loose customization input locations."),
            ["profilespath"] = new(nameof(Settings.ProfilesPath), ReplaySettingImpact.InputChanging, "Configuration/ProfileManager.cs:23: Selects the profile, including object visibility controls."),
            ["clientversion"] = new(nameof(Settings.ClientVersion), ReplaySettingImpact.InputChanging, "AssetSource.cs:68: Selects protocol/version interpretation of world input."),
            ["lang"] = new(nameof(Settings.Language), ReplaySettingImpact.InputChanging, "Client.cs:252: Selects localized text input and resulting UI content."),
            ["lastservernum"] = new(nameof(Settings.LastServerNum), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:341: Selects the shard supplying world objects."),
            ["last_server_name"] = new(nameof(Settings.LastServerName), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:336: Selects the shard supplying world objects."),
            ["fps"] = new(nameof(Settings.FPS), ReplaySettingImpact.InputChanging, "GameController.cs:351: Changes update/draw cadence and time sampled by simulation."),
            ["vsync"] = new(nameof(Settings.VSync), ReplaySettingImpact.InputChanging, "GameController.cs:61: Changes presentation blocking and resulting loop/time cadence."),
            ["screen_scale"] = new(nameof(Settings.ScreenScale), ReplaySettingImpact.InputChanging, "GameController.cs:1390: Changes screen geometry and visible traversal bounds."),
            ["window_position"] = new(nameof(Settings.WindowPosition), ReplaySettingImpact.InputChanging, "GameControllerDisplay.cs:97: Changes display placement and potentially DPI/viewport traversal bounds."),
            ["window_size"] = new(nameof(Settings.WindowSize), ReplaySettingImpact.InputChanging, "Game/Scenes/GameScene.cs:180: Changes viewport size and visible traversal bounds."),
            ["window_display"] = new(nameof(Settings.WindowDisplay), ReplaySettingImpact.InputChanging, "GameControllerDisplay.cs:96: Selects display geometry/DPI and refresh cadence."),
            ["is_win_maximized"] = new(nameof(Settings.IsWindowMaximized), ReplaySettingImpact.InputChanging, "Game/Scenes/GameScene.cs:176: Changes viewport dimensions and visible traversal bounds."),
            ["saveaccount"] = new(nameof(Settings.SaveAccount), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:288: Controls persisted account/session selection, conservatively input-changing."),
            ["autologin"] = new(nameof(Settings.AutoLogin), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:72: Changes automatic session initiation and input timeline."),
            ["reconnect"] = new(nameof(Settings.Reconnect), ReplaySettingImpact.InputChanging, "Game/Scenes/GameScene.cs:428: Changes session reconnection and world lifetime."),
            ["reconnect_time"] = new(nameof(Settings.ReconnectTime), ReplaySettingImpact.InputChanging, "Game/Scenes/LoginScene.cs:152: Changes reconnect timing and world lifetime."),
            ["login_music"] = new(nameof(Settings.LoginMusic), ReplaySettingImpact.RenderingOnly, "Game/Managers/AudioManager.cs:225: Changes login audio volume only; no world or traversal effect."),
            ["login_music_volume"] = new(nameof(Settings.LoginMusicVolume), ReplaySettingImpact.RenderingOnly, "Game/Managers/AudioManager.cs:225: Changes login audio gain only; no world or traversal effect."),
            ["fixed_time_step"] = new(nameof(Settings.FixedTimeStep), ReplaySettingImpact.InputChanging, "GameController.cs:70: Currently unused (fixed false); reserved simulation timing control, conservatively input-changing."),
            ["run_mouse_in_separate_thread"] = new(nameof(Settings.RunMouseInASeparateThread), ReplaySettingImpact.RenderingOnly, "Game/GameCursor.cs:200: Selects SDL cursor versus drawn cursor representation of the same input."),
            ["force_driver"] = new(nameof(Settings.ForceDriver), ReplaySettingImpact.RenderingOnly, "RendererStartup.cs:60: Selects graphics backend for rasterizing the same scene."),
            ["pack"] = new(nameof(Settings.PackDirectory), ReplaySettingImpact.InputChanging, "AssetSource.cs:19: Selects semantic asset content; excluded path is bound through pack hashes."),
            ["world_renderer"] = new(nameof(Settings.WorldRendererSetting), ReplaySettingImpact.RenderingOnly, "RendererStartup.cs:53: Selects rasterization backend for the same admitted object set."),
            ["gpu_art_starvation"] = new(nameof(Settings.GpuArtStarvation), ReplaySettingImpact.InputChanging, "Game/Scenes/GameSceneGpuWorld.cs:428: Changes deferred art submission/recovery availability and potentially drawn objects."),
            ["gpu_force_point"] = new(nameof(Settings.GpuForcePoint), ReplaySettingImpact.RenderingOnly, "GameControllerRenderInfo.cs:33; ../Uo.Render/Renderer.cs:977,1182: Selects point versus sharp bilinear sampling of the same sprites."),
            ["gpu_shadow_source_parity"] = new(nameof(Settings.GpuShadowSourceParity), ReplaySettingImpact.RenderingOnly, "Game/Ecs/GpuShadowSource.cs:10: Changes shadow source quad/sample mapping of the same mobiles."),
            ["ui_gump_dirty"] = new(nameof(Settings.UiGumpDirty), ReplaySettingImpact.RenderingOnly, "Game/Managers/UIManager.cs:396: Replays cached draw commands for unchanged gumps instead of rebuilding quads."),
            ["text_quad_cache"] = new(nameof(Settings.TextQuadCache), ReplaySettingImpact.RenderingOnly, "Game/GameObjects/RenderedText.cs:622: Reuses text quads instead of regenerating the same glyph draws."),
            ["skip_draw_when_minimized"] = new(nameof(Settings.SkipDrawWhenMinimized), ReplaySettingImpact.InputChanging, "GameController.cs:1165: Skips entire draw/traversal frames when minimized."),
            ["throttle_update_when_inactive"] = new(nameof(Settings.ThrottleUpdateWhenInactive), ReplaySettingImpact.InputChanging, "GameController.cs:976: Changes update sleep and simulation time cadence."),
            ["present_at_display_rate"] = new(nameof(Settings.PresentAtDisplayRate), ReplaySettingImpact.InputChanging, "GameControllerPresentCap.cs:100: Changes draw deadlines and time sampled by frame preparation."),
            ["vsync_present_on_change"] = new(nameof(Settings.VsyncPresentOnChange), ReplaySettingImpact.InputChanging, "GameControllerPresentCap.cs:102: Changes event-loop presentation deadlines and frame cadence."),
            ["motion_above_display_rate"] = new(nameof(Settings.MotionAboveDisplayRate), ReplaySettingImpact.InputChanging, "GameControllerPresentCap.cs:171: Changes motion draw deadlines and animation/time sampling."),
            ["vsync_mailbox"] = new(nameof(Settings.VsyncMailbox), ReplaySettingImpact.InputChanging, "GameControllerPresentCap.cs:72: Changes blocking/presentation cadence and loop scheduling."),
            ["event_loop_max_wait_ms"] = new(nameof(Settings.EventLoopMaxWaitMs), ReplaySettingImpact.InputChanging, "GameController.cs:251: Changes maximum update wait and input/time cadence."),
            ["event_loop_idle_wait"] = new(nameof(Settings.EventLoopIdleWait), ReplaySettingImpact.InputChanging, "GameController.cs:253: Changes update wake scheduling and time sampling."),
            ["event_loop_idle_max_wait_ms"] = new(nameof(Settings.EventLoopIdleMaxWaitMs), ReplaySettingImpact.InputChanging, "GameController.cs:260: Changes idle update deadlines and time sampling."),
            ["asset_ready_wake"] = new(nameof(Settings.AssetReadyWake), ReplaySettingImpact.InputChanging, "Loop/AssetWake.cs:39: Changes asset-ready wake timing and frame availability."),
            ["chunk_ring_prefetch"] = new(nameof(Settings.ChunkRingPrefetch), ReplaySettingImpact.InputChanging, "Game/Map/Map.cs:474: Changes chunk prefetch traversal and asset availability."),
            ["asset_prefetch_on_packet"] = new(nameof(Settings.AssetPrefetchOnPacket), ReplaySettingImpact.InputChanging, "Game/Ecs/LookPrefetch.cs:77: Changes packet-driven asset request traversal/availability."),
            ["mobile_fade_in"] = new(nameof(Settings.MobileFadeIn), ReplaySettingImpact.InputChanging, "Game/Ecs/MobileFadeIn.cs:40: Changes mobile alpha state over time and visibility."),
            ["item_fade_in"] = new(nameof(Settings.ItemFadeIn), ReplaySettingImpact.InputChanging, "Game/Ecs/ItemFadeIn.cs:32: Changes item AlphaHue state and visibility on spawn."),
            ["fade_time_based"] = new(nameof(Settings.FadeTimeBased), ReplaySettingImpact.InputChanging, "Game/Scenes/FadeTiming.cs:31: Changes fade advancement from frame count to elapsed time."),
            ["idle_on_spawn"] = new(nameof(Settings.IdleOnSpawn), ReplaySettingImpact.InputChanging, "Game/Ecs/IdleOnSpawn.cs:32: Changes spawned mobile animation state."),
            ["view_margin"] = new(nameof(Settings.ViewMargin), ReplaySettingImpact.InputChanging, "Game/Scenes/ViewMargin.cs:223: Expands object coverage/traversal beyond tile bounds."),
            ["chunk_light_cache"] = new(nameof(Settings.ChunkLightCache), ReplaySettingImpact.InputChanging, "Game/Scenes/ChunkLightCache.cs:25: Replaces light membership traversal with cached chunk rows."),
            ["view_margin_cull"] = new(nameof(Settings.ViewMarginCull), ReplaySettingImpact.InputChanging, "Game/Scenes/ViewMargin.cs:177: Changes object culling at view edges."),
            ["view_margin_walk"] = new(nameof(Settings.ViewMarginWalk), ReplaySettingImpact.InputChanging, "Game/Scenes/ViewMargin.cs:94: Changes object walk bounds/order for view margins."),
            ["view_margin_body"] = new(nameof(Settings.ViewMarginBody), ReplaySettingImpact.InputChanging, "Game/Scenes/ViewMargin.cs:89: Changes mobile body coverage used for visibility."),
            ["light_occlusion"] = new(nameof(Settings.LightOcclusion), ReplaySettingImpact.InputChanging, "Game/Scenes/GameSceneLightOcclusion.cs:121: Enables occluder object collection/traversal and masking visibility."),
            ["light_occlusion_cache"] = new(nameof(Settings.LightOcclusionCache), ReplaySettingImpact.InputChanging, "Game/Scenes/GameSceneLightOcclusion.cs:178,521: Replaces occluder traversal with cached membership/results."),
            ["light_occlusion_bake"] = new(nameof(Settings.LightOcclusionBake), ReplaySettingImpact.RenderingOnly, "Game/Scenes/GameSceneLightBake.cs:38: Replaces stencil rendering with cached atlas quads of the same collected light/occluder set."),
            ["light_occlusion_bake_world_phase"] = new(nameof(Settings.LightOcclusionBakeWorldPhase), ReplaySettingImpact.RenderingOnly, "Game/Scenes/GameSceneLightBake.cs:47: Changes bake phase key/quad sample placement for the same lights."),
            ["light_alpha_fade"] = new(nameof(Settings.LightAlphaFade), ReplaySettingImpact.InputChanging, "Game/Scenes/GameSceneLightOcclusion.cs:135: Changes light alpha and occluder mask membership/visibility thresholds."),
            ["light_range"] = new(nameof(Settings.LightRange), ReplaySettingImpact.InputChanging, "Game/Scenes/LightRange.cs:42: Culls/ranks lights by range and budget."),
            ["light_range_tiles"] = new(nameof(Settings.LightRangeTiles), ReplaySettingImpact.InputChanging, "Game/Scenes/GameScene.cs:532: Changes which lights are in range."),
            ["light_budget"] = new(nameof(Settings.LightBudget), ReplaySettingImpact.InputChanging, "Game/Scenes/GameScene.cs:1615: Changes how many ranked lights survive culling."),
            ["light_batch"] = new(nameof(Settings.LightBatch), ReplaySettingImpact.RenderingOnly, "Game/Scenes/GameScene.cs:2082: Groups the same collected lights into batches/passes."),
            ["legacy_instanced_sprites"] = new(nameof(Settings.LegacyInstancedSprites), ReplaySettingImpact.RenderingOnly, "Game/Scenes/LegacyInstancedSprites.cs:38; Game/Scenes/RenderLists.cs:371: Encodes the same render lists as instances instead of expanded quads."),
            ["legacy_chunk_items"] = new(nameof(Settings.LegacyChunkItems), ReplaySettingImpact.RenderingOnly, "Game/Scenes/LegacyChunkItems.cs:18: Selects resident chunk instance submission for the same prepared items (Phase B)."),
            ["worldmap_idle_loop"] = new(nameof(Settings.WorldMapIdleLoop), ReplaySettingImpact.InputChanging, "Game/UI/Gumps/WorldMapGump.cs:381: Changes map update deadlines/entity pruning cadence."),
            ["event_loop_linux"] = new(nameof(Settings.EventLoopLinux), ReplaySettingImpact.InputChanging, "GameController.cs:150: Selects Linux update wake scheduling and input/time cadence."),
            ["event_loop_macos"] = new(nameof(Settings.EventLoopMacOS), ReplaySettingImpact.InputChanging, "GameController.cs:133: Selects macOS update wake scheduling and input/time cadence."),
            ["art_container_prefetch"] = new(nameof(Settings.ArtContainerPrefetch), ReplaySettingImpact.InputChanging, "Game/Map/ContentsArt.cs:62: Changes container asset request traversal and readiness before control construction."),
            ["gump_decode_budget"] = new(nameof(Settings.GumpDecodeBudget), ReplaySettingImpact.InputChanging, "Client.cs:152: Changes decode admission/waits and UI availability timing."),
            ["gump_layout_v2"] = new(nameof(Settings.GumpLayoutV2), ReplaySettingImpact.InputChanging, "Game/UI/Gumps/GumpFactory.ServerGumpV2.cs:37: Selects parser/control-tree construction, before the drawable UI set is determined."),
            ["gump_layout_cache"] = new(nameof(Settings.GumpLayoutCache), ReplaySettingImpact.InputChanging, "Game/UI/Gumps/GumpLayoutCache.cs:33: Selects parsed layout/control input before the drawable set is determined."),
            ["gump_resend_patch"] = new(nameof(Settings.GumpResendPatch), ReplaySettingImpact.InputChanging, "Game/UI/Gumps/GumpResendPatch.cs:35: Preserves typed text, selections and scroll state across resend."),
            ["item_prep_rows"] = new(nameof(Settings.ItemPrepRows), ReplaySettingImpact.InputChanging, "Game/Scenes/ItemPrep.cs:44: Selects world item data reads during traversal preparation before the drawable set is determined."),
            ["item_pick_early_reject"] = new(nameof(Settings.ItemPickEarlyReject), ReplaySettingImpact.InputChanging, "Game/Scenes/ItemPick.cs:44: Changes pick-test traversal/rejection and selected input target."),
            ["anim_frame_count_tables"] = new(nameof(Settings.AnimFrameCountTables), ReplaySettingImpact.InputChanging, "Game/Ecs/AnimFrameCount.cs:46: Selects frame count input to animation advancement."),
            ["anim_atlas_lru"] = new(nameof(Settings.AnimAtlasLru), ReplaySettingImpact.RenderingOnly, "Game/AnimAtlasLruSetup.cs:37: Evicts/reloads texture pages for the same animation sprites without changing animation selection."),
            ["atlas_lru"] = new(nameof(Settings.AtlasLru), ReplaySettingImpact.RenderingOnly, "Game/AtlasLruSetup.cs:50: Evicts/reloads raster atlas pages for the same art/glyph draws."),
            ["shared_cliloc"] = new(nameof(Settings.SharedCliloc), ReplaySettingImpact.InputChanging, "Game/SharedClilocSetup.cs:38: Selects semantic cliloc reads before UI construction."),
            ["opl_request_budget"] = new(nameof(Settings.OplRequestBudget), ReplaySettingImpact.InputChanging, "Network/OplRequestQueue.cs:121: Changes property request timing/order and incoming object metadata."),
            ["walk_maxz_continue"] = new(nameof(Settings.WalkMaxZContinue), ReplaySettingImpact.InputChanging, "Game/Scenes/WalkMaxZ.cs:54: Changes tile walk termination and which objects survive max-Z culling."),
            ["depth_model"] = new(nameof(Settings.DepthModel), ReplaySettingImpact.InputChanging, "Game/Ecs/ItemSpriteExtract.cs:410: Changes extracted geometric depth/shape records and object visibility."),
            ["land_surface_clip"] = new(nameof(Settings.LandSurfaceClip), ReplaySettingImpact.InputChanging, "Game/Scenes/LandSurfaceClip.cs:26: Changes land occlusion/depth visibility of objects."),
            ["wet_surface_depth"] = new(nameof(Settings.WetSurfaceDepth), ReplaySettingImpact.InputChanging, "Game/Ecs/MobileAnimationSystem.cs:171: Scans tile water state and changes cached submerged mobile state/depth."),
            ["mobile_wall_order"] = new(nameof(Settings.MobileWallOrder), ReplaySettingImpact.InputChanging, "Game/Ecs/MobileAnimationSystem.cs:173: Scans nearby walls and changes cached mobile strip state/visibility."),
            ["mobile_strip_order"] = new(nameof(Settings.MobileStripOrder), ReplaySettingImpact.InputChanging, "Game/Ecs/MobileSpriteExtract.cs:628: Changes extracted mobile strip depth records and visibility/order."),
            ["effect_mobile_order"] = new(nameof(Settings.EffectMobileOrder), ReplaySettingImpact.InputChanging, "Game/Scenes/EffectMobileOrder.cs:28: Changes effect conflict traversal and object depth/visibility decisions."),
            ["step_drain"] = new(nameof(Settings.StepDrain), ReplaySettingImpact.InputChanging, "Game/Ecs/StepDrain.cs:82: Changes mobile step duration, backlog and position interpolation state."),
            ["span_reader"] = new(nameof(Settings.SpanReader), ReplaySettingImpact.InputChanging, "Network/SpanBuffers.cs:40: Changes semantic packet decode path/error handling before world state."),
            ["net_ring"] = new(nameof(Settings.NetRing), ReplaySettingImpact.InputChanging, "Network/NetRings.cs:29: Changes packet framing, receive/send scheduling and disconnect policy."),
            ["text_string_cache"] = new(nameof(Settings.TextStringCache), ReplaySettingImpact.InputChanging, "Game/TextStringCache.cs:42: Selects semantic packet text decode path before UI/object content is determined."),
            ["encryption"] = new(nameof(Settings.Encryption), ReplaySettingImpact.InputChanging, "GameController.cs:404: Selects network decoding of world input."),
            ["files_override"] = new(nameof(Settings.OverrideFile), ReplaySettingImpact.InputChanging, "Client.cs:229: Selects semantic asset overrides (forbidden by replay admission)."),
            ["world_renderer_resolved"] = new(nameof(Settings.WorldRenderer), ReplaySettingImpact.RenderingOnly, "RendererStartup.cs:53: Records the resolved rasterization backend."),
            ["world_renderer_override"] = new(nameof(Settings.WorldRendererOverride), ReplaySettingImpact.RenderingOnly, "RendererStartup.cs:53: Overrides rasterization backend selection for this run."),
            ["use_gpu_world_renderer"] = new(nameof(Settings.UseGpuWorldRenderer), ReplaySettingImpact.RenderingOnly, "Configuration/Settings.cs:156: Derived renderer-selection predicate with no independent captured value."),
        });

    internal static ReplaySettingImpact Classify(string key) =>
        Entries.TryGetValue(key, out var entry) ? entry.Impact : ReplaySettingImpact.InputChanging;
}
#endif
