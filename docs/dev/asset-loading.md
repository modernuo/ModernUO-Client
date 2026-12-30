# Asset loading

How a sprite, an animation or a piece of the map gets from the pack to the screen, and what decides when it is dropped again.

- The files themselves: [pack-format.md](pack-format.md).
- The arrays that decodes use: [buffer-pools.md](buffer-pools.md).
- When a loaded asset leads to a new frame: [frame-loop.md](frame-loop.md).
- All switches in one list: [settings.md](settings.md). `MUOC_*` variables: [developer-tools.md](developer-tools.md). Variables that override a switch and all checkers need a `MuocDevTools=true` build.

## Overview

| Asset | Gpu renderer | Compatibility renderer |
| --- | --- | --- |
| Art, land textures and animations in the world | Whole pack pages, read by the workers of `Uo.Render` into texture arrays | Single sprites, decoded on the thread pool into atlases |
| Map chunks | Baked to instances by the same workers | Loaded and meshed by the game thread, regions decoded on the thread pool |
| Gumps, text, item art in the UI | Atlases | Atlases |

The atlases are used with both renderers. With Gpu they hold only what the UI and the other batcher draws need.

Sizes do not need a decode: `Art.TryGetArtSize` and `Gump.TryGetSize` read the pack's tables. Use them for layout.

## First sight

*First sight* is the first draw of something that is not in memory. The draw asks for it, draws nothing in its place, and goes on. The picture is there in a later frame.

### Art, land textures and gumps

`FirstSightDecoder` (`src/MUOC.Renderer/FirstSightDecoder.cs`):

1. `Request` queues an id once.
2. A thread-pool worker decodes it into a pooled buffer.
3. The game thread uploads finished ones in `Drain(deadline)`, at least one per call.

A decode that failed is not requested again. Art that is not in the pack shows a placeholder and is logged once per id.

A lookup that needs the texture now takes a finished worker result. If there is none, it decodes on the game thread, and the worker's result is dropped.

Lights (`Light.GetLight`) and font glyphs are always made on the game thread, at their first use.

### Animations

`src/MUOC.Renderer/Animations/`. The unit is one direction of one action of a body. It goes to a worker, except when picking needs it at once or its pack chunks are already decompressed. Until it is uploaded, its frames have a size and a centre but no texture. The worker also decompresses the chunks of the other directions and of the body's first five actions. Uploads take at most 2 ms in each 8 ms.

A mobile does not come apart while its look changes. `LookPrefetch` and `MobileSpriteExtract` keep its previous complete look until every layer of the new one is loaded, for at most 50 ms. Then it changes in one frame. This does not depend on a switch.

### Budgets

A request over the budget waits its turn, in order. Nothing is dropped, and asking never blocks. The budget counts the size of the pooled buffers from the start of a decode to its upload (`DecodeBudget.cs`, `DecodeQueue.cs`).

| Budget | In flight | Applies to |
| --- | --- | --- |
| `DecodeBudget.Shared` | 16 MiB (`MUOC_DECODE_CAP_MB`; 0 = no limit) | Art, land textures, animations |
| `DecodeBudget.Gumps` | 32 MiB | Gumps, only with `gump_decode_budget` (read at startup). Off: gump decodes have no limit |

An item larger than the whole budget runs when nothing else is in flight. `MUOC_GUMP_BUDGET_CHECK=1` checks the gump budget.

## Map chunks

### Client chunks

The game's own chunks (`Game/Map/Map.cs`, `ChunkLoadQueue.cs`, `FirstSightArt.cs`) hold the tiles that game logic and the Compatibility renderer use.

The draw walk calls `GetChunkForDraw`. It returns null for a missing chunk and queues it. An object placed on a chunk that is not loaded is parked until the chunk is there.

`Map.UpdateLoading` runs once per frame, before the draw:

- It starts region decodes on the thread pool for everything within 104 tiles, at most 8 at a time.
- It uploads finished art and land textures.
- It loads queued chunks, nearest to the player first. The player's own chunk always loads. The others share 2 ms (`MUOC_CHUNK_BUDGET_MS`), at least one per frame. The 2 ms also cover meshes and uploads.
- It drops a request that the draw walk has not repeated for 3 frames.

