# Developer tools: variables, checkers, DevBench, session driver

## Environment variables

Checkers compare a new path with the old one and log mismatches. Do not measure performance with a checker on. Variables marked "Dev." work only with `MuocDevTools=true`; the others are read in every build. [settings.md](settings.md) names the override and the checker of each setting. This page has the checkers without a setting and those that need more words. The rest is explained with its subject:

| Subject | Page |
|---|---|
| Loop and frame rate | [frame-loop.md](frame-loop.md#checkers-and-variables) |
| Network, capture and replay | [network.md](network.md#capture-replay-and-trace) |
| Lights and the view margin | [lights.md](lights.md#checkers-and-overrides) |
| Movement and animation | [movement.md](movement.md#checkers-and-overrides) |
| Loading and atlases | [asset-loading.md](asset-loading.md) |
| Gumps, text and world map | [user-interface.md](user-interface.md) |
| A lost graphics device | [displays-and-device-loss.md](displays-and-device-loss.md#when-the-graphics-device-is-lost) |
| Writing a checker | [diagnostics.md](diagnostics.md) |

### Checkers

| Variable | Meaning |
|---|---|
| `MUOC_LAYER_CACHE_CHECK=1\|N` | Dev. Compare cached `LayerDecision` entries with a fresh decision on every hit (`N`: every Nth hit); logs `[layers] cache checks` every 5 s |
| `MUOC_MOBILE_UPDATE_CHECK=1\|stats` | Dev. Statistics of the mobile clock and the step system: counts and times |
| `MUOC_FUNNEL_CHECK=1` | Dev. Report writes to the class A fields that keep a setter (X/Y/Z and the other caches) and the Mobile's record helpers made outside the `WorldWriter` funnel |
| `MUOC_PREP_CHECK=1`, `MUOC_GPU_ITEM_CHECK=1\|every`, `MUOC_GPU_SKIP_CHECK` | Check the Gpu world prepare shortcuts against the full work |
| `MUOC_W5_CHECK=1`, `MUOC_MOBILE_CACHE_CHECK=1`, `MUOC_MOBILE_INPUT_CHECK=1` | Check the active item list, the mobile frame cache and the pushed inputs |
| `MUOC_ACTIVE_ITEMS_CHECK=1`, `MUOC_ANIM_ADVANCE_CHECK=1` | Dev. Compare the active item list with the `ItemActive` tags every frame; compare a corpse's animation component with the Item's fields before each advance |
| `MUOC_MOBILE_INPUT_BENCH=1` | Time the legacy and the pushed mobile input sample of the same mobile in the same frame (paired, 8 calls each, alternating which goes first); logged with the `[mobile-input-check]` timer |
| `MUOC_UI_CACHE_CHECK=1\|N` | Compare the UI render cache's target with a replay of its recordings every N frames (default 30). `MUOC_UI_CACHE_CHECK_DIR=<dir>` saves the first mismatches as PNGs. `MUOC_UI_CACHE_FORCE=1` counts every frame as changed, to measure what the cache costs when the UI never repeats. Dev. `MUOC_UI_DIRTY_CHECK=1` checks the gump recordings behind `ui_gump_dirty` |
| `MUOC_TILE_ORDER_CHECK=1\|every\|N`, `MUOC_RECYCLE_CHECK=1\|reuse` | Check the tile lists (order, links, no item, mobile or effect in a list), the dynamic tile index (entries valid and sorted, the merged walk in key order, every placed object reachable) and map object reuse |
| `MUOC_CLIP_ORDER_CHECK=1` | Dev. Compare the two depth models (`depth_model` off and on) on the pairs a mobile forms with the land and statics around it: about every 2 s one Gpu frame is armed, a standing mobile's animation layers are sampled every 4 px, and pairs whose order changes are logged as `[clip-order]` lines with a summary |
| `MUOC_ORDER_CHECK=1` | Dev. Long-lived order checker for individual wide statics, house/boat components, X/Y/Z item stacks and mobile parts. Overlap-only external splits plus intra-stack/mobile parity; Legacy summaries explicitly label parity as tie-only, GPU summaries as cross-renderer. Samples every 200 ms with fixed budgets; one detail/sample, 64/process, six summary lines/2 s. Complete observed pairs remain usable in partial samples; missing coverage is counted by cause. GEO/land and unavailable alpha/tie/source cases remain scoped omissions. Existing `MUOC_EFFECT_MOBILE_CHECK` / `MUOC_EFFECT_SPLIT_DETECT` aliases enable it. See [diagnostics.md](diagnostics.md#logical-order-invariant). |
| `MUOC_HEALTH_LINES_CHECK=1`, `MUOC_EFFECT_CHECK=1`, `MUOC_PAPERDOLL_SLOTS_CHECK=1`, `MUOC_PICK_RECORDS_CHECK=1`, `MUOC_CONTAINER_CONTROLS_CHECK=1` | Dev. Compare the health line draws, the effect system, the paperdoll slots' prepared worn items (with `FindItemByLayer`), the record-served pick state, and a container's incremental item controls (with a full rebuild) with their older paths |
| `MUOC_OPL_DEBOUNCE_CHECK=1`, `MUOC_OPL_SPREAD_CHECK=1`, `MUOC_OPL_SPREAD_CHECK_SECONDS=<s>` | Dev. Check the property-list request debounce and, with `opl_request_budget`, every send against the requests; the spread window is 120 s unless set |
| `MUOC_WALK_MAXZ_CHECK=1`, `MUOC_WET_DEPTH_CHECK=1`, `MUOC_MOBILE_WALL_ORDER_CHECK=1`, `MUOC_MOBILE_WALL_ORDER_CACHE_CHECK=1` | Dev. Checkers of `walk_maxz_continue`, `wet_surface_depth` (logs every mobile found under a wet surface, with the rule it got) and `mobile_wall_order` (logs each strip the rule moves, or would move with the switch off, with the mobile, the wall and both keys; summary every 5 s; the cache check compares every kept or skipped scan with a fresh full scan and logs mismatches with the mobile, its tile and both wall lists) |
| `MUOC_MOBILE_STRIP_CHECK=1` | Dev. Checker of `mobile_strip_order`: every split (with the switch off too) against the old add; MISMATCH when the near rows would draw later than before or, without a wall rule moving them, outside (0.5, 1); summary every 5 s with the switch state |
| `MUOC_PICK_ORDER_CHECK=1` | Dev. Checker of `pick_drawn_order`: runs the bare-key and drawn-depth pick chains side by side through each walk (with the switch off too) and compares their final picks once per walk; MISMATCH once per (bare, drawn) pair with both keys and drawn depths, CHAIN when the selection is not the switch's chain; summary every 5 s with the switch state, walks, picks, mismatched walks and pairs |
| `MUOC_LEGACY_INSTANCED_CHECK=1` | Dev. Checker of `legacy_instanced_sprites`: every call routed to the instance path also builds the old quad, expands the instance and compares the bytes (expected identical); logs at most 20 mismatches (texture size, source and destination rectangles, hue, both vertex sets) and a summary every 5 s with the checked and mismatch counts |
| `MUOC_LEGACY_FLUSH_CHECK=1` | Dev. Checker of `legacy_flush_lazy` and `legacy_small_flush`: at every draw the graphics device must hold the program the draw needs (the selected one for quad, mesh and direct draws, `HueInstanced` for instance draws) and the batcher's current uniforms, the state the switch-off path gives every draw; a small flush must draw with `Hue`. Buffers are not checked: each draw names its own. Logs at most 20 mismatches and a summary every 300 world frames with both switch states, the draws checked and the mismatch count; run it with the switches off too for the baseline |
| `MUOC_COT_MESH_OUTSIDE_CHECK=1` | Dev. Checker of `cot_gradient_mesh_outside`: compares each gradient piece's result with the old path's, and counts objects of exactly the same depth that could now win against a piece kept in the mesh; summary every 5 s |
| `MUOC_COT_GRADIENT_SHADER_CHECK=1` | Dev. Checker of `cot_gradient_shader`: walks the scene the old way with its own fade history and compares it with a diagnostic render of the shader's choice, curve and pass. The `[cot-gradient-check]` summary lists missing and extra objects, byte errors, wrong passes, duplicates and drops. Any unexplained difference is an error |

### Frame rate and loop

| Variable | Meaning |
|---|---|
| `MUOC_FPS=<n>` | Dev. Frame rate cap for the run |
| `MUOC_LOOP_LEGACY=1` | Dev. Use the legacy loop on Windows too, so its paths can be measured (they run off Windows and during a late-wake backoff) |
| `MUOC_IGNORE_FOCUS=1` | Dev. Count the window as focused whatever its real state, so the inactive and minimized throttles do not apply (as in an automated run) |
| `MUOC_LOOP_STATS=1`, `MUOC_LOOP_STATS_SEC=<s>` | Dev. Log a `[loop]` line (mode, ticks, draws, waits, wake reasons, late waits, process CPU ms/s, latencies; `input_present` is the time from an input event to the end of the present of the first frame after it was handled) every 5 s or `<s>` |

### Loading and memory

| Variable | Meaning |
|---|---|
| `MUOC_ANIM_SYNC=1`, `MUOC_ART_SYNC=1`, `MUOC_CHUNK_SYNC=1`, `MUOC_GUMP_SYNC=1` | Decode animations, art, map chunks or gumps synchronously |
| `MUOC_PLACED_ART_SYNC=1` | Placements request no art (chunk art still does), so a counter run can compare the sync decodes with and without the placement requests |
| `MUOC_ART_SYNC_LOG=1` | Log a short stack (`[artsync]` line) for each art decode the main thread does on first sight |
| `MUOC_CHUNK_BUDGET_MS=<ms>` | Time per frame the client's chunk loads may use (default 2) |
| `MUOC_DECODE_CAP_MB=<mb>` | The cap on bytes in flight in the shared art, texmap and animation decode budget (default 16; 0 means unlimited, the budget only counts) |
| `MUOC_DECODE_WAIT_BOOST=0` | Block the main thread on a decode at its own priority instead of above normal. Above normal, the wake is not delayed behind other runnable threads when several clients run |
| `MUOC_GPU_GROW=0` | Start arrays/buffers at their admitted ceilings; does not disable art safety or bypass a fixed stress ceiling |
| `MUOC_GPU_ART_STARVATION_CHECK=1` | Dev only. Independently walk submitted baked instances and dynamic sprites; compare distinct demand, mappings and pure allowance admission under either switch state. Temporary checker, retired with `gpu_art_starvation` |
| `MUOC_GPU_ART_START_LAYERS=<n>` | Dev only. Art starting layers, separately clamped to the allowance |
| `MUOC_GPU_ART_MAX_LAYERS=<n>` | Dev only. Fixed art layer ceiling for fallback/retry stress; never disables safety |
| `MUOC_GPU_ART_EXPAND=1` | Dev only. Exercise expanded RGBA8 art byte admission |
| `MUOC_GPU_ART_FAIL_GROW=1` | Dev only. Fail an art replacement allocation; old mappings remain usable and fallback is requested once |
| `MUOC_WARMUP=0`, `MUOC_WARMUP_GC=0\|2`, `MUOC_WARMUP_CHUNKS=<n>` | The login prefill of the map pools and the deliberate collection after it. `MUOC_WARMUP=0`: no prefill, no collection. `MUOC_WARMUP_GC=0`: prefill without the collection; `2`: a full compacting gen2 instead of two gen1s. `MUOC_WARMUP_CHUNKS`: chunks to prefill (default and maximum 300) |
| `MUOC_RECYCLE=0`, `MUOC_RECYCLE_QUARANTINE_MS=<ms>` | Turn map object reuse off; the time a recycled object waits before reuse (default 1000) |
| `MUOC_WORLD_HOLD=0`, `MUOC_WORLD_HOLD_TIMEOUT=<ms>`, `MUOC_WORLD_SETTLE_LOG=1` | Gpu world settle gate. `MUOC_WORLD_HOLD=0`: observe only, no frame is held across a discontinuity. The timeout of a hold defaults to 1500 ms. The log names what was missing in every presented frame whose view was not ready |
| `MUOC_LEGACY_PREFETCH=obj,node,row` | Dev. Distances (0 to 64) the Legacy world draw prefetches ahead in the render list: an object's memory, an item's mirror node, its record (defaults 16, 8, 4; 0 turns a stage off) |
| `MUOC_SHARED_CACHE_DIR=<dir>` | The root of the per-user cache (shared tables, disk cache). Default: `%LOCALAPPDATA%` on Windows, `$XDG_CACHE_HOME` or `~/.cache` on Linux, `~/Library/Caches` on macOS, with `ModernUO/cache` under it |
| `MUOC_CONTAINER_INCREMENTAL=0` | Dev. Force the full rebuild of a container's item controls instead of reusing the controls of items shown before |
| `MUOC_CLILOC_ID_TRACE=<file>` | Dev. Append every cliloc id looked up as an i32 to the file (an id stream for the shared-cliloc benchmark) |

### Logs, captures and tests

| Variable | Meaning |
|---|---|
| `MUOC_RENDERER_PROBE_FAIL=device\|world`, `MUOC_RENDERER_LEGACY_DRIVER=OpenGL` | Force the renderer selection fallbacks for testing |
| `MUOC_POOL_AUDIT=1` | Dev. Buffer pool audit ([buffer-pools.md](buffer-pools.md)) |
| `MUOC_MEM_LOG=<seconds>` | Dev. Log the GC heap every N seconds |
| `MUOC_MEM_REGIONS=<s>,<s>,...` | Dev, Windows. At those seconds after start, log every private allocation with 1 MiB or more committed: base, reserved, committed and protections |
| `MUOC_LOAD_MEM=1` | Force a full collection before the load-time heap size is read, so the figure is what the loaders keep (measurements only) |
| `MUOC_DIAG=1` | Dev. Diagnostic counters and probes in the client, the renderer and the batcher; keeps the FrameStats phase timings on |
| `MUOC_FRAMESTATS=1` | Dev. Per-phase frame timings every 5 s (see DevBench). `MUOC_FRAMESTATS_PHASES=0` turns the phase split off unless `MUOC_DIAG=1`; `MUOC_FRAMESTATS_ALLOC=1` adds allocation per phase; `MUOC_FRAMESTATS_PREP=1` splits the tile walk into buckets (adds timestamp overhead, so compare with a run without it) |
| `MUOC_GEOM_LOG=1`, `MUOC_GEOM_SHOTS=<dir>` | Dev. Log each pass's target, device viewport, projection and camera next to the window, back buffer, DPI scale and composite rects whenever one of them changes (`[geom]` lines); with the directory set, a world shot is saved 30 frames after each change |
| `MUOC_POPIN_SHOTS=<dir>\|<pairs>` | Dev. Save before and after screenshots around unsettled Gpu world frames into the directory (default 12 pairs) |
| `MUOC_GOLDEN_DIR=<dir>` | Dev. Directory of golden captures (the world's dynamic objects in draw order with their draws, and the ECS state, as text), for comparing two builds. One directory per instance |
| `MUOC_GFX_RECORD=<file>`, `MUOC_GFX_RECORD_FRAMES=<skip>+<count>` | Dev. Record the calls of the graphics interface to a file (default: skip 600 frames, record 60). See [graphics-interface.md](graphics-interface.md) |
| `MUOC_ANIM_FREEZE=1` | Dev. Hold all animations at one frame, for screenshots that are compared. DevBench `set:anim_freeze=1\|0` switches it while running |
| `MUOC_VIEW_MARGIN_LOG=1` | Dev. Log the margins that the world walk used, every 5 s |
| `MUOC_TRANSITION_TELEMETRY=<file>`, `MUOC_TRANSITION_CAPTURE_DIR`, `MUOC_TRANSITION_CAPTURE_LIMIT` | Dev. Log and capture the frames of a change between the renderers (`Diagnostics/TransitionTelemetry.cs`) |
| `MUOC_DEVICE_*`, `MUOC_GPU_PAGE_FAULT*`, `MUOC_GPU_CONSTRUCTION_FAILS`, `MUOC_GPU_RETIRE_GATE`, `MUOC_GPU_MIP_COPY_OUT`, `MUOC_NATIVE_ATTACHMENT_*` | Dev. Controls of test programs that make a graphics device fail in a planned way. Described at the top of `Diagnostics/DeviceAdapterControl.cs` and `src/Uo.Render/Diagnostics/DevicePageFault.cs`. Not for normal use |

`MUOC_MAIN_THREAD`, `MUOC_LOG`, `MUOC_LOG_STOP` and `MUOC_PACK_FILES` are names of threads in a debugger, not variables.

## DevBench

`DevBench` (`src/MUOC.Client/DevBench.cs`) is a scripted run driver, compiled only with `MuocDevTools=true`. It is driven by environment variables and runs once the client is in game. The header comment of the file is the authoritative list of variables and plan entries.

| Variable | Purpose |
|---|---|
| `MUOC_FRAMESTATS=1` | Per-phase timings (update, world prepare, world draw, draw, present) every 5 s. The frame rate keeps the session's cap, as with FrameStats off; measure uncapped with `-fps 0` |
| `MUOC_BENCH_PLAN="entry;entry;..."` | Measure each entry for `MUOC_BENCH_WINDOWS` windows of 5 s (default 3), then quit |
| `MUOC_BENCH_SIZE=WxH` | Client area size |
| `MUOC_BENCH_SHOTS=<dir>` | Plan entries save the world render target (and UI) as PNGs |
| `MUOC_BENCH_PICK=1` | Hover-and-click picking test |
| `MUOC_BENCH_UI=1`, `MUOC_BENCH_SPOTS="x y;x y"`, `MUOC_BENCH_GO="x y"`, `MUOC_BENCH_EXIT=1` | UI tour, screenshot spots, go to a spot, walk and quit |
| `MUOC_BENCH_NOSHOT=1` | The screenshot a plan entry takes at its start is skipped, so its PNG encode does not land in the first measurement window |
| `MUOC_BENCH_TOPMOST=1` | Keep the window on top and raised, so the compositor does not throttle the presents of an occluded window |
| `MUOC_BENCH_TPSHOTS="<dir>\|<n>"` | After a teleport, save world shots into the directory on the following frames (default 8) |
| `MUOC_BENCH_RELOG=<cycles>:<dwell seconds>` | Log in, stay in game for the dwell time, log out to the login scene (autologin logs in again), `cycles` times; logs `[relog]` lines (private bytes, collections, pool sizes) at each in-game moment, then quits |
| `MUOC_BENCH_GUMPOPEN="name;name"` | The windows the `gumpopen` entry opens, one every 2.5 s, cold: `paperdoll`, `backpack`, `status`, `journal`, `worldmap`, `combatbook`, `spellbook`, or `pics:HEX,HEX` (a plain gump with those gump pictures). Default: paperdoll, spellbook, status, backpack, worldmap, combatbook, journal |
| `MUOC_BENCH_BODIES_WRAP=1` | The `bodies` mode starts over after the last body instead of stopping (animation atlas gates: evicted pages load again) |
| `MUOC_BENCH_UNEQUIP=1` | In the UI tour, pick up the player's robe, to test the unequip path |

Main plan entries: `name:x y:zoom` (go there and measure), `travel`, `walk`, `say:text`, `vsync:on|off`, `world:gpu|legacy`, `size:WxH`, `shot:name`, `gumps`, `ecsdump:<hex serial>|player|nearest`, `lightframes:N` (log N consecutive frames of the light pass: the offset its lights were placed at and the world's offset; `MUOC_LIGHT_FRAMES=N` does it in every measured scene, `MUOC_LIGHT_FRAMES_READBACK=0` skips the readbacks), `altlights:on|off`, `cot:on|off` (the circle of transparency; `cot:on:full|gradient[:radius]` also sets its type and radius), and `on|off` entries that switch a setting for the rest of the plan.

Typical run:

```
MUOC_FRAMESTATS=1 MUOC_BENCH_PLAN="vsync:off;world:gpu;spot:1495 1629:1" MUOC_BENCH_SIZE=1920x1080 <muoc> <arguments as above>
```

Go-to and teleport entries need an account with staff access on the shard.

## Session driver

`-ecsdriver <file>` plays a script, one command per line, once the client is in game (`EcsSessionDriver`, `MuocDevTools=true` only). `setting <key> [value]` changes a key of `settings.json` for the running session without saving it. `setting effects_freeze on|off` and `setting anim_freeze on|off` hold effects and animations for screenshots; leave both off when you measure. The header of `EcsSessionDriver.cs` lists all commands. For gumps and books there are `click`, `type`, `paste <file>`, `key <name>` and `bookdump` (`EcsSessionDriver.Input.cs`).

### World map commands

They photograph and time the world map, with `world_map_tiles` on or off. They act on the open map, so run `open worldmap` first.

| Command | Effect |
|---|---|
| `map size <w> <h>` | The gump's size, its border of 4 pixels on each side included (at least 100 x 100) |
| `map zoom <z>` | One of 0.125, 0.25, 0.5, 0.75, 1, 1.5, 2, 4, 6, 8 |
| `map center <x> <y>` | Centres on a cell, in free view |
| `map flip on\|off` | The 45-degree turn |
| `map style plate\|outline\|both\|classic` | How names, health bars and markers are drawn (the menu's Name style; `both` is plate and outline) |
| `map facet <n>` | Shows another facet, in free view |
| `map drag <dx> <dy> <frames>` | Moves the centre by that many cells, evenly over that many drawn frames, in whole screen pixels as a mouse drag does (at zoom 0.125 a pixel is 8 cells) |
| `map wait [seconds]` | Goes on when every wanted tile is built and uploaded (switch off: when the facet's image is), or after the timeout (60 s) |

`map wait` logs one line, `map wait done` or `map wait TIMEOUT`. Its times count from the last `open worldmap` or `map` command that changed the view, for a drag from its last step, and are read about every 4 ms after the first draw of the new view:

- `first picture`: a tile on screen has a texture. `visible`: every tile on screen is finished and uploaded, the coarse ones underneath included. `everything`: the other coarse tiles and the ring around the screen too. The whole-facet image has all three at once.
- `tiles`: tiles with a texture. `textures`: their memory, or the image's. `other map`: kept averages, edge heights and pixel buffers, the averaged land textures and the chunks their page reader keeps (up to 4 MB, given back when the map closes or changes facet); the map loader's own caches and the free buffers in the pools are not counted.
- `built for a gargoyle`: `yes` or `no`, the race the tiles were built for; `unknown` for the whole-facet image.

A wrong command ends the script with an error. A missing facet or a closed map is logged as an error and the script goes on. As with changes made by hand, the size, zoom, turn, name style and free view are kept in the profile. `shot <name>` needs `MUOC_BENCH_SHOTS=<dir>`; the map is in `<name>_gpu_ui.png`.

```
open worldmap
map size 1000 800
map flip off
map zoom 1
map center 4000 1629
map wait 30
shot felucca-4000
map drag 1200 0 120
map wait
quit
```

## Measuring performance

- Compare a base build and a new build made from the same tip: the base is the commit the change started from, and the new build adds only the change. Never compare builds from different bases.
- Run the variants interleaved (base, new, base, new, ...), at least four runs each, on the same machine under similar load. A difference inside the run-to-run spread is noise.
- For timing series use a NativeAOT build, or the JIT build with `DOTNET_TieredCompilation=0`. A tiered JIT run is for quick checks only.
- Compare CPU phases (`update`, `world_prepare`, `world_draw`, `draw`) and call counts, not only FPS. Report allocations per frame.
- Turn every checker off when measuring.
- For a switch change, run both settings states (off and on). When guarded code changed, run both `MuocDevTools` variants.
