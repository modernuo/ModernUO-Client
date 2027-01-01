# Graphics interface

The client draws through `MUOC.Graphics`, a small interface of its own. FNA does the work behind it, in `MUOC.Graphics.Fna`. The XML comments in `GfxDevice.cs`, `GfxResources.cs`, `GfxEnums.cs` and `GfxValues.cs` are the contract; this page is the overview.

| Project | Holds |
|---|---|
| `MUOC.Graphics` | `GfxDevice`, `GfxTexture`, `GfxTarget`, `GfxBuffer`, the enums and value types. Next to the interface: `SdlPlatform` (the start of SDL and its settings), `Images` (pictures from and to files) and `NativeLibraries` (the native libraries' file names on Linux and macOS). It does not reference FNA; the math types come from `Uo.Xna`, SDL's bindings from `Uo.Sdl3` |
| `MUOC.Graphics.Fna` | `FnaGfxDevice` (the interface on FNA), `FnaHost` (device creation, size, vsync, displays, screenshot, sharing with the GPU renderer), `FnaLog`, `FnaErrorHook`, `FnaLibraries` (FNA's use of `NativeLibraries`) |

The GPU world renderer (`Uo.Render`) does not use the interface. It draws with SDL_GPU on the device that FNA3D made, which `FnaHost` hands out.

## Rules

- **Passes.** `BeginPass` names a target (null: the back buffer) and says for colour and for depth/stencil whether the old contents are kept, cleared or discarded. Discarded contents are undefined, not black. The back buffer, and a target made without `preserve`, cannot be kept.
- **State.** A draw needs clip, pipeline, uniforms and the textures of its program. A backend skips what is set already. A viewport change drops a clip rectangle, so set it again.
- **Closed sets.** Programs, blends, depth modes and samplers are enums. A new one is a new value in every backend, and a row in `GfxStateTableTests`.
- **Checks are shared.** The public methods of `GfxDevice` check the call and then make the backend's `...Core` method, so all backends refuse the same calls. `GfxContractTests` runs the contract on the FNA backend and on `RecordingGfxDevice`, the backend of the tests.
- **Nothing outlives its device.** A resource knows the device that made it: when that one is disposed, the resource counts as disposed too, and another device refuses it. A cache or a static therefore only asks `IsDisposed` and makes its texture again. After `Dispose` every call on the device throws.
- **Coordinates.** The origin is the top left for viewport, clip, uploads and read-backs, on every driver. Clip space has y up and z from 0 to 1.
- **Winding.** Triangles that run counter-clockwise on the screen are not drawn.
- **Programs** are the techniques of `src/MUOC.Renderer/shaders/IsometricWorld.fx`. That file is their definition.
- **Lost device.** With FNA the interface knows nothing of it: the callers stop drawing and uploading (`GpuSuspend`). Our own backends set `IsLost` and make no native call after that. Every call stays allowed: draws and writes do nothing, new resources hold nothing, `ReadPixels` gives false. SDL_GPU can go on with [a new device](#a-new-device-after-a-loss).
- **Uploads** have no order to the draws of the same frame: do not change pixels that a draw of the frame has sampled.
- **Optional formats.** Ask `Supports` before a texture of a 16-bit format is made.
- **Failed targets.** `CreateTarget` gives null and `TargetError` says why. A texture or a buffer that cannot be made throws.
- **One thread.** The device, its resources and its host belong to the thread that made them. With `MuocDevTools` a call from another one throws and names the call, and so does `Dispose` of a texture or buffer, before anything is marked as disposed ([diagnostics](diagnostics.md)).
- **Refused writes.** `Write` gives false when the backend did not take the data, and `WriteError` tells why. A buffer that is not dynamic counts as written only when it was taken. OpenGL ES always gives true: a `Discard` without memory is seen only by the check at the end of the frame, in the log, because asking after every write could make the driver wait. Who keeps a buffer from frame to frame (`MeshLayer`, `LegacyItemCache`) stays dirty after a refusal, and draws nothing until the data was taken.
- **Foreign use of the device.** Only the GPU renderer draws beside the interface. `GameScene` calls `ForgetState` after it, and then begins a pass. What the renderer needs from a backend is in `GfxHost` ([below](#the-gpu-renderer-on-this-device)).

## Native libraries on Linux and macOS

.NET does not try names such as `libFNA3D.so.0`, so a resolver must map them. .NET asks a resolver only for the imports of the assembly it is set for, and never for `NativeLibrary.Load`. So each assembly with an `FNA3D` or `SDL3` import needs its own, and exactly one: a second one for the same assembly throws at start. `NativeLibrariesTests` checks this from the compiled code, on Windows too. FNA3D and FAudio link SDL3, so `NativeLibraries` loads SDL3 by its file name before them.

- FNA: `FnaLibraries.Init`, called in `Main`.
- `MUOC.Graphics.Fna`: `FnaLibraries` sets it by itself. Load by name only through `NativeLibraries.Load` or `TryLoad`.
- `MUOC.Graphics`: no imports of its own; its SDL calls go through `Uo.Sdl3`.
- `Uo.Sdl3` (the SDL3 bindings for FNA and for all our projects): `SdlLibrary` sets it by itself, in a module initializer. The runtime runs that before the first call into the assembly, and NativeAOT runs it before `Main`. `Uo.Render` has no imports of its own.
- `MUOC.Client`: `Bootstrap.MapOwnImports` in `Main.cs`, for the `SDL3` import in `GpuDeviceLost`.

The FNA3D libraries in `external` are built from our fork: Windows with `tools/fna3d/build-fna3d.ps1`, Linux with `tools/fna3d/build-linux.sh`, macOS with `tools/fna3d/build-macos.sh` (the workflow `fna3d-macos.yml` runs it on GitHub). An upstream FNA3D does not bind an index buffer again after a Discard in an open pass, so the Legacy renderer can draw wrong map pieces for a frame; it also does not hand out its SDL_GPU device and has no `FNA3D_SDLGPU_GetTextureEXT`. `FnaHost.SdlGpuTexture` gives zero with one.

## The start of SDL

The order is fixed: the native libraries' names, the settings (`SdlPlatform.PrepareProcess`, `FnaHost.PrepareProcess`, the renderer choice), SDL's start, the window. On Windows SDL copies the environment at its first use, so a later variable does not reach it.

- With a device of FNA, FNA starts SDL: its `Game` does it, or `FnaHost.StartPlatform` for a window of ours.
- Any other backend can call `SdlPlatform.Start` instead. The client does not yet: while FNA's sound is in use, FNA starts SDL for every backend. It starts video and gamepads, sets FNA's hints that matter to the client and ends SDL with the process. It does nothing when FNA has started SDL already. If FNA starts later, SDL counts both.

## Pictures

`Images` reads PNG and JPEG with SDL and writes PNG. The pixels are those FNA gave: SDL's reader is stb_image too, and `ImagesTests` compares the two byte for byte for every PNG and JPEG kind.

- Pixels are RGBA8, not premultiplied, but with colour 0 where alpha is 0. The batcher's blend adds the colour of a transparent texel, so every reader must do this.
- A `DecodedImage` owns native memory: dispose it. An RGBA PNG stays in the buffer it was decoded to; other kinds are converted.
- The size in the header is checked before there is memory for the pixels: at most 512 MiB decoded, no more pixels than a file of that length can hold, and for `LoadTexture` no more than the device takes.
- SDL has no function for JPEG files. `Images` passes one as a frame of motion JPEG, with the size from its header.
- FNA also read GIF, TGA and QOI files. SDL does not. The client looks for `.png` and `.jpg` only, so this matters for a file with a wrong extension.

## The second backend: OpenGL ES 3.0

`MUOC.Graphics.Gles` is `GlesGfxDevice` and its host `GlesHost`. `graphics_backend` `gles` chooses it ([renderers.md](renderers.md#choosing-the-backend)); it draws the Compatibility renderer in our own window. The order at the start:

1. `RendererStartup.ChooseBackend` compares the setting with `world_renderer`, `own_window` and the system.
2. `SdlGameHost` starts the platform, then `GlesHost.TryProbe` makes a hidden window, a context and the device with its shaders, and takes all of it back, also the OpenGL attributes, which SDL would apply to FNA's window too.
3. The real window is made and `GfxHost.BindWindow` takes it: context, checks and the device. Then the host calls `IHostedGame.MakeGraphics`: `CreateDevice` and the batcher. An `InvalidOperationException` or `OutOfMemoryException` up to there refuses the backend: the host and the window are disposed and the next backend is tried. What a backend can fail at for lack of memory or of a feature belongs in one of the two; after them there is no way back. FNA is the last, so its device is made later, in `Initialize`.

A back buffer that was swapped cannot be read (`GfxHost.KeepsBackBuffer` is false, here and with SDL_GPU), so a screenshot is saved at the end of the next frame, before it is presented, and the player's message follows. A frame is drawn for it, also when the client draws only on change. That holds for a minimized client only in automated runs; a player's minimized window gets no key press. DevBench steps that would change the picture run after the save.

Every refusal goes through `RendererStartup.RefuseBackend`, which logs the reason and keeps one message for the player.

No target or texture may exceed `MaxTextureSize`. A device of our own backends below 4096 (`GumpsLoader.MaxGumpSide`) is refused at the start (`GameController.MakeGraphics`), so that the next one can take over. The game view keeps to the limit too (`RenderGeometry.ClampViewportSize`). Atlas pages shrink to it (`TextureAtlas`). A facet whose world map image would exceed it is drawn from tiles, also with `world_map_tiles` off (`WorldMapGump.DrawsFromTiles`). For a larger window, the UI's scale is raised until the targets fit (`RenderGeometry.UiSize`, which also sizes a full-size game view), and the picture is stretched.

Textures are `Rgba8`, `Bgr565` and `Bgra5551`; targets `Rgba8` and the back buffer's format. OpenGL ES has the alpha of 5_5_5_1 in the lowest bit and `Bgra5551` in the top one, so the device rotates each word of an upload, in pieces of whole rows through a kept buffer of 256 KiB.

### OpenGL errors

`glGetError` is asked after the storage of a texture, a target or a buffer is made, and before it, so that an older error is not taken for its failure. Otherwise the clock decides, in every build: the first frame, or update without a frame, that comes 5 s or more after the last such question asks. Each kind of error that is seen is logged once, with the place.

An error asked for late can stand for more than one. The driver keeps flags, not a list: the same error twice is one flag, and a driver with a single flag for all kinds (NVIDIA's on the test PC) gives the first and hides later ones of other kinds. So the log says that something was wrong since the last question, not what all of it was. To find the call, ask at once with `GlesGfxDevice.CheckErrors`, as the tests do.

No call that waits for the driver belongs in every frame: `glGetError`, `glGetGraphicsResetStatus`, any other question, or making a texture or buffer. NVIDIA's driver does the work of the calls in a thread of its own, but when some 50 frames in a row wait for it, it stops doing so until the context ends. Then the client's thread does the work: about 480 us a frame instead of 96 in one measurement (RTX 3090 Ti, three passes and 72 draws at 1080p; FNA's OpenGL 122). Other drivers and hardware were not measured.

With vsync the host asks for the reset status after every swap all the same, on purpose, if the context has that function (without loss notices it does not wait): the wait keeps the driver from queueing one more frame, which would show what the player does one refresh later. The price is the driver's thread, also after vsync is turned off again, until the client is started again.

`GL_OUT_OF_MEMORY` at a creation reaches the caller as with FNA: `CreateTexture` and `CreateBuffer` throw `InvalidOperationException`, `CreateTarget` gives null. While the device itself is made it is a refusal of the backend. Nothing is left behind. In a context that is lost it is the loss, not a lack of memory. An error from before the device is logged as such, and a context that is lost while the device is made is refused.

### A lost context

`GlesHost` asks for a context that tells when it is lost: `GL_KHR_robustness` or `GL_EXT_robustness`, robust access, "lose the context on reset". Through WGL and GLX these are SDL's attributes; SDL does not pass them to EGL (Wayland), so there the host gives EGL its own (`EglNotices`). OpenGL ES 3.2 has the reset status in its core, so there no extension is needed to ask for it. A driver that refuses gets asked for a normal context. The probe and the real window do the same. The log line `graphics backend: ...; loss notices: ...` names the extension, or `none: ` and why.

The signs:

| Sign | Where |
|---|---|
| `glGetGraphicsResetStatus` | contexts with notices: after the first swap, or in the first update without a frame, a second or more after the last such question (with vsync: after every swap), and at once when a swap fails (the first of several); also when a target cannot be made, after a read-back and before a teardown |
| `EGL_CONTEXT_LOST` as the reason of a failed swap | EGL, also without notices |
| `GL_CONTEXT_LOST` from `glGetError` | around each creation, after a read-back, before a teardown, and by the clock as above, before the swap. Also without notices |

So a second of frames, or a little more, can be drawn into a lost context, and 5 s without notices; its calls do nothing. An update without a frame (minimised, idle) asks through `GfxHost.CheckWithoutPresent`; the client is not woken for it, so one that sleeps hears of the loss when it wakes.

`GfxHost.CheckNow` asks at once, before anything is released: at the exit (`GameController.Exiting`, before the scene is disposed; a lost context then takes the way without a teardown), at a change of scene and in `Unload`. A new place that releases much on the way out needs it too.

Another failed swap is logged once and is no loss. A driver that gives no notices, no EGL error and no `GL_CONTEXT_LOST` is not noticed: the client goes on, and a normal exit saves as usual, unless the driver itself ends the process.

`GpuDeviceLost.TakeDeviceLoss` (after each present and at the start of each update) turns `IsLost` into the state a lost FNA device leads to ([displays-and-device-loss.md](displays-and-device-loss.md#when-the-graphics-device-is-lost)). `GlesLostTests` calls every public function of the device and the host after a loss and expects no OpenGL call; a new function must be added there.

What a backend other than FNA still lacks:

- A new context after a lost one, which loses every resource. SDL_GPU has it: [A new device after a loss](#a-new-device-after-a-loss).
- The start of SDL and the sound (without `sdl_audio`): the client still takes both from FNA with every backend.

## The SDL_GPU backend

`MUOC.Graphics.SdlGpu` draws everything but the program `HueGeo`, on Vulkan and Direct3D 12. `graphics_backend` `sdlgpu` and `auto` choose it ([renderers.md](renderers.md#choosing-the-backend)), for both renderers, in our own window. On macOS it uses Metal, for which all of it is written, but it was never run there.

The start:

1. `RendererStartup.ChooseBackend` compares the setting with `world_renderer` and `own_window`, and `RendererSelection.Steps` lists what to try.
2. `BackendStart` goes through that list. `SdlGpuHost.TryProbe` asks SDL whether the driver can make a device; that needs no window. `BindWindow` on the real, hidden window makes the device, claims the window and builds the pipelines.
3. After a refusal the device goes, then the window, and the next one starts on a new window, FNA last. The start ends with `MakeGraphics`: then the host calls `GfxHost.EndStart`, and both the next backend and the letting go are over. Work that SDL refuses before that, such as while the batcher is made, is such a refusal too. If its text names no loss, all that was made is released (`SdlGpuCalls.LetGo`). The letting go stops at its first failure, named or not: of the wait, of a cancel, or the text after the release of the window. Nothing is called after it, and the old window stays as below. If the text does name a loss, SDL_GPU is not called any more and the old window stays, hidden, until the process ends (`GfxHost.HoldsWindow`): SDL's drivers still watch its events by its address, which a new window could get. Work refused after the end of the start is a lost device as below, also before the first frame that is shown. If FNA fails as well, the message names everything that was tried.

With Metal `PrepareWindow` gives SDL's flag for it. Without a flag SDL makes a window on macOS for OpenGL and loads that until the device claims the window. SDL's Metal driver gives no text that names a lost device, so there only refused work is a loss.

Direct3D 12 and then Vulkan in one process is safe without SDL's debug mode (`Vulkan_AfterDirect3D12_InOneProcess_EndsWell`). With it (`MUOC_SDLGPU_DEBUG=1`, dev builds) NVIDIA's driver ends the process when the Vulkan device is destroyed, so there the start ends with an error instead.

When a resize finds no memory, the old back buffer stays, and the client asks again once a second (`GameController.BackBufferRetryDue`). A screenshot is saved by the next frame, as with OpenGL ES.

SDL_GPU does not say that the device is lost; its functions just fail. One rule takes the place of repairs, since going on after refused work leaves something behind each time: memory that piles up, a sprite without its content, a window that is still in use.

| What failed | What it is |
| --- | --- |
| Work: a submit, a command buffer, a cancel, a map, a wait, a fence query, room for an upload | a lost device at once, whatever the text |
| The window: its texture, or a claim of it | nothing at first. The frame is submitted, so what it drew into targets counts, and only nobody saw it. A loss after 2000 ms of failures (`SdlGpuHost.FailsFor`) without one frame that was shown. A pause between two tries counts for 100 ms at most |
| Making a texture, a buffer or a pipeline | what the caller makes of it: another art size, Compatibility, a log line |
| Any of them with a text that names the loss | a lost device at once |

The text that names it is `DEVICE_LOST` on Vulkan, and on Direct3D 12 the code behind Windows' translated sentence (`SdlGpuCalls.NamesLoss`). A fence query and the release of a window tell a failure by the text alone, so the text is cleared before them.

The backend reaches SDL_GPU only through `SdlGpuCalls`, which applies the rule. After a loss it lets no call through, also none that releases or destroys, so what was under way stops before its next one. A new native function goes there. The GPU renderer calls SDL itself. On our device `Renderer.Refused` does the same for it: it tells the host's device (`GfxDevice.NoteLoss`), ends what is under way with a `GpuFenceException`, and nothing of the world is released afterwards. `Renderer.NotMade` follows each thing that SDL did not make there, and is the same when the text names a loss; if not, the caller goes on as it can. A world whose sampler or hue texture cannot be made is not made at all, on any device: the client takes it as a world that cannot be made. A frame of the world without its target or depth texture is not drawn, on any device, since SDL's drivers read a missing one. On FNA's device both do nothing. `SdlGpuLostTests` lets each call of a session fail in turn, with and without a text that names the loss, and checks every public function after one.

A frame that is not shown takes at least 16 ms, also that of a minimised window, so the client does not spin. After a present mode that SDL refuses the window may have no swapchain (Direct3D 12), so the host releases it and claims it again, with vsync. The mode that was asked for is set again, except a refused one: that waits until a setting changes. A window that moved can lose a mode later, and SDL's Vulkan driver then refuses every new swapchain. So after three failures with another mode than vsync the window is claimed again with vsync and the failures are counted anew; only those with vsync end in a loss. A window claimed again has no picture, so a frame without anything for it does not count as shown. If the claim fails, each present tries it again, and the window is asked for no texture until then. A visible window that gives no texture and no error for more than 5 s is logged once.

### A new device after a loss

`device_recreate` (off by default) makes a new device after a loss. A driver reset and one refused submit take the same path. `GameController.RecreateDevice` runs at the start of an update that finds the loss, before anything else of it, so a DevBench run ends with 0xDEAD only when no device could be made.

1. Once for each loss, also when no try is due: the world of the GPU renderer ends (`Renderer.HostLostDevice`). Its workers stop, no native call is made, and it has no file of the pack open after that. Screenshots that wait are cancelled, and the log says how much memory the lost device keeps at least. The world map lets go of its image and its tiles (`WorldMapGump.LetGoOfPictures`): their format was chosen for the lost device, and the next driver need not have it.
2. `SdlGameHost.RecreateGraphics` makes a hidden window like the old one, and `SdlGpuHost.Recreate` a second host with a device on it, with a new `SdlGpuCalls` and a new handle for every living texture, target and buffer.
3. The GPU renderer makes its world with that host (`GpuWorldRenderer.MakeAgain`). If it cannot, or if the device lacks a texture format that is still in use, by a texture that must live on, the device is refused.
4. `SdlGpuGfxDevice.Take` puts all of it into the old objects in one step. The `GfxDevice` and all that it made stay the same objects, with nothing in them. Until then they are lost and unchanged, so a try that fails has nothing to take back.
5. The new window takes over place, size, minimum size, state (maximised, minimised, borderless), text input and focus. The old one is hidden, and its late events are ignored (`HostWindow.IsMine`). Without the focus nothing here takes it: SDL's restoring and maximising do on Windows, so a maximised window without the focus becomes a normal one over the same place. On X11 without a window manager SDL gives the new window the focus in any case.

A device is refused by an `InvalidOperationException` or an `OutOfMemoryException` too. Other exceptions are faults of the program and go up, with the device still lost. A refused device is let go, as in a start that is given up, and its window is destroyed. The old window stays until a device is there. The lost device and its window are never released, since a release may wait for good; one that is lost while it is made stays too, and the log says its memory. A client that is closing makes no device.

A loss while the first world of the GPU renderer is made is no failure of the world. Its start waits for the new device. If the world then fails for a reason of its own, that means what it does at the start: Compatibility with `world_renderer` `auto`, exit code 0xDEAF with `gpu`.

| Rule | Where |
| --- | --- |
| At most three new devices in any 60 s | `DeviceRecreateRule.Most` |
| Eight new devices in the life of the process, for the memory. After that the title asks for a restart | `DeviceRecreateRule.MostInAll` |
| After a try that failed, or one that reaches the limit of three: the next try 30 s after the last one, or when that limit allows it, whichever is later | `DeviceRecreateRule` |
| A device that lived less than 10 s, or a try that failed: the other driver first. Where there is one driver (macOS, Linux, `force_driver` 2) the same one is tried again after the pause | `DeviceRecreateRule` |
| A driver that is refused: the other one at once, in the same try, if the limits allow it. None with `force_driver` 2, and only Windows has two | `GameController`, `RendererSelection.OtherDriver` |

With OpenGL ES the same path runs through `GlesHost.Recreate`, `GlesGfxDevice.MakeAllOf` and `Take`. It differs in three points. The lost context is destroyed once the new one has taken over, which OpenGL allows, so its textures keep no memory; only its hidden window stays. After `EGL_CONTEXT_LOST` it is destroyed before the new one is made, as EGL demands, and a try that fails then leaves the client without a context until the next. There is no other driver to go to. On every backend the client refuses a new device whose textures are too small for a gump (`GameController.TooSmall`), as at the start.

`DeviceRecreateRule` alone counts. Both limits count every device that the driver has made, also one that is refused then, but no try that ends before there was a device. Its clock is not that of the frames, which counts a long pause as half a second.

By its documentation Direct3D 12 gives a process one device per adapter, and none while a removed one is still held. So after a real driver reset the new device should come from Vulkan. This has not been seen: the tests make their losses up. Without Vulkan the client goes on without drawing, as with the switch off.

Whoever wrote something once must write it again:

- `GfxDevice.Losses` is what an owner uses. It goes up once with each new device. Compare it with the count at the last write. `Resets` and `Forgets` go up too, and `GfxHost.Reset` is raised.
- `HasContent` is only an aid for finding what was forgotten, with `GfxDevice.LiveTextures` and `LiveBuffers`, which are all that are not disposed. It does not say that the content is complete: one sprite written into an atlas sets it for the whole texture, and so does a pass on a target that begins with a clear or a discard. What the GPU renderer draws into a target does not set it.

Each owner compares `Losses` once per frame, before anything is drawn, or where it looks at its texture anyway. If the count is another one, it forgets all it had, and its normal first load does the rest:

| Owner | After a new device |
| --- | --- |
| Atlases of art, gumps, texmaps, lights, glyphs and animations | `TextureAtlas.ForgetLost` disposes every page and raises `AtlasPageClock.FreedEpoch`. The owner forgets its sprites; each loads again when it is looked up |
| What was made with an atlas page: chunk meshes, recordings, laid out text | made again, as after an eviction, because the page is disposed |
| Embedded fonts | decoded again (`Fonts.Tick`). The `SpriteFont` objects stay |
| Solid colours | filled again in the same textures (`SolidColorTextureCache.Tick`), since controls keep them |
| Render targets and the background | new ones at the next `RenderTargets.EnsureSizes`, with new versions. There is no complete world |
| Buffers of the batcher | written before each use; the static indices at the next draw; the visible indices of the mesh layers (`MeshIndexBuffer`) by each layer before its next draw |
| Hue and light tables | written again in the same textures (`UltimaOnline.TickHueTables`) |
| Aura, options logo, the map's label sheet | made anew where they are drawn |
| Land clipping | prepared again, also after a refusal of the earlier device (`GameScene.PrepareLandClip`) |
| Baked light | a new atlas, and no light finds its bake (`GameScene.ForgetLostBakes`) |
| Item instances of a chunk | a new buffer from the copy in memory (`LegacyItemCache.EnsureBuffer`) |
| UI cache | invalidated by `GfxHost.Reset` |
| Minimap | drawn again into its gump's new page (`MiniMapGump.Update`) |
| Map of a packet (0x90, 0xF5) | loaded again; the gump keeps what the packet asked for (`MapGump.SetMap`) |
| World map | image or tiles loaded again, in a format of the new device (`WorldMapGump.Update`). The markers are not read again: an open markers manager still holds the lists |
| Icons of the markers | written again in the same textures, since other gumps keep them, when a world map or the markers manager is open (`WorldMapGump.TickMarkerIcons`) |
| World of the GPU renderer | a new `WorldRenderer`, which streams as after a login |

A sprite looked up during the loss has its right size, because controls keep that, but no pixels. `ForgetLost` drops it too. On FNA's lost device an atlas without a page still gives no texture.

In the world the new window stays black until a frame with the complete world and its light (`RenderTargets.HasCompleteWorld`) was shown. A frame that the window did not take, or a minimised window, does not count (`GfxHost.FrameShown`). Until then the frames are drawn and presented, with a clear over them, and Compatibility counts a frame as incomplete while a look that it asked for is still decoded (`WorldFrameReadiness`), as the recovery from full art memory does.

There is one deadline: 5 s after the new device was accepted, whenever the first frame is drawn. From then on the world that was drawn is shown, also where `land_ready` or the GPU renderer still hold it back (`GameController.HoldFirstPicture`). While nothing was drawn on the world's targets yet (`RenderTargets.WorldDrawn`), its place stays black, under the UI.

The GPU renderer fades a world in that it held back (`WorldSettleGate`), and the first frame of that is still black. The first picture has no such fade: `HoldFirstPicture` ends it (`WorldSettleGate.EndFade`), so the frame that counts as the first picture shows the world in full, and so do those after it.

`ContentOwnerListTests` lists every field of both assemblies that holds a texture, a target or a buffer, and how it comes back. A new field must be entered there.

`DeviceRecreateTests` and `DeviceRecreateRuleTests` cover it, `ContentAfterLossTests` and `ClientContentAfterLossTests` the contents, and `OwnWindowClientTests` the client.

### Small vertex buffers

Direct3D 12 takes at least 64 KiB for each native buffer. A dynamic quad buffer of at most 256 KiB is therefore a place in a shared block of 1 MiB, in units of 4 KiB (`SdlGpuSmallBuffers.cs`); its offset is in the vertex binding. A block is never cycled.

- Uploads are submitted before the draws of the frame, and a write waits on the GPU for draws submitted earlier. So only recorded draws that are not submitted yet can read wrong bytes. `Discard` takes another place when the present one was written or drawn since the last submit, and a place given up is free after the next one. A frame without a present frees them too (`CheckWithoutPresent`).
- Without memory for a block a new buffer throws, as any other. A `Discard` returns false, with the reason in `WriteError`, and the buffer keeps its place and contents.
- A block without a used place is released, except one. Nothing is moved, so one small buffer keeps its block.
- `SdlGpuGfxDevice.BufferMemory` has the bytes asked for, the bytes of the blocks and their number. A lost device goes on counting its blocks in `MemoryHeld`.

### What SDL does not tell

Three refusals leave no sign in SDL's results: a render pass that Vulkan could not begin, memory for a cycled buffer, and a present that ends in a lost surface, which counts as shown.

A frame is two command buffers, the uploads and then the drawing, so an upload ends no render pass. All uploads of a frame run before all its draws. Three rules keep that correct:

- A `Discard` cycles the buffer at once, not at the submit. The draws recorded before it keep the old memory, and the next draw binds the buffer again (`SdlGpuBuffer.Cycles`).
- An `Append` never cycles. Appends that follow each other become one upload, which is recorded before the buffer cycles or is released, and before a submit.
- A texture never cycles, because that would lose the rest of an atlas. So the rule above about sampled pixels is a real one here: such a write would also change the draws before it.

The data goes through one ring of 8 MiB. Each submit has a fence that frees its part. A fence is released only when it is done, and after a submit or a wait in which SDL saw that: SDL puts it straight back into its pool, and its next user resets it. A full ring waits for the oldest submit (`RingWaits` counts the waits, `LastFrameUploadBytes` what a frame uploaded). If one frame fills it alone, its uploads so far are submitted early. Uploads over 4 MiB are split.

Passes and draws (`SdlGpuPasses.cs`):

- A pass opens at its first draw. A `Clear` before that only changes how it begins; one after it ends the pass and begins it again. A pass that was cleared but not drawn to is opened when the next thing needs it closed. Therefore depth and stencil are always stored, also on a target that does not preserve.
- State calls only write down what is wanted. The next draw compares it with what the open pass has and sends the difference. SDL forgets everything but the uniforms with a pass, and the uniforms with the command buffer.
- The uniforms go to each stage by itself, and only when a value that it reads changed.
- Sprite instances are a strip of four corners from a buffer of the device, so the index buffer stays bound.
- All pipelines declare the same three vertex buffers. SDL's Direct3D 12 driver sends the strides when a buffer is bound, not when the pipeline changes. Its Vulkan driver binds from slot 0 up, so the first instances of a pass bind all three.

A pipeline (`SdlGpuPipelines.cs`) is found by program, blend, depth mode and target format, packed into one integer. Those of a normal frame are built with the device: for our targets, and for the composite also in the window's format (BGRA on Direct3D 12 and Vulkan). Another one is built at its first draw and given to `SdlGpuGfxDevice.Log` once, in dev builds. If it cannot be built, its draws are left out and the log says it once.

SDL is called through `ISdlGpuApi`, which must keep a single implementation in the client: NativeAOT then calls it directly. `SdlGpuUploadTests` and `SdlGpuHostTests` run on `FakeSdlGpu`, whose GPU can lag behind, and `SdlGpuDriverTests` on real devices, without a window or on a hidden one, in SDL's debug mode: a message of the Direct3D 12 debug layer or the Vulkan validation layers, where they are installed, fails the test, except for the few that `SdlGpuContext` lists. It also runs all of `GfxContractTests` on them and compares random scenes between the two.

`SdlGpuHost` is its `GfxHost`:

- `BindWindow` makes the device and claims the window. The driver is an argument. SDL would take the hint and the variable `SDL_GPU_DRIVER` before it, so the hint is set for the call and put back.
- The upload ring gives memory back only when the fence of its submit is done.
- A buffer that the open pass has bound ends the pass when it is disposed: SDL's Direct3D 12 driver reads the bound buffers again at the next draw.
- Without memory for a larger back buffer the old one stays, and the camera, the viewport and the targets go by its size until a retry, once a second, succeeds. The render targets have no such rule on any backend: the old one goes, and without memory for the new one the client ends with the reason.
- A present that failed (`GfxHost.PresentFailed`) keeps the pending change, so the frame is drawn again at the usual rate. OpenGL ES does the same.
- `land_surface_clip` starts only when `PrepareLandClip` has built all its pipelines.
- The back buffer of an ordinary frame is the window's texture. The device asks for it at the first draw of a pass on the back buffer, on the drawing command buffer. That is the composite, so the wait for a free frame (two may be in flight, SDL's default) comes after the building of the frame. `GfxHost.WindowWait` has its time. FrameStats counts it as `Present`, as before, and takes it out of the drawing, the composite and the batcher's calls.
- Four kinds of frame are drawn into a texture of ours instead, which `Present` copies to the window with the nearest filter: one that is read (`GfxHost.WillRead`), one for which the window has another size, one for which it has a format without pipelines, and with `MUOC_SDLGPU_COPY=1` (dev builds) every frame. The counter `gpu_copied_frames` of FrameStats has their share.
- The window's texture cannot be read, and nothing of it is there in the next frame. Who reads the back buffer, or any target after the composite, calls `WillRead` before the first draw of that frame (`GameController.ReadsPicture`). Without it `ReadPixels` gives false: its submit would show a half-drawn picture. `WillRead` itself returns false when it comes too late for the frame; a world shot (`GameController.RequestWorldShot`) then stays for the next frame, which is drawn for it. The UI cache, the kept border and a held world are targets of their own, and every frame draws the whole composite, so none of them needs the back buffer of the frame before.
- A clear of the back buffer that no draw follows before the next `BeginPass` is done if nothing has to wait for it: when the frame is copied or already has the window's texture. Otherwise it is left out, as it would ask for the window's texture too early. The picture before it is then neither read nor kept.
- `Present` copies only a texture that something was drawn on. After a resize without a draw the frame counts as not shown (`PresentFailed`), and the client draws it again. If the frame has the window's texture by then and wrote nothing into it, it is cleared to black, because SDL shows it all the same.
- A present mode that is set while the frame has the window's texture is applied after the present: SDL makes the textures again for it.
- A hidden, covered or minimised window gives no texture. The draws on the back buffer are left out and the rest is submitted, which is not an error. When a visible window gives none, as Vulkan's may for a moment, the frame counts as a failed present.
- `Resize` makes a new texture for the copies and a new depth buffer, and waits for nothing: SDL keeps the old texture until the GPU is done with it. Without memory the old one stays and is scaled, until the client asks again.
- The present mode goes to SDL only when it changes, because SDL then waits for the GPU and makes the swapchain again. An unsupported mode becomes vsync. A change that fails is logged once. SDL's Vulkan driver has then already stored the new mode, so the window's mode is not known and the next change goes to SDL whatever it is.
- With Direct3D 12 a target is made for one clear value: transparent black, depth 1. The debug layer warns of a clear to another one. The clear works all the same, so a debug run warns of the opaque black of Compatibility's world and of the light target, which has the colour of the hour. Take `SdlGpuTextureOf` after `FrameCommands`, which ends the pass and does a clear that waits.
- `Dispose` ends the command buffer (submits it if it holds the window's texture, which SDL does not allow to cancel, with the uploads of its draws before it), releases the window, and then the device.

SDL's Vulkan driver lets go of finished command buffers only in a wait, or in the submit that asked for the window's texture. `SdlGpuGfxDevice.Submit` therefore frees upload fences directly only after such a submit. After the others it waits for the fences that are done, which returns at once, and every eighth submit without uploads waits for the GPU.

### The GPU renderer on this device

With `world_renderer` `gpu` or `auto` the drivers are tried in another order: Vulkan, Direct3D 12, FNA. `TryProbe` then also asks for the world's shaders. On macOS there is Metal alone. OpenGL ES is for the Compatibility renderer only. If the world itself cannot be made, `auto` goes on with the Compatibility renderer on the same device, and `gpu` ends with the reason.

`Uo.Render.Renderer` has two ways to send its frame:

| | FNA3D's device, the viewer | Ours (`GfxHost.SharesFrame`) |
|---|---|---|
| Command buffer | its own | the frame's, from `GfxHost.FrameCommands` through `FrameInput.Commands` |
| Submit | at once, so the world comes before all that FNA draws in the frame | with the frame |
| What lies over the world | may be drawn before the call | must be drawn after it: `GameScene.DefersOverlay` records it, and it is replayed |
| Staging slots are free | after a fence of its own | after the frame's fence, from `GfxHost.SubmitReceiver` |

Rules for the shared frame:

- `ISubmitReceiver.Submitted` comes after every submit of a drawing command buffer that did not fail, also without a world in it, and after a read-back in the middle of a frame. There is one receiver. It gets a fence only when it said so just before (`WantsFence`): when the frame carries staging copies. It releases the fence, and not before a wait on it succeeded. The end of the device tells it nothing, so the world goes first: its `Dispose` waits for the GPU and releases the fences.
- After a failed present (`GfxHost.PresentFailed`) the kept recordings of the interface and its baked border are drawn again.
- `FrameCommands` gives zero when SDL has no command buffer: the device is lost. Then nothing is taken from the upload queues.
- An ordinary frame is one submit, or two with uploads of the interface. A full upload ring and a read-back add some. The counter `gpu_submits` of FrameStats has the number.

The renderer's page arrays for animations have an integer format and sampler usage. The shaders only `Load` from them, which Vulkan and Direct3D 12 can. SDL's debug mode refuses such textures with an assertion, so with `MUOC_SDLGPU_DEBUG=1` the GPU renderer is refused before it makes one (`GfxHost.GpuRendererRefusal`). `SharedFrameTests` runs it on real devices without that mode.

## Targets and passes of a frame

- The world target has depth and stencil. The light target has them only while `light_occlusion` needs its stencil (`RenderTargets.EnsureLightStencil`); a candidate pair gets its final format inside the guarded allocation of `TryBeginWorldCandidate`, and nothing replaces it while it is bound. The border target has no depth buffer.
- Without lights (`PrepareLightsRendering`) the light target is neither cleared nor drawn. `RenderTargets.HasLightLayer` says whether it belongs to the world on the screen; read it through `LightLayer`, which is null otherwise. A held world keeps its light layer, a rejected candidate gives it back.
- The GPU world's overlay opens a pass only when sprites were recorded for it. Nothing after it may count on its depth clear.
- `RenderTargets.WorldCover` draws instead of the world for a frame: black, then the callback, clipped to the game view and not scaled with the zoom ("You are dead"). It is set anew in each frame. A covered frame does not end the wait for the first picture.
- `ClipEnd` draws the queue before the clip changes, so what is queued in a nested clip never sees the rectangle of the outer one. Recordings keep that order.
- A chunk mesh is built for one submission kind, ordinary or with land clip coordinates (`ChunkMesh.BuiltLandClip`), also by the loading queue; the other kind builds it again.

## The boundary

Outside `MUOC.Graphics.Fna` the client does not name `Microsoft.Xna.Framework.Graphics` or call FNA3D. Tests in `FnaTypesTests` check it in two ways:

- The source of `src`, `tests`, `tools` and `build` is searched for the namespace, for an alias of one of its parents, and for the library's name as a whole string. Each search has a short list of files that may have it, with the reason. A name that is put together at run time is not found.
- The compiled modules that the unit tests reference are searched for the types and for FNA3D imports. This sees only the variant that was built.

FNA's `Game` and `GraphicsDeviceManager` are still used; only the constructor of `GameController` names the manager.