A chunk waits until all its land, land textures and static art are in the atlases, so it appears complete. A chunk that game logic loaded earlier than that is marked `ArtPending` and is not drawn until its art is there.

### Gpu chunks

`src/Uo.Render`: `WorldRenderer`, `ChunkStore`, `Workers`, `PageResidency`. The renderer has its own 2 to 8 threads (half the cores minus one), named `uo-worker-N`. They read regions, bake chunks and read pages into staging memory. Page reads go before bakes.

A frame uploads at most 2 art pages and 8 animation pages. A queued page that no frame has wanted for 10 frames is dropped. A chunk is dropped when it has not been needed for 30 frames and 1 second.

### Entering the world

`WorldSettleGate` (`Game/Scenes`) keeps the last world frame on screen after a login, a jump of more than 8 tiles, a facet change or a rebuilt world, until the new view is complete or 1500 ms have passed (`MUOC_WORLD_HOLD_TIMEOUT`). Without a last frame the world stays black and fades in. Walking never holds the picture. `MUOC_WORLD_SETTLE_LOG=1` logs what was missing.

## Prefetch

Gump pictures are always prefetched: before a server gump or a paperdoll is built, `Gump.Prefetch` decodes the pictures it names in one batch and waits up to 20 ms. The other prefetches are switches, all off by default.

### `asset_prefetch_on_packet`

Loads a look when the packet arrives, not when the object is drawn. `WorldWriter` operations that place an object, change its graphic or equip it call `LookPrefetch.Note` (`Game/Ecs/LookPrefetch.cs`). The next Update handles the notes before the draw:

- Mobiles and their equipment come before ground items.
- At most 256 objects are resolved per Update. Objects out of view range are skipped.
- A mobile loads its body, mount and equipment. Gpu asks for the pages of the drawn direction, then of the other seven. Compatibility decodes the drawn direction.
- A mobile seen for the first time is not drawn until its look is complete, for at most 25 ms. Then it shows what is loaded.

`MUOC_LOOK_PREFETCH_CHECK=1` measures the time from the packet to the first complete draw, with the switch on or off.

### `chunk_ring_prefetch`

While the player moves, loads one ring of chunks beyond the view on the side they move to, after the visible chunks and in the same time budget (`Map.RequestRing`). With Gpu, `WorldRenderer.PrefetchRing` also loads the static art pages of that strip, while no visible page is waiting.

### `art_container_prefetch`

`Game/Map/ContentsArt.cs`. An item placed into an open container requests its art. Before a container gump or a paperdoll builds its controls, `Art.Prefetch` decodes the missing sprites in one batch. It waits at most 4 ms, and at most 4 ms per frame together with the art uploads. It stops early when no decode finishes for 2 ms. What is not ready then comes later as first-sight art.

### `asset_ready_wake`

A frame shown with something missing is followed by a new one as soon as a worker finishes a load, or after 33 ms (`Loop/AssetWake.cs`). Off: the missing part shows in the next frame that comes for another reason. `MUOC_ASSET_WAKE_CHECK=1` counts finished loads that are still missing and presents that came late.

## Atlases

`TextureAtlas.cs`. An atlas is a list of RGBA8 pages. Sprites are packed into the last page. Space on a page is not reused, so memory is freed a page at a time.

| Atlas | Page | Size |
| --- | --- | --- |
| Art, gumps, animations | 4096 x 4096 | 64 MiB |
| Land textures, lights, fonts | 2048 x 2048 | 16 MiB |

### Page LRU

Two switches, read at startup: `atlas_lru` (default on) for all atlases except animations, and `anim_atlas_lru` (default off) for animations. Off: the atlas only grows.

Budget, lowest and highest budget in MiB (`Game/AtlasLruSetup.cs`, `Game/AnimAtlasLruSetup.cs`):

