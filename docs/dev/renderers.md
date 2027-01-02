# The two world renderers

The world is drawn by one of two renderers. The rest of the picture (gumps, text, cursor, lights) is shared.

| | GPU renderer | Compatibility renderer |
|---|---|---|
| Code | `src/Uo.Render`, driven by `Game/Scenes/GpuWorldRenderer.cs` | `MUOC.Renderer`'s `UltimaBatcher2D`, driven by `GameScene` |
| Name in code and logs | `Gpu` | `Legacy` |
| Art | Pages of the pack in texture arrays, loaded when needed | Sprites decoded into atlases |
| Runs on | Vulkan, Direct3D 12, Metal | Everything a backend supports, OpenGL included |

Both must draw the same picture. The order of the Compatibility renderer is the reference ([render-order.md](render-order.md)).

## Choosing the renderer

`world_renderer`, or `-worldrenderer` for one run, is `auto`, `gpu` or `compatibility` (`legacy` is accepted too). Players set it under Options > Video. It takes effect at the next start. `RendererSelection` decides, and logs a `[renderer]` line.

- `auto` takes the GPU renderer when SDL_GPU works on Vulkan, or on Direct3D 12 with `graphics_backend` `sdlgpu` or `auto`. Otherwise it takes Compatibility. With those two backends it also takes Compatibility on a software adapter and on Metal.
- `gpu` ends with an error if the GPU renderer cannot start.
- While the client runs, the GPU renderer can hand over to Compatibility for a time when its art does not fit ([asset-loading.md](asset-loading.md)). The setting stays as it is.

Developer builds show `[Compatibility renderer]` in the window title.

## Choosing the backend

`graphics_backend` says which code talks to the graphics driver. [graphics-interface.md](graphics-interface.md) explains the interface behind it. It is read once at the start.

| Value | What draws | Drivers it tries |
|---|---|---|
| `fna` (default) | FNA and FNA3D | FNA3D's choice |
| `gles` | Our OpenGL ES 3.0 (`GlesHost`) | OpenGL ES. Compatibility only. Not on macOS |
| `sdlgpu` | Our SDL_GPU (`SdlGpuHost`) | Windows: Direct3D 12, then Vulkan. Linux: Vulkan. macOS: Metal |
| `auto` | The first that starts | OpenGL ES, Direct3D 12, Vulkan. macOS: Metal |

- All but `fna` need `own_window`.
- With `world_renderer` `gpu` or `auto`, `sdlgpu` and `auto` try Vulkan first and then Direct3D 12 (Linux: Vulkan alone), and `gles` is refused.
- `force_driver` `2` leaves only Vulkan. `1` leaves only OpenGL ES to `auto`, but has no effect together with `world_renderer` `gpu` or `auto`, because OpenGL cannot draw that world. On macOS it has no effect on `sdlgpu` and `auto`.
- With `gles`, `vsync_mailbox` has no effect, and `depth_model` and `land_surface_clip` stay off. With `sdlgpu`, `depth_model` stays off.

**When a driver refuses.** SDL is asked before there is a window, but the device, the window and the pipelines can still refuse after that. OpenGL ES is tried on a hidden window first (context, 24-bit depth, 8-bit stencil, no sRGB, our shaders). Each refusal is logged as `graphics_backend <value> refused: ...` with the driver and the reason, followed by `trying ...` or `starting on FNA`. The player is told once when FNA draws instead, but not with `auto`.

**What runs.** The log says `graphics backend: FNA`, `graphics backend: OpenGL ES ...` or `graphics backend: SDL_GPU <driver>, <adapter>`, and `[renderer] software graphics adapter: ...` when the processor draws (WARP, llvmpipe, SwiftShader).

Developer builds: `MUOC_GRAPHICS_BACKEND=<value>` overrides the setting, `MUOC_SDLGPU_DEBUG=1` turns SDL's debug mode on, and `MUOC_SDLGPU_COPY=1` copies each frame to the window instead of drawing into the window's texture.

## GPU renderer

**`gpu_shadow_source_parity`** maps shadow sources as Compatibility does: the full shadow source quad and inset point samples. Checker `MUOC_GPU_SHADOW_SOURCE_CHECK=1`.

