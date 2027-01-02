# Switches to test

New drawing, timing and network code is behind switches in `settings.json`. Most are off by default until enough players have tried them. This page lists the ones worth testing, what each changes and what counts as a failure. It changes with every test build; the [change log](#change-log) at the end says how. A switch that becomes permanent or is removed leaves the tables.

New here? Begin with the [start page](README.md). The [scenarios](scenarios.md) say what to do in the game, and each table below names the ones that fit. Developers find every key, checker and override in [../dev/settings.md](../dev/settings.md).

## How to change a switch

1. **Close the client.** It writes `settings.json` back when it exits, so changes made while it runs are lost.
2. Open `settings.json` next to `muoc.exe` (or the file you pass with `-settings <file>`).
3. Add or change the key, for example `"mobile_wall_order": true,`. Keys the file does not have yet can be added anywhere inside the outer `{ }`.
4. Start the client and test.
5. To compare, close the client, set the key to `false` and test the same spot again.
6. [Report](README.md#6-report) what you saw, also if there was no difference.

Tips:

- **Keep a copy** of your working `settings.json`. A file that fails to load is copied to `settings.json.bak`.
- **Graphics quality presets rewrite some switches.** Picking Low, Medium or High under Options > Video sets `light_range`, `light_occlusion`, `light_batch`, `view_margin` and `view_margin_walk`, and turns `render_animation_phase` off. Options then shows "Custom" if you changed any of them by hand. Don't pick a preset in the middle of a test.
- **Change one thing at a time**, or a block of related switches together as listed below.
- **Which renderer you are on matters.** Options > Video shows the active renderer (GPU or Compatibility). You can force one with `"world_renderer": "gpu"` or `"compatibility"`, or for one run with `-worldrenderer gpu` on the command line. Several switches only act on one renderer.

## Drawing order: feet, walls, effects

Scenarios: [D1](scenarios.md#d1-walls-doors-and-stairs), [D2](scenarios.md#d2-mounts-and-crowds), [D3](scenarios.md#d3-spells-around-people), [D4](scenarios.md#d4-hills-and-water), [D5](scenarios.md#d5-roofs-and-upper-floors), [D7](scenarios.md#d7-click-what-you-see).

Problems these fix: feet or hooves showing on the front of a wall, a horse's legs showing through a player standing in front of it, spell effects cutting through a body halfway.

| Switch | What it changes | Where to look |
|---|---|---|
| `mobile_wall_order` | A mobile's lower body (feet, robe hem, hooves, a large creature's legs) is drawn behind a wall, door or tall static in front of it. | Walk along house walls, through doorways, up and down stairs; large creatures (dragons, ogres) next to walls. Fail: feet drawn over the wall's front face, or a body cut off where nothing is in front of it. |
| `mobile_strip_order` | The bottom of a mobile no longer draws over a mobile standing one tile in front of it. | Stand south or east of a horse or a pack animal; crowds at banks. Fail: legs showing through the person in front, or feet disappearing into the floor. |
| `effect_mobile_order` | A spell or field effect is drawn either completely in front of or completely behind a mobile, mount and rider included. | Cast fields, explosions and summons around mounted players and creatures. Fail: an effect slicing a body in two. |
| `pick_drawn_order` | Clicking where two objects overlap picks the one you can see in front. | Click a mobile standing in front of a wall or tree. Fail: the click picks the object behind. |
| `stable_tie_order` | Symbols, rugs and other flat items on a floor stay on top of it. See-through things no longer change their place when a spell effect appears. | Stand still near see-through teleporter symbols on a house floor while others cast spells, then walk away and come back. Also look at faded walls and trees. Fail: something blinks, or lies under the floor. |
| `seasonal_graphics` | On a server with seasonal content, trees and plants get the newer season art: icy trees in winter, snow on evergreens, more colours in fall. Needs a newly converted pack. | A forest in spring, fall and winter, with both renderers. Fail: you walk through a tree trunk or are stopped by nothing, a trunk stands without its leaves, or the renderers show different trees. A row you changed in `seasons.txt` must still win. |
| `season_blocking` | `season` (default): what blocks you follows the season, as in the EA client: in Felucca (desolation) saplings are gravestones that block and small palms are wood you can walk over. `map`: what is on the map blocks, for servers that do not follow the season (ServUO, UOAlive); the picture stays the same, so a few snow piles block there. It also decides the graphic you target a tree with. | On a ModernUO server that has this rule, walk over saplings and small palms in Felucca, and chop trees in every season. With the newer season art, walk over snowy rock edges in winter. Fail: you are pulled back, or a target is refused. |
| `classicuo_winter` | Winter looks as in ClassicUO, with dead plants and snow. On by default, in Options; off shows winter as the EA client does. With the newer season art it covers what that leaves as it is. | In winter, change "Winter as in ClassicUO" in Options. Fail: the picture does not change at once, or the two renderers differ. |
| `walk_maxz_continue` | Objects below a tall object on the same tile are no longer dropped when you are under a roof or in a multi-level building. | Inside houses with upper floors, dungeons with layered tiles. Fail: missing floor pieces or items. |
| `wet_surface_depth` | A mobile standing in water is drawn submerged, without floating feet. | Shallow water, swamps, fountains. |

These four are alternatives and **must not be combined**, so test them one at a time with the others off:

| Switch | Notes |
|---|---|
| `depth_model` | Per-pixel depth. Development of this one has stopped. Leave it off unless asked. `mobile_wall_order`, `mobile_strip_order` and `effect_mobile_order` need it off. |
| `land_surface_clip` | Every sprite is cut against the ground surface, so hills in front hide what is behind them. Both renderers. Not with MSAA. |
| `gpu_tie_order_explicit` | GPU renderer only. A different way to settle objects that tie in depth. Refused while `land_surface_clip` is on. |

## Edges of the screen

Scenarios: [D8](scenarios.md#d8-edges-of-the-screen).

| Switch | What it changes | Where to look |
|---|---|---|
| `view_margin` | Trees, roofs and tall statics just outside the screen edge are drawn whole instead of popping in. On in the High preset. | Walk through forests and towns and watch the screen edges. Fail: art popping in at the edges with it on, or missing objects. |
| `view_margin_walk` | With `view_margin`: a cheaper way to do the same. Should look identical. | As above, and watch the frame rate in dense forests. |
| `view_margin_cull` | With `view_margin`, Compatibility renderer: skips off-screen ground and statics. Should look identical. | As above. |
| `view_margin_body` | With `view_margin`: large creatures are drawn from further out, humans less. | Large creatures walking in from the screen edge. Fail: a creature popping in late. |

## Lights

Scenarios: [D9](scenarios.md#d9-lights-at-night).

| Switch | What it changes | Where to look |
|---|---|---|
| `light_occlusion` | A lit window's glow on a far wall no longer shines through the wall in front of it. Lamps, candles and torches are not affected. On unless you use the Low preset. | Towns at night (Options: turn off the light level override), rows of houses with lit windows. |
| `light_batch` | With `light_occlusion`: faster drawing of the same lights. Should look identical. | As above. |
| `light_alpha_fade` | Window glows fade with their wall when the circle of transparency or a roof fade hides the wall, so no glows float in the air. | Night, inside houses, circle of transparency on. |
| `light_range` | Lights far from your character fade out, and at most `light_budget` (default 256) lights are drawn. On in the Low preset. | Zoomed out at night in a large city. Fail: lights near you vanishing or flickering. |
| `chunk_light_cache` | A faster light search. Should look identical. | Night, walking between areas. Fail: lights missing after a season change or a long walk. |

## Movement and animation

Scenarios: [M1](scenarios.md#m1-following-someone), [M2](scenarios.md#m2-the-edge-of-your-view), [M3](scenarios.md#m3-appearing-and-disappearing).

| Switch | What it changes | Where to look |
|---|---|---|
| `step_drain` | Other players and creatures walk at the pace the server actually sends them, instead of a fixed table speed with stop-start jerks. | Follow other players walking and running, mounted and on foot; busy areas with lag spikes. Fail: mobiles jumping, sliding or moving at the wrong speed. |
| `step_pace_slow` | With `step_drain`: slow walkers (pets, NPCs on slow shards) walk smoothly instead of walk-stop-walk. | Pets following you, escorted NPCs. |
| `mobile_reentry_step` | A mobile that steps out of range and right back in walks the step instead of popping in. | Stand at the edge of your view range near someone walking along it. |
| `mobile_fade_in` | New mobiles fade in from invisible (the classic behaviour). Off (default) they appear at once, which avoids the horse flashing when someone dismounts. | Mount and dismount; mobiles walking into view. |
| `item_fade_in` | The same for items placed on the ground. | Dropping items, corpses appearing. |
| `idle_on_spawn` | A new mobile plays its first idle animation at once (classic behaviour). Off (default) idles are spread out, so a crowd does not fidget in sync. | Entering a town with many NPCs. |

## GPU renderer

Scenarios: [B3](scenarios.md#b3-gpu-and-compatibility-side-by-side), [L1](scenarios.md#l1-running-through-a-town), [L3](scenarios.md#l3-a-lot-of-different-art).

| Switch | What it changes |
|---|---|
| `gpu_shadow_source_parity` | Shadows are placed exactly as the Compatibility renderer places them. Compare shadows of mobiles and trees between the two renderers. |
| `gpu_art_starvation` | When the GPU runs out of room for art, the client grows it, falls back to Compatibility if it can't, and returns to GPU later. Watch for missing art, long freezes or a renderer switch message in very art-heavy areas (large cities, house-dense areas, zoomed out). |
| `gpu_page_steps` | GPU renderer only, read at startup. Its memory for world art and creatures starts small and grows in small steps instead of doubling: about 100 MB less video memory in ordinary play. Watch for a short hitch or art that comes in late while running through towns or meeting a crowd. |
| `anim_frame_count_tables` | Frame counts for animations come from the pack instead of a decoded cache. Fail: animations playing the wrong number of frames. |

## Compatibility renderer

Scenarios: [B3](scenarios.md#b3-gpu-and-compatibility-side-by-side), [U2](scenarios.md#u2-bags-and-paperdoll).

| Switch | What it changes |
|---|---|
| `legacy_small_flush` | Takes a number, try `32` (`0`, the default, is off): very small sprite batches are sent the old way. Should look identical. |
| `legacy_chunk_items` | Items that stay put are reused between frames. Fail: items not updating when moved, picked up or recoloured. |

## Pack render data

Scenarios: [D10](scenarios.md#d10-a-pack-with-drawing-facts).

These have an effect only with a pack that contains a `render` folder. If yours has none, skip them.

| Switch | What it changes |
|---|---|
| `render_metadata` | Uses the pack's hand-tuned placement, clipping, pose and shadow data for specific art. |
| `render_group_metadata` | Uses the pack's grouping of house and building pieces for drawing order. |
| `render_animation_phase` | Experimental. Needs the High preset and `render_metadata`. Picking any preset turns it off again. |

## Loading and pop-in

Scenarios: [L1](scenarios.md#l1-running-through-a-town), [L2](scenarios.md#l2-recall-and-gates), [M3](scenarios.md#m3-appearing-and-disappearing), [U2](scenarios.md#u2-bags-and-paperdoll), [U3](scenarios.md#u3-world-map).

| Switch | What it changes | Where to look |
|---|---|---|
| `asset_ready_wake` | A sprite that was still loading appears the moment it is ready instead of on the next frame. | Teleports, recalls, fast running. Fail: art stuck missing. |
| `chunk_ring_prefetch` | The map ahead of you loads before you reach it. | Run or ride fast across open land. Fail: black or missing ground at the edge. |
| `asset_prefetch_on_packet` | Creatures, equipment and items start loading when the server announces them. | Mobiles entering view, changing equipment. |
| `art_container_prefetch` | Container and paperdoll item art loads in the background. | Open large bags and bank boxes. Fail: icons missing or late. |
| `land_ready` | Keeps the last complete picture for up to 250 ms instead of showing ground with holes while it loads. | Recalls and gates. Fail: a frozen picture for longer than a moment. |
| `world_map_ground_textures` | On by default. Zoomed in to 2 or closer, the ground on the world map shows its real textures (cobblestones, grass, sand) instead of plain squares. Buildings and other objects keep plain colours. Takes effect when the map is opened again. | Zoom in on towns, forests and coasts, turned and straight, and drag around. Fail: wrong ground, lines between squares, plain squares that never turn into ground, stutter while dragging. |

## Names on the world map

Scenarios: [U4](scenarios.md#u4-names-on-the-world-map).

Not a switch in `settings.json`: right-click the world map and choose Names & Healthbars > Name style. It changes at once and is kept for each character.

| Style | What it looks like |
|---|---|
| Dark plate (default) | The name and the health bar together on a dark, see-through plate above the marker. |
| Outline | The name with a black outline above the marker, the health bar below it. |
| Plate and outline | The dark plate, and the name on it outlined too. |
| Classic | The thin names, small blue bars and square dots from before. |

In the first three you are a white diamond and everyone else is a round dot. The bar is green, and orange at half health or less.

Where to look: your own name, party and guild members near and far, on light and dark ground, with the map turned and straight, at every zoom. Fail: a name or bar cut off at the edge of the map or lying over its own marker, name colours you cannot tell apart, a style that is forgotten after logging in again.

## Server gumps

Scenarios: [U1](scenarios.md#u1-server-menus).

| Switch | What it changes | Where to look |
|---|---|---|
| `gump_layout_v2` | A new, faster reader for server gumps. | Every server gump you use: crafting, vendors, house menus, quest and shard-specific gumps. Fail: a gump that looks different, has missing parts or wrong text. |
| `gump_layout_cache` | With `gump_layout_v2`: gumps the server sends again open faster. | Crafting menus used repeatedly. |
| `gump_resend_patch` | With `gump_layout_v2`: when the server refreshes an open gump, what you typed, checkboxes and scroll position are kept. | Crafting menus, gumps with text entries that refresh. Fail: a gump not updating or a stale value. |

## Frame pacing: smooth motion without tearing

Scenarios: [M4](scenarios.md#m4-smooth-motion).

Test these only if walking or moving effects look uneven (a small hitch now and then that comes and goes) with your current vsync setting.

| Switch | What it changes |
|---|---|
| `vsync_mailbox` | With vsync on: the newest finished frame is shown at each refresh, so there is no tearing and the client never waits on the screen. On Windows each frame is timed to the monitor's refresh, so motion should be even. Works only where the graphics driver supports it, otherwise normal vsync is used; Options > Video shows the vsync mode in force. |
| `present_rate_multiple` | A number, 1 to 4 (default 1). While something moves (walking, projectiles, effects), this many frames are drawn per monitor refresh. Acts with `vsync_mailbox` or with vsync off; ignored with normal vsync. Costs that many times the CPU and GPU work while things move. Try it only if `vsync_mailbox` alone still hitches. |

Compare on the same walk (for example a straight run through a town, then a fight with projectiles):

1. Default: `"vsync": true`, `"vsync_mailbox": false`.
2. `"vsync": true, "vsync_mailbox": true`.
3. Only if 2 hitches: the same with `"present_rate_multiple": 3`.

Report for each: does walking look smooth or does it hitch, any tearing, and CPU and GPU use while walking and while standing still (Task Manager is fine). Say which monitors you have, the refresh rate of each, and whether G-Sync or FreeSync is on. Monitors at different refresh rates are especially useful to hear about.

## Frame loop, network and memory

Scenarios: [B2](scenarios.md#b2-the-short-tour), [L4](scenarios.md#l4-a-long-session), [N1](scenarios.md#n1-staying-connected), [U6](scenarios.md#u6-text), [W1](scenarios.md#w1-the-window), [W2](scenarios.md#w2-two-monitors), [W3](scenarios.md#w3-sound), [W4](scenarios.md#w4-a-reset-of-the-graphics-driver), [W5](scenarios.md#w5-several-clients), [P2](scenarios.md#p2-an-update-of-the-pack).

These should change nothing you can see. Report crashes, disconnects, stutter, input lag or memory growth.

| Switch | What it changes |
|---|---|
| `net_ring` | A new way of receiving and sending network data. Watch for disconnects and lag. |
| `opl_request_budget` | A number. Item property requests are spread out at this many per second, nearest and hovered first. Try `30`. Fail: tooltips slow to appear. |
| `throttle_update_when_inactive` | A minimized or background client uses less CPU. |
| `worldmap_idle_loop` | Less CPU with the world map open. |
| `event_loop_linux` | Linux only: a more efficient main loop. Check that input, sound and the network stay responsive. |
| `event_loop_macos` | macOS only: the same as `event_loop_linux`. |
| `own_window` | The client opens its window and runs its frames itself, instead of through the FNA library. Nothing should look or feel different. Try resizing, maximizing, minimizing, borderless, Alt+Tab, moving the window to another monitor, typing in chat, the quit button on the login screen and closing with the X. Fail: a wrong window size or position after a restart, a game area that does not fill the window, no typing, sound that stutters, settings not saved, or lag. The log says `window host: own` when it is on. |
| `sdl_audio` | Sound effects and music play through the SDL library instead of through FNA. They should sound the same. Try a crowded fight, music that loops, the volume sliders, Alt+Tab with background sounds off, and unplugging or switching headphones while music plays. Fail: clicks, stutter, music that stops, an effect cut off at its end, distortion when many sounds play at once, or no sound. The log says `sound output: SDL` when it is on. |
| `graphics_backend` | What draws the game. `"fna"` is the default. `"gles"` uses OpenGL ES 3.0 (not on macOS). `"sdlgpu"` uses Direct3D 12, or Vulkan if that does not start; with `"force_driver": 2` only Vulkan. `"auto"` takes the first that starts: OpenGL ES, Direct3D 12, Vulkan. On macOS both use Metal. All three need `"own_window": true`. `"gles"` also needs `"world_renderer": "compatibility"`. With `"world_renderer"` `"gpu"` or `"auto"`, `"sdlgpu"` and `"auto"` use Vulkan, or Direct3D 12 if that does not start. Please test both renderers. On macOS `"world_renderer"` `"auto"` is Compatibility; set `"gpu"` to test the other. A PC without a graphics driver, where the processor draws, gets Compatibility with `"auto"` too, and the log says `software graphics adapter`. With the GPU renderer look also at names, health bars, the target cursor and lights over the world, at art while you walk fast, and at a change of map. The picture should be the same. Try resizing, maximizing, minimizing, moving to another monitor, vsync on and off, screenshots, lights, the circle of transparency and the world map. Fail: a black or upside-down picture, wrong colours, missing sprites, flicker, or a lower frame rate. If it cannot start, a message says why and the client uses FNA; with `"auto"` only the log says so. `vsync_mailbox` has no effect with OpenGL ES. The log says `graphics backend: OpenGL ES ...` or `graphics backend: SDL_GPU ...` when it is on; please send that line with a report. After a reset of the graphics driver the picture stops and the window title says so (with Direct3D 12 the title does not change yet); close the window to log out, and settings are saved. |
| `device_recreate` | Needs `"graphics_backend"` `"gles"`, `"sdlgpu"` or `"auto"`. After a reset of the graphics driver the client goes on drawing, in a new window at the same place, instead of standing still until it is closed. The new window can stay black for up to 5 seconds. Please test whether it comes back with the same size and place, whether you are still logged in, whether keys and mouse work, and whether anything is missing or has wrong colours: the world, light, open windows, texts, the minimap, the world map and its icons. After three new devices within a minute the client waits 30 seconds or more before the next one, and after eight in all it asks for a restart in the title. If the window was maximized and another window had the focus, it comes back at the same place but not maximized. Tools that hold on to the game window, such as UOAssist-style helpers, may not find the new one. Please send the log lines with `[device-lost]` and `SDL_GPU`. |
| `anim_atlas_lru` | Compatibility renderer: animation memory is freed when unused. Watch memory over a long session and animations that briefly vanish. |
| `shared_cliloc` | Several clients on one machine share their text tables. |
| `art_layout_cache` | After several game updates, the client tidies its copy of the art in the background and uses it from the next start on, which saves video memory. Needs about 100 MB of disk for each game version, for at most two of them. Does nothing while `pack_signature` or `pack_report` is on. Watch for stutter in the first minute after an update, and for wrong or missing art after the next start. |
| `gump_decode_budget` | Limits memory used while many large gumps load at once. |
| `text_quad_cache`, `ui_gump_dirty`, `item_prep_rows`, `item_pick_early_reject` | Internal speed-ups. Should look identical. `ui_gump_dirty`: watch for gumps or the cursor not updating. |

## Signed packs and closed clients (optional)

Scenarios: [P1](scenarios.md#p1-a-signed-pack).

Signing is optional. With the defaults nothing changes, and an unsigned pack is a normal pack. A shard that wants these settings ships them with its download. Details and the limits are in [../dev/signed-packs.md](../dev/signed-packs.md).

| Switch | What it changes | Where to look |
|---|---|---|
| `pack_signature` | `"off"` (default), `"warn"` or `"require"`. `warn` says on the login screen when the pack's signature is missing or wrong. `require` does not start the client then. Both also check the pack's files after the start and say when some differ. | Try a signed and an unsigned pack. Fail: a good pack reported as changed, the client refusing a pack it should accept, a message that covers something on the login screens, or a slower start or stutter in the first minute. |
| `pack_keys` | The list of key fingerprints your shard gave you, for example `["p256:..."]`. Used with `pack_signature`. | With `require` and an empty list the client does not start. |
| `pack_report` | `false` by default. `true` lets a shard ask which pack you use. The client sends a hash of the pack's file list and the result of the file check, nothing about you or your computer, and tells you that it did. | Needs a server that asks. ModernUO does not yet. |
| `loose_files` | `true` by default. `false`: nothing is read from `files_override`, the UO folder or your world map files in `Data/Client` (your own markers are still read). The `Data/Client` `.txt` lists are still read. | Fail: missing professions or house customization pieces with a new pack. |

A shard can also forbid "Hide vegetation" and "Trees to stumps". The options are then greyed out. This needs no switch.

## Already on by default

These are on for everyone. Turn one off only if you suspect it is causing a problem, and report it if turning it off helps: `atlas_lru`, `span_reader`, `text_string_cache`, `present_at_display_rate`, `vsync_present_on_change`, `event_loop_idle_wait`, `skip_draw_when_minimized`, `fade_time_based`, `light_occlusion_cache`, `light_occlusion_bake`, `light_occlusion_bake_world_phase`, `cot_gradient_shader`, `cot_gradient_mesh_outside`, `effect_pool`, `legacy_instanced_sprites`, `legacy_flush_lazy`.

The two `cot_` switches act on Options > Circle of Transparency, type **Gradient**: watch the walls at the circle's edge. With `effect_pool`, watch for a spell effect with the wrong colour or target.

## Change log

- **2026-12-20:** First version. Removed `fixed_time_step` (never read) and `page_reserve_topup` (measured, kept off); a `settings.json` that still has them loads normally.
- **2026-12-20:** Added the frame pacing pair (`vsync_mailbox` + `motion_above_display_rate`).
- **2026-12-21:** On by default: `cot_gradient_shader`, `cot_gradient_mesh_outside`, `effect_pool`, `legacy_instanced_sprites`, `legacy_flush_lazy`. An existing `settings.json` is switched over once, the first time the new build starts; if you turn one off after that, it stays off.
- **2026-12-21:** `vsync_mailbox` times frames to the monitor's refresh. `present_rate_multiple` replaces `motion_above_display_rate` (use `3` for the old behaviour).
- **2026-12-21:** Added `world_map_tiles`.
- **2026-12-22:** Added `world_map_ground_textures`, on by default; it needs `world_map_tiles`.
- **2026-12-22:** World map: names, health bars and markers are easier to read. Name style in the map's menu chooses the look; Classic is the old one.
- **2026-12-23:** Added `own_window`, off by default. Turn it off again if the window misbehaves, and report what happened.
- **2026-12-24:** Added `art_layout_cache`.
- **2026-12-25:** The client writes its log to a file in the `Logs` folder and keeps the ten newest. Error messages in it are readable sentences.
- **2026-12-26:** Added `sdl_audio`, off by default.
- **2026-12-26:** Added `graphics_backend`, `"fna"` by default; `"gles"` tries OpenGL ES 3.0.
- **2026-12-26:** `graphics_backend` also takes `"sdlgpu"` (Direct3D 12 or Vulkan) and `"auto"`. The default stays `"fna"`.
- **2026-12-27:** `graphics_backend` `"sdlgpu"` and `"auto"` also work with the GPU renderer.
- **2026-12-27:** Added `device_recreate`, off by default: the client goes on after a reset of the graphics driver.
- **2026-12-26:** `sdl_audio`: short sound effects are no longer cut off at their end.
- **2026-12-27:** Added optional pack signing: `pack_signature` (`"off"` by default), `pack_keys`, `pack_report` (off) and `loose_files` (on). A shard can now forbid "Hide vegetation" and "Trees to stumps".
- **2026-12-28:** `graphics_backend` `"sdlgpu"` and `"auto"` use Metal on macOS, for both renderers (first test). `"world_renderer": "auto"` starts Compatibility where the processor draws.
- **2026-12-28:** `device_recreate` also works with OpenGL ES (`"graphics_backend": "gles"`).
- **2026-12-28:** Added `gpu_page_steps`.
- **2026-12-29:** Added `performance_log`, off by default, and a guide for testers.
- **2026-12-30:** The client has its own name. The program is `muoc` (was `cuo`), and developer variables start with `MUOC_` (was `CUO_`). The build option is `MuocDevTools` (was `CuoDevTools`). `settings.json`, profiles and packs stay as they are. The history of the branch was written anew: get a new copy of the source, `git pull` does not work once. The client is now on the default branch, `main`; `poc/modern-client-clean` is gone. This can happen again until the first release.
- **2026-12-30:** This page moved from `docs/public-testing.md`. New: the [scenarios](scenarios.md) and the [start page](README.md).
- **2027-01-01:** Added `stable_tie_order`, off by default.
- **2027-01-01:** `light_occlusion` and `light_batch` are on by default. An existing `settings.json` is switched over once, the first time the new build starts, unless it is on the Low preset; if you turn them off after that, they stay off. Fixed: a wall piece round the corner from a lit window or arrow slit went dark.
- **2027-01-02:** `cot_gradient_shader` now also works on the Compatibility renderer, which draws the same smooth Gradient circle as the GPU renderer. Lights behind a faded wall follow that circle too.
- **2027-01-02:** Floors inside the circle of transparency stay faintly visible instead of vanishing, and things under them can be seen and clicked. New option under Circle of Transparency, off by default: "Also see through the floor you stand on".
- **2027-01-02:** Fixed: without an audio device the client crashed some time after the start. It now plays on without sound.
- **2027-01-02:** Options > General has a language list: the system language, or any language of the pack. It sets `lang` and applies on the next start. It changes the game texts; the options themselves stay in English.
- **2027-01-01:** Added `seasonal_graphics`, on by default: it acts only when the server asks for the newer season art and the pack has it. Fixed: with snow on the ground, some land blocked or let you through differently from the server.
- **2027-01-02:** Fixed: the leaves of a tree could not be targeted (to chop it) in a season that changes how they look.
- **2027-01-02:** Added `seasonal_walking`, on by default: what blocks follows the season, as in the EA client. Turn it off on servers that do not (ServUO, UOAlive).
- **2027-01-02:** `seasonal_walking` also covers the newer season art and its snow, and targeting. `seasonal_graphics` draws that snow, and leaves the eight areas alone that the EA client leaves alone. Convert the pack again to get all of the newer trees.
- **2027-01-02:** Added the burnt season (client 7.0.114 and newer) and `classicuo_winter`, on by default, in Options. Saplings, small palms and fallen branches no longer change in winter: they blocked unlike what was shown. Two spring flowers are corrected, and from 7.0.114 on some fall leaves stay green, as in the EA client.
- **2027-01-02:** `seasonal_walking` is now `season_blocking`: `season` instead of `true`, `map` instead of `false`. The old key is ignored, so set the new one for ServUO and UOAlive. It no longer changes what is drawn.
- **2027-01-02:** Houses, custom houses and boats no longer change with the season, as in the EA client. Desolation is drawn only where it also blocks (west of x 6144). `classicuo_winter` also works with the newer season art, and no longer puts snow on land that blocks. Fixed: with a pack from before client 7.0.114, some snowy trees let you through.
- **2027-01-02:** `world_map_tiles` is gone: the world map is always drawn from tiles. The menu entry to reset the map cache is gone too; the PNGs in `Data/Client/MapsCache` are no longer used and can be deleted.
- **2027-01-02:** The minimap and the world map show the season, as the game view does: snow, bare trees, burnt land. `classicuo_winter` and `seasonal_graphics` count there too.
- **2027-01-02:** `classicuo_winter` covers slopes and rock edges with snow again, as in ClassicUO (brown and green tiles were left in the snow, for example at 3546 2477). Only the picture changes: what blocks is the same. Convert the pack again to get it with `render_metadata`.
