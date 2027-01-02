# Settings

Every key of `settings.json`. The defaults come from `src/MUOC.Client/Configuration/Settings.cs`. The file lies in the folder the client is started from (normally the program's own), or where `-settings <file>` says. A command-line argument starts with `-` or `--`, takes one value (`-name value` or `-name=value`), and wins over the file.

- **Low, Medium, High** after a default: the lowest graphics preset that turns the key on (for Low, the only one). New installations start with Medium. The presets are in `Configuration/GraphicsTiers.cs`; changing one of their keys by hand shows as Custom.
- **Override and checker:** environment variables of developer builds. `MUOC_<NAME>=1|0` overrides the key; a name with `CHECK` compares the new way with the old one and logs differences ([developer-tools.md](developer-tools.md)).
- Players find what to try and what to look for in [../testing/switches.md](../testing/switches.md).

**A new switch** starts off, with the old way kept beside it and a checker. It needs a line here and in the players' list, an entry in `Replay/ReplaySettingClassifications.cs` (a test checks this), and tests for both states. When it has been on by default for a while, the old way, the switch and the checker are removed. A `settings.json` that still names a removed key loads normally.

## Connection and login

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `ip`, `port` | `127.0.0.1`, `2593` | Server address. Command line `-ip`, `-port`. |  |
| `username`, `password` | empty | Account. `password` is stored encrypted for this computer. `-username`, `-password` (visible in the process list), `-password_enc` (already encrypted). [More](runbook.md#run-the-client-against-a-pack) |  |
| `saveaccount` | `false` | Keep the account in the file. `-saveaccount`. |  |
| `autologin` | `false` | Log in at the start. `-autologin`. |  |
| `reconnect`, `reconnect_time` | `false`, `1` | Log in again after a lost connection, and the seconds between two tries. |  |
| `lastservernum`, `last_server_name` | `1`, empty | The shard chosen last. |  |
| `ignore_relay_ip` | `false` | Stay on the login server's address when it hands over to the game server. |  |
| `clientversion` | empty | Protocol version, for example `7.0.103.0`. Empty: the pack's `sourceClientVersion`. `-clientversion`. [More](runbook.md#run-the-client-against-a-pack) |  |
| `encryption` | `0` | Packet encryption, as the number of an `EncryptionType`. [More](network.md) |  |
| `login_music`, `login_music_volume` | `true`, `70` | Music on the login screen. |  |

## Files

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `pack` | empty | The pack folder. `-pack`. [More](runbook.md#run-the-client-against-a-pack) |  |
| `ultimaonlinedirectory` | empty | Optional folder of loose customisation files. `-uopath`. [More](runbook.md#run-the-client-against-a-pack) |  |
| `files_override` | empty | A file that names replacements for single text and def files. `-filesoverride`. |  |
| `loose_files` | `true` | `false`: read nothing from `files_override`, the UO folder or the world map files beside the client. [More](signed-packs.md#client-settings) |  |
| `profilespath` | empty | Folder of the profiles. `-profilespath` sets it for one run. |  |
| `lang` | empty | Language of the texts (three letters). Empty: chosen from the system and the pack. Options > General > Language sets it; it applies on the next start. |  |
| `settings_version` |  | Written by the client, to change old defaults once. Do not edit. |  |
| `pack_signature` | `off` | `off`, `warn` or `require`: what the start does with the pack's signature. [More](signed-packs.md#client-settings) |  |
| `pack_keys` | `[]` | Fingerprints of the trusted keys. [More](signed-packs.md#client-settings) |  |
| `pack_report` | `false` | Answer a shard that asks which pack the client uses. [More](signed-packs.md#shard-messages) |  |

## Window, sound and what draws

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `window_position`, `window_size`, `is_win_maximized` |  | The window as it was closed. [More](displays-and-device-loss.md#the-monitor) |  |
| `window_display` | empty | The monitor the window opens on: index or name. `-display`. [More](displays-and-device-loss.md#the-monitor) |  |
| `screen_scale` | `1` | Size of the game's windows and texts (Options). |  |
| `run_mouse_in_separate_thread` | `true` | Use the system's cursor, which does not wait for a frame. |  |
| `world_renderer` | `auto` | `auto`, `gpu` or `compatibility`. `-worldrenderer` for one run. [More](renderers.md#choosing-the-renderer) |  |
| `graphics_backend` | `fna` | What draws: `fna`, `gles`, `sdlgpu` or `auto`. [More](renderers.md#choosing-the-backend) | `MUOC_GRAPHICS_BACKEND` |
| `force_driver` | `0` | `1` OpenGL, `2` Vulkan, `0` the backend's own choice. [More](renderers.md#choosing-the-backend) |  |
| `own_window` | `false` | The client opens its window and runs its frames itself instead of through FNA. Needed by every backend but `fna`. Read at the start. [More](graphics-interface.md) | `MUOC_OWN_WINDOW` |
| `sdl_audio` | `false` | Sound and music through SDL3 instead of FAudio. Read at the start. |  |
| `device_recreate` | `false` | Make a new device after a loss. With `gles` and `sdlgpu`. [More](graphics-interface.md#a-new-device-after-a-loss) |  |
| `performance_log` | `false` | A `[perf]` line each minute, one for each very slow frame, and the settings that are not the defaults. In every build. Read at the start. [More](../testing/README.md#what-the-log-tells-us) |  |

## Frame rate and loop

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `fps` | `0` | Frame limit; `0` is none. `-fps`. [More](frame-loop.md) | `MUOC_FPS` |
| `vsync` | `true` | Wait for the monitor. `-vsync`. [More](frame-loop.md) |  |
| `vsync_mailbox` | `false` | With `vsync`: show the newest frame without waiting, timed to the monitor's refresh. [More](frame-loop.md) | `MUOC_MAILBOX_LOCK` `MUOC_PRESENT_MARKER` |
| `present_rate_multiple` | `1` | With the event loop: frames for each monitor refresh while something moves, `1` to `4`. [More](frame-loop.md) | `MUOC_MOTION_RATE_CHECK` |
| `present_at_display_rate` | `true` | Without vsync and limit: no more frames than the monitor shows. [More](frame-loop.md) | `MUOC_PRESENT_CAP_CHECK` |
| `vsync_present_on_change` | `true` | With `vsync` and `present_at_display_rate`: draw only when something changed. [More](frame-loop.md) | `MUOC_VSYNC_PRESENT_CHECK` |
| `skip_draw_when_minimized` | `true` | A minimized window is not drawn. [More](frame-loop.md) |  |
| `throttle_update_when_inactive` | `false` | Without the event loop: an inactive or minimized client updates about 80 times a second. No effect on Windows, where the event loop always runs. [More](frame-loop.md) |  |
| `event_loop_max_wait_ms` | `16` | The longest wait without an update. [More](frame-loop.md) |  |
| `event_loop_idle_wait`, `event_loop_idle_max_wait_ms` | `true`, `250` | Wait until the next known deadline when nothing goes on, and the longest such wait. [More](frame-loop.md) | `MUOC_LOOP_IDLE_CHECK` |
| `event_loop_linux`, `event_loop_macos` | `false` | The event loop on these systems. Windows always has it. [More](frame-loop.md) | `MUOC_EVENT_LOOP_MACOS` |
| `asset_ready_wake` | `false` | Draw again as soon as a missing picture has loaded. [More](frame-loop.md) | `MUOC_ASSET_READY_WAKE` `MUOC_ASSET_WAKE_CHECK` |
| `worldmap_idle_loop` | `false` | With `event_loop_idle_wait`: an open world map does not keep the loop awake. [More](frame-loop.md) | `MUOC_WORLDMAP_IDLE_CHECK` `MUOC_WORLDMAP_IDLE_LOOP` |

## Network

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `span_reader` | `true` | Read and write packets with `SpanReader` and `SpanWriter`. Read at the start. [More](network.md) | `MUOC_SPAN_READER` `MUOC_SPAN_READER_CHECK` |
| `net_ring` | `false` | Ring buffers for received and sent bytes. Read at the start. [More](network.md) | `MUOC_NET_RING` `MUOC_NET_RING_CHECK` |
| `opl_request_budget` | `0` | Property requests for each second; `0`: one list, 15 a frame. Read at the start. [More](network.md) | `MUOC_OPL_REQUEST_BUDGET` `MUOC_OPL_SPREAD_CHECK` |

## Drawing order and depth

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `mobile_wall_order` | `false` | The lower part of a mobile stays behind walls and objects in front of it. [More](render-order.md#order-switches-in-detail) | `MUOC_MOBILE_WALL_ORDER` `MUOC_MOBILE_WALL_ORDER_CACHE_CHECK` `MUOC_MOBILE_WALL_ORDER_CHECK` |
| `mobile_strip_order` | `false` | A mobile's lowest rows stay behind a mobile one tile in front. [More](render-order.md#order-switches-in-detail) | `MUOC_MOBILE_STRIP_CHECK` `MUOC_MOBILE_STRIP_ORDER` |
| `effect_mobile_order` | `false` | An effect is wholly in front of or behind a mobile. [More](effect-mobile-order.md) | `MUOC_EFFECT_MOBILE_CHECK` |
| `pick_drawn_order` | `false` | The mouse picks what is drawn in front. [More](render-order.md#order-switches-in-detail) | `MUOC_PICK_DRAWN_ORDER` `MUOC_PICK_ORDER_CHECK` |
| `stable_tie_order` | `false` | Objects of equal depth keep one order: not changed by effects in view or by when items arrived. [More](render-order.md#order-switches-in-detail) | `MUOC_STABLE_TIE_ORDER` `MUOC_TILE_ORDER_CHECK` |
| `walk_maxz_continue` | `false` | A tall object no longer hides lower ones on its tile from the walk. [More](render-order.md#order-switches-in-detail) | `MUOC_WALK_MAXZ` `MUOC_WALK_MAXZ_CHECK` |
| `wet_surface_depth` | `false` | A mobile under a water surface is drawn submerged. [More](render-order.md#order-switches-in-detail) | `MUOC_WET_DEPTH_CHECK` `MUOC_WET_SURFACE_DEPTH` |
| `seasonal_graphics` | `true` | A server that sets character list flag 0x10000 gets the newer season trees and plants. Needs a pack whose season table has them. In winter the land gets snow, and eight areas of every map stay as they are. What blocks is `season_blocking`. [More](data-formats.md#static-and-season-render-authoring) | `MUOC_SEASONAL_GRAPHICS` (`force`: as if the server had set the flag) `MUOC_SEASONAL_GRAPHICS_CHECK` |
| `season_blocking` | `season` | What blocks, and the graphic a static is targeted with. `season`: what the season shows, as in the EA client and ModernUO; with the newer season art also the snow on the land. `map`: what is on the map, for a server that blocks by that (ServUO, UOAlive). Does not change what is drawn. | `MUOC_SEASON_BLOCKING` (`season` or `map`) |
| `classicuo_winter` | `true` | Winter as ClassicUO draws it: dead plants and snow. With the newer season art, only on what that leaves as it is. Off: as in the EA client. Only a look: it changes nothing that blocks. In Options; no override. | |
| `depth_model` | `false` | Depth for each pixel by the shape of the object. Development has stopped. [More](render-order.md#order-switches-in-detail) | `MUOC_CLIP_ORDER_CHECK` `MUOC_DEPTH_MODEL` |
| `land_surface_clip` | `false` | Cut sprites at the ground in front of them. [More](land-surface-clip.md) | `MUOC_LAND_CLIP_CHECK` `MUOC_LAND_SURFACE_CLIP` |
| `gpu_tie_order_explicit` | `false` | GPU renderer: written order for equal depths. [More](gpu-tie-order.md) | `MUOC_TIEKEY_CHECK` |

## Renderers

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `cot_gradient_shader` | `true` | The gradient circle of transparency in the shader, in both renderers. [More](renderers.md#circle-of-transparency) | `MUOC_COT_GRADIENT_SHADER_CHECK` |
| `cot_gradient_mesh_outside` | `true` | Compatibility: objects outside the gradient circle stay in the mesh. [More](renderers.md#circle-of-transparency) | `MUOC_COT_MESH_OUTSIDE_CHECK` |
| `gpu_shadow_source_parity` | `false` | GPU renderer: shadows by the rule of Compatibility. [More](renderers.md#gpu-renderer) | `MUOC_GPU_SHADOW_SOURCE_CHECK` |
| `gpu_force_point` | `false` | GPU renderer: point sampling at every scale, to find grid lines. [More](renderers.md#gpu-renderer) |  |
| `gpu_art_starvation` | `false` | GPU renderer: grow the art memory, else change to Compatibility and back. [More](asset-loading.md) | `MUOC_GPU_ART_STARVATION_CHECK` |
| `gpu_page_steps` | `false` | GPU renderer: art memory grows in small steps. [More](asset-loading.md) | `MUOC_GPU_PAGE_STEPS` |
| `legacy_instanced_sprites` | `true` | Compatibility: a sprite is 44 bytes instead of 192. [More](renderers.md#compatibility-renderer) | `MUOC_LEGACY_INSTANCED` `MUOC_LEGACY_INSTANCED_CHECK` |
| `legacy_flush_lazy`, `legacy_small_flush` | `true`, `0` | Compatibility: fewer changes of the shader program. [More](renderers.md#compatibility-renderer) | `MUOC_LEGACY_FLUSH_CHECK` `MUOC_LEGACY_FLUSH_LAZY` `MUOC_LEGACY_SMALL_FLUSH` |
| `legacy_chunk_items` | `false` | Compatibility: items that lie still are replayed. [More](renderers.md#compatibility-renderer) | `MUOC_LEGACY_CHUNK_ITEMS` `MUOC_LEGACY_CHUNK_ITEM_CHECK` |
| `land_ready` | `false` | Keep the last complete picture up to 250 ms while land loads. [More](renderers.md#both-renderers) | `MUOC_LAND_READY_CHECK` |
| `effect_pool` | `true` | Reuse effects that have ended. [More](renderers.md#both-renderers) | `MUOC_EFFECT_POOL` |
| `item_prep_rows`, `item_pick_early_reject` | `false` | Cheaper preparation and picking of items. [More](renderers.md#both-renderers) | `MUOC_ITEM_PICK_CHECK` `MUOC_ITEM_PICK_EARLY_REJECT` `MUOC_ITEM_PREP_CHECK` `MUOC_ITEM_PREP_ROWS` |
| `render_metadata` | `false` | Use the pack's facts for drawing. [More](render-placement-patches.md) | `MUOC_RENDER_METADATA_CHECK` |
| `render_group_metadata` | `false` | Use the pack's groups of pieces for the order. [More](render-groups.md) | `MUOC_RENDER_GROUP_CHECK` `MUOC_RENDER_GROUP_ORDER_CHECK` |
| `render_animation_phase` | `false` | A start phase for each animated object. Needs the High preset and `render_metadata`. [More](animation-phase.md) | `MUOC_RENDER_ANIMATION_PHASE_CHECK` |

## Lights and the edge of the view

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `light_occlusion` | `false`, Medium | A window's glow stays behind what covers it. [More](lights.md) | `MUOC_LIGHT_OCCLUSION` `MUOC_LIGHT_OCCLUSION_CHECK` |
| `light_occlusion_cache`, `light_occlusion_bake`, `light_occlusion_bake_world_phase` | `true` | Keep the result between frames. [More](lights.md) | `MUOC_LIGHT_OCCLUSION_BAKE` `MUOC_LIGHT_OCCLUSION_CACHE` `MUOC_LIGHT_OCCLUSION_CACHE_CHECK` `MUOC_LIGHT_OCC_BAKE_CHECK` `MUOC_LIGHT_OCC_BAKE_WORLD_PHASE` |
| `light_batch` | `false`, Medium | Lights that nothing covers in one batch. [More](lights.md) | `MUOC_LIGHT_BATCH` `MUOC_LIGHT_BATCH_CHECK` |
| `light_alpha_fade` | `false` | A window's glow fades with its wall. [More](lights.md) | `MUOC_LIGHT_ALPHA_FADE` `MUOC_LIGHT_ALPHA_FADE_CHECK` |
| `light_range`, `light_range_tiles`, `light_budget` | `false`, Low; `0`; `256` | Far lights fade out, and only the best are kept. [More](lights.md) | `MUOC_LIGHT_RANGE` `MUOC_LIGHT_RANGE_CHECK` |
| `chunk_light_cache` | `false` | Each map piece keeps its list of lights. [More](lights.md) | `MUOC_CHUNK_LIGHT_CACHE` `MUOC_CHUNK_LIGHT_CACHE_CHECK` |
| `view_margin`, `view_margin_walk` | `false`, High | Draw objects beside the view that reach into it, and walk only where they can. [More](lights.md) | `MUOC_VIEW_MARGIN` `MUOC_VIEW_MARGIN_CHECK` `MUOC_VIEW_MARGIN_WALK` `MUOC_VIEW_MARGIN_WALK_CHECK` |
| `view_margin_cull`, `view_margin_body` | `false` | Leave out what misses the view; a margin for each body's size. [More](lights.md) | `MUOC_VIEW_MARGIN_BODY` `MUOC_VIEW_MARGIN_BODY_CHECK` `MUOC_VIEW_MARGIN_CHECK` `MUOC_VIEW_MARGIN_CULL` |

## Movement and animation

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `step_drain` | `false` | Other mobiles walk at the pace the server sends. [More](movement.md) | `MUOC_STEP_DRAIN` `MUOC_STEP_DRAIN_CHECK` |
| `step_pace_slow` | `false` | With `step_drain`: slow walkers walk evenly. [More](movement.md) | `MUOC_STEP_PACE_SLOW` `MUOC_STEP_PACE_SLOW_CHECK` |
| `mobile_reentry_step` | `false` | A mobile that comes back into range walks in. [More](movement.md) | `MUOC_REENTRY_STEP` `MUOC_REENTRY_STEP_CHECK` |
| `mobile_fade_in`, `item_fade_in` | `false` | New mobiles and items fade in. [More](movement.md) | `MUOC_ITEM_FADE_IN` `MUOC_MOBILE_FADE_CHECK` `MUOC_MOBILE_FADE_IN` |
| `fade_time_based` | `true` | Fades take the same time at every frame rate. [More](movement.md) | `MUOC_FADE_TIME_BASED` |
| `idle_on_spawn` | `false` | A new mobile plays an idle animation at once. [More](movement.md) | `MUOC_IDLE_ON_SPAWN` |
| `anim_frame_count_tables` | `false` | GPU renderer: frame counts from the pack's tables. [More](movement.md) | `MUOC_ANIM_FRAME_COUNT_CHECK` `MUOC_ANIM_FRAME_COUNT_TABLES` |

## Loading and memory

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `asset_prefetch_on_packet` | `false` | Load a new look when its packet arrives. [More](asset-loading.md) | `MUOC_ASSET_PREFETCH_ON_PACKET` `MUOC_LOOK_PREFETCH_CHECK` |
| `chunk_ring_prefetch` | `false` | Load the land ahead of the player. [More](asset-loading.md) | `MUOC_CHUNK_RING_PREFETCH` |
| `art_container_prefetch` | `false` | Decode the pictures of a container on workers. [More](asset-loading.md) | `MUOC_ART_CONTAINER_PREFETCH` |
| `gump_decode_budget` | `false` | A budget of its own for gumps that are being decoded. [More](buffer-pools.md) | `MUOC_GUMP_BUDGET_CHECK` `MUOC_GUMP_DECODE_BUDGET` |
| `atlas_lru` | `true` | Art, gump, texture, light and font atlases free old pages. [More](asset-loading.md) | `MUOC_ATLAS_LRU` `MUOC_ATLAS_LRU_CHECK` |
| `anim_atlas_lru` | `false` | The same for the animations of Compatibility. [More](asset-loading.md) | `MUOC_ANIM_LRU` `MUOC_ANIM_LRU_CHECK` |
| `shared_cliloc` | `false` | Clients on one computer share the texts. [More](asset-loading.md) | `MUOC_SHARED_CLILOC` `MUOC_SHARED_CLILOC_CHECK` |
| `art_layout_cache` | `false` | A tidied copy of an updated pack's art. [More](asset-loading.md) | `MUOC_ART_LAYOUT_CACHE` `MUOC_ART_LAYOUT_CHECK` |

## Gumps, text and maps

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `ui_gump_dirty` | `false` | Skip the walk of simple gumps that did not change. [More](user-interface.md) | `MUOC_UI_CACHE_CHECK` `MUOC_UI_DIRTY_CHECK` |
| `text_quad_cache` | `false` | Keep the letters' positions of an unchanged text. [More](user-interface.md) | `MUOC_TEXT_QUAD_CHECK` |
| `text_string_cache` | `true` | Keep texts from the server that repeat. [More](user-interface.md) | `MUOC_TEXT_CACHE_CHECK` `MUOC_TEXT_STRING_CACHE` |
| `gump_layout_v2` | `false` | Read a server gump's layout in one pass. [More](user-interface.md) | `MUOC_GUMP_LAYOUT_CHECK` `MUOC_GUMP_LAYOUT_V2` |
| `gump_layout_cache`, `gump_resend_patch` | `false` | With `gump_layout_v2`: keep layouts; update an open gump in place. [More](user-interface.md) | `MUOC_GUMP_LAYOUT_CACHE` `MUOC_GUMP_LAYOUT_CHECK` `MUOC_GUMP_RESEND_CHECK` `MUOC_GUMP_RESEND_PATCH` |
| `world_map_tiles` | `false` | Draw the world map from tiles. A map larger than the graphics device's largest texture always uses them. [More](user-interface.md) | `MUOC_WORLD_MAP_TILES` `MUOC_WORLD_MAP_TILES_CHECK` |
| `world_map_ground_textures` | `true` | With `world_map_tiles`: real ground when zoomed in. [More](user-interface.md) | `MUOC_WORLD_MAP_GROUND_TEXTURES` |

## Development

| Key | Default | What it does | Override and checker |
|---|---|---|---|
| `replay_schedule` | `false` | Allows a replay session. Only in developer builds. [More](replay.md) | `MUOC_REPLAY_SCHEDULE_CHECK` |