**`gpu_force_point`** samples with the point sampler at every scale instead of sharp-bilinear. It is a diagnostic for grid lines between tiles. The `[render-info]` line names it.

Memory for art and animations (`gpu_art_starvation`, `gpu_page_steps`) is in [asset-loading.md](asset-loading.md), the shaders are in [shaders.md](shaders.md).

## Compatibility renderer

**`legacy_instanced_sprites`.** The world pass's sprites, its own text and gumps included, are sent as 44-byte instances. `IsometricWorld.fx` expands each into the quad that the processor would build, pixel for pixel. A quad is 192 bytes. The interface pass stays on quads. Calls that an instance cannot express (rotation, origin, geometric depth, a capture) and devices without instancing use quads.

**`legacy_flush_lazy`.** After a flush of instances, the instance program stays applied until a quad, mesh or direct draw needs the other one. A changed parameter still applies it again.

**`legacy_small_flush`.** A flush of at most this many sprites (`0` to `256`, clamped on load) goes up as quads when the normal program is applied and it is `Hue`, so the program does not change.

The draws and pixels are the same with each of these on or off. FrameStats: `leg_inst_sprites`, `leg_quad_sprites`, `leg_path_switches`, `leg_inst_bytes`, `leg_pass_applies`, `leg_technique_sets`, `leg_stream_binds`, `leg_small_flushes`, `leg_small_flush_sprites`. Small-flushed sprites count as quads too: compare `leg_quad_sprites - leg_small_flush_sprites`.

**`legacy_chunk_items`.** Needs `legacy_instanced_sprites` and the circle of transparency off. Items that lie still are replayed at their place in the walk instead of being built again.

## Circle of transparency

With the type Full, an object is faded as a whole. With Gradient, the fade depends on the distance from the middle.

**`cot_gradient_shader`** (both renderers): each pixel is faded in the shader along a cubic curve, so both draw the same circle. On the GPU renderer the baked world is not rebuilt. Compatibility draws every piece that reaches into the circle as a single transparent object and leaves the others in the mesh. The light masks follow the same circle. Trees and foliage keep the rules of the old gradient. The gradient replaces an object's normal alpha before the changes for spectral, custom-house and preview objects. Hidden roofs and upper floors do not take part. Without the switch each object has one alpha, from the distance of its tile, in both renderers.

**Floors** that the circle fades do not vanish but keep 40% of their colour, in both types, so that one sees both the floor and what lies under it. A floor is a flat, walkable background piece by its tiledata (`CotGradient.IsFloor`), no list of graphics. One more than 15 above the player's Z still vanishes, as it would cover the character. The profile option `CircleOfTransparencyFloor` (default off) also fades the floor the player stands on. With `cot_gradient_shader` off, the type Gradient has no faint floors.

- The rule and its numbers are in `CotGradient`; `sprite.hlsl`, `HueSprite.hlsl` and `IsometricWorld.fx` repeat them, and a test compares them.
- On Compatibility a faint floor leaves the mesh, which is drawn before the things under it and writes depth.
- A click takes the item or creature first, on or under the floor, then the floor (`PickDrawnOrder.ResolveFloor`).

**`cot_gradient_mesh_outside`** (Compatibility): a static or multi piece in the mesh that lies outside the circle (with `cot_gradient_shader`, whose picture does not reach into it; without, whose gradient alpha is 255) stays an opaque part of the mesh. Without the switch, every piece that could fade (wall height above the player's Z + 5) goes to the list of single transparent objects, whatever the radius. Picking keeps the ground rule of that list. One thing differs: a kept piece is drawn in the mesh pass and no longer last, so an object with exactly the same depth can win against it.

## Both renderers

**`land_ready`** keeps the last complete world and light picture while the current frame waits for map pieces, for at most 250 ms.

**`effect_pool`.** An effect that ends (time, arrival, range or clear) waits 2 seconds, is reset field by field and is used for a later effect packet. At most 256 of each kind, about 0.4 MB. A reflection test checks the reset.

**`item_prep_rows`** reads an item's graphic and flags with one lookup (`ItemDrawRow`) while the walk collects items. **`item_pick_early_reject`** skips an item whose picture cannot be under the mouse, before looking up its draw offset.