| Atlas | Budget | Floor | Ceiling |
| --- | --- | --- | --- |
| Animations | 256 | 128 | 1024 |
| Art | 256 | 128 | 1024 |
| Gumps | 192 | 128 | 768 |
| Land textures | 64 | 32 | 256 |
| Lights | 32 | 16 | 64 |
| Fonts | 32 | 16 | 128 |

`AtlasLruPolicy` runs once per frame, before the draw:

- Over budget, it frees the least recently used pages down to a quarter below the budget. It never frees the open page or a page used in the last 45 seconds.
- When something is needed again within 60 seconds of being freed, the budget was too small. It grows by one page, at most every 5 seconds and only while the machine has memory to spare.
- After 180 quiet seconds (45 when the window has no focus) the budget shrinks by one page.

A freed sprite loads again at its next use. Code that keeps a texture and its rectangle across frames must compare `AtlasPageClock.FreedEpoch` or check that the texture is not disposed.

`[atlas-lru]` and `[anim-lru]` log lines show changes. The checkers `MUOC_ATLAS_LRU_CHECK=1` and `MUOC_ANIM_LRU_CHECK=1` verify that nothing draws from a freed page and that a reloaded sprite is the same as before. The `MUOC_ATLAS_LRU_*` and `MUOC_ANIM_LRU_*` variables change the budgets and times, `MUOC_ATLAS_PAGE` and `MUOC_ANIM_ATLAS_PAGE` the page size.

## Gpu page arrays

The Gpu world draws from two texture arrays with one pack page per layer (`PageResidency.cs`): one for art and land textures (and animations that are not indexed), one for indexed animations. A table in a GPU buffer says which layer holds which page, so a baked chunk stays valid when pages move.

When the array is full, a new page takes the layer of the least recently used page that the current frame does not use. If every layer is in use, the page waits and its sprites are missing.

Growing makes a larger array, copies the layers on the GPU and releases the old array.

| | Art layers | Animation layers | Grows |
| --- | --- | --- | --- |
| Default | 24, fixed | 32, doubles up to 256 | When the pages do not fit, or after 120 frames at 75% full |
| `gpu_page_steps` | 16, by 4 up to 24 | 32, by 32 up to 256 | When 2 or fewer layers are free, or the pages do not fit |
| `gpu_art_starvation` | 24, up to the allowance | As above | When the view needs more pages than there are layers |

`MUOC_GPU_GROW=0` starts the arrays at their maximum and wins over `gpu_page_steps`.

### `gpu_page_steps`

Default off, read when the renderer is made. It uses less memory in small scenes. Only one replaced array at a time waits for the GPU. If the device refuses spare room, the client does not ask again until pages need it. If it refuses room that is needed, the client tries exactly enough for the pages in view, then waits 120 frames. With `gpu_art_starvation` on, only the animation array follows these steps.

### `gpu_art_starvation`

Default off. With a fixed art array, a view with more than 24 distinct pages has missing sprites. This switch lets the array grow, and changes to the Compatibility renderer when it cannot.

**Allowance** (`ArtAllowance.cs`). By graphics tier, Low, Medium and High: 256, 320 and 512 MiB. Another 256 MiB is allowed for the moment when the old and the new array both exist. The limit is 256 layers. Indexed animations, staging memory, render targets and atlases do not count.

**Fallback.** The client changes to Compatibility when the view needs more than the allowance or the layer limit, when the device refuses the larger array, when pages are still missing 1500 ms after growing, or when the graphics tier changes in game (`ArtFallbackReason`). A frame with missing art never replaces the picture on screen. Compatibility loads in a second pair of targets and is shown when it is complete. After 1500 ms a loading text shows instead; the UI, input and network go on. If the targets for Compatibility cannot be made in two tries, the client ends with an error. The code is in `GameScene.ArtRecovery.cs` and `GameController.ArtRecovery.cs`.

**Return.** `ArtRetrySurvey` counts the pages a new Gpu view would need. `ArtRetryPolicy` allows a try when the need stays at or below 80% of the capacity for 120 frames in a row. The wait between tries doubles from 5 to 60 seconds, and starts over after 30 stable seconds with Gpu. The new Gpu world must be complete within 1500 ms, otherwise Compatibility stays.

The player sees a message at the first fallback only. The options show the active renderer and the reason. The `world_renderer` setting does not change. The log lines start with `[art-starvation]`. FrameStats has the needed, live and allowed sizes (`art_required_pages`, `art_required_kib`, `art_live_kib`, `art_retiring_kib`, `art_allowance_kib`) and the counts `gpu_art_starved_frames`, `gpu_art_fallbacks` and `gpu_art_retries`.

`MUOC_GPU_ART_STARVATION_CHECK=1` counts the needed pages a second way and compares. `MUOC_GPU_ART_MAX_LAYERS`, `MUOC_GPU_ART_START_LAYERS`, `MUOC_GPU_ART_EXPAND=1` and `MUOC_GPU_ART_FAIL_GROW=1` force the cases for a test. `MUOC_GPU_ANIM_START_LAYERS` and `MUOC_GPU_ANIM_MAX_LAYERS` do the same for the animation array.

## Files in the user's cache folder

Two switches keep files that are made from the pack. Both are off by default and read at startup. The pack is never written, and the files can be deleted while no client runs.

| Switch | Windows | Linux | macOS |
| --- | --- | --- | --- |
| `shared_cliloc` | `%LOCALAPPDATA%\ModernUO\cache` | `$XDG_CACHE_HOME` or `~/.cache`, then `/ModernUO/cache` | `~/Library/Caches/ModernUO/cache` |
| `art_layout_cache` | `%LOCALAPPDATA%\ModernUO\art-layouts` | The same, then `/ModernUO/art-layouts` | `~/Library/Caches/ModernUO/art-layouts` |

`MUOC_SHARED_CACHE_DIR=<dir>` moves them to `<dir>` and `<dir>-art-layouts`.

### `shared_cliloc`

Several clients share one copy of the cliloc text in memory (`SharedTableCache.cs`). A table stored raw is mapped from the pack. A compressed one is decompressed once to a file per pack and language, which every client maps read-only. The file has a hash; a damaged file is made again. The folder holds at most 512 MiB, and files of other packs that no client uses are deleted at startup. If anything fails, the client loads the table into its own memory. `MUOC_SHARED_CLILOC_CHECK=1` compares every lookup.

### `art_layout_cache`

A pack that was updated in place has its new sprites on the last pages, so a view needs more pages. This switch keeps a copy of the art pages in id order (`ArtLayoutCache.cs`, `Uo.Pack/ArtLayout.cs`).

- A background thread builds it 10 seconds after the start, when at least 50 sprites are out of place and there is disk space (1 GiB and 1.5 times the size of the art). The next start uses it.
- Hashes are checked. With a damaged copy, sprites come from the pack again and the next start builds a new one.
- One client builds at a time. The copy of one other pack is kept.
- It does nothing while `pack_signature` or `pack_report` is on.
- Turning it off leaves the folder. Delete it by hand.

`MUOC_ART_LAYOUT_CHECK=1` compares sprites with the pack's.

## What may block the game thread

Allowed:

- Game logic that needs a chunk now: `GetChunk` and `GetTile` with `load: true`, `GetMapZ`. It may wait for a region that a worker is decoding.
- A direct lookup of art, a gump or a land texture that is not loaded, and the first use of a light or a glyph.
- Picking a mobile whose direction is not loaded.
- The limited waits of `Gump.Prefetch` (20 ms) and `Art.Prefetch` (4 ms).

Not allowed: the world draw walk, a request, or a Gpu page load must never wait for a worker or the disk. In new code, request first and use the direct lookup only when the result is needed in the same call.

To find such stalls, `MUOC_ART_SYNC_LOG=1` logs every art decode on the game thread with its callers. `MUOC_ART_SYNC=1`, `MUOC_ANIM_SYNC=1`, `MUOC_CHUNK_SYNC=1` and `MUOC_GUMP_SYNC=1` turn the background loading of one kind off, to compare. `MUOC_PLACED_ART_SYNC=1` stops only the requests of placed items and multis.

While the game thread waits for a decode, its priority is raised. `MUOC_DECODE_WAIT_BOOST=0` turns that off.
