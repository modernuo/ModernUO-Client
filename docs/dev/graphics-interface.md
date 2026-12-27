# Graphics interface

The client draws through `ClassicUO.Graphics`, a small interface of its own. FNA does the work behind it, in `ClassicUO.Graphics.Fna`. The XML comments in `GfxDevice.cs`, `GfxResources.cs`, `GfxEnums.cs` and `GfxValues.cs` are the contract; this page is the overview.

| Project | Holds |
|---|---|
| `ClassicUO.Graphics` | `GfxDevice`, `GfxTexture`, `GfxTarget`, `GfxBuffer`, the enums and value types. Next to the interface: `SdlPlatform` (the start of SDL and its settings), `Images` (pictures from and to files) and `NativeLibraries` (the native libraries' file names on Linux and macOS). It does not reference FNA; the math types come from `Uo.Xna`, SDL's bindings from `Uo.Sdl3` |
| `ClassicUO.Graphics.Fna` | `FnaGfxDevice` (the interface on FNA), `FnaHost` (device creation, size, vsync, displays, screenshot, sharing with the GPU renderer), `FnaLog`, `FnaErrorHook`, `FnaLibraries` (FNA's use of `NativeLibraries`) |

The GPU world renderer (`Uo.Render`) does not use the interface. It draws with SDL_GPU on the device that FNA3D made, which `FnaHost` hands out.

## Rules

- **Passes.** `BeginPass` names a target (null: the back buffer) and says for colour and for depth/stencil whether the old contents are kept, cleared or discarded. Discarded contents are undefined, not black. The back buffer, and a target made without `preserve`, cannot be kept.
- **State.** A draw needs clip, pipeline, uniforms and the textures of its program. A backend skips what is set already. A viewport change drops a clip rectangle, so set it again.
- **Closed sets.** Programs, blends, depth modes and samplers are enums. A new one is a new value in every backend, and a row in `GfxStateTableTests`.
- **Checks are shared.** The public methods of `GfxDevice` check the call and then make the backend's `...Core` method, so all backends refuse the same calls. `GfxContractTests` runs the contract on the FNA backend and on `RecordingGfxDevice`, the backend of the tests.
- **Coordinates.** The origin is the top left for viewport, clip, uploads and read-backs, on every driver. Clip space has y up and z from 0 to 1.
- **Winding.** Triangles that run counter-clockwise on the screen are not drawn.
- **Programs** are the techniques of `src/ClassicUO.Renderer/shaders/IsometricWorld.fx`. That file is their definition.
- **Lost device.** The interface knows nothing of it. The callers stop drawing and uploading (`GpuSuspend`). `Resets` counts device resets only.
- **Uploads** have no order to the draws of the same frame: do not change pixels that a draw of the frame has sampled.
- **Optional formats.** Ask `Supports` before a texture of a 16-bit format is made.
- **Failed targets.** `CreateTarget` gives null and `TargetError` says why.
- **Foreign use of the device.** Only the GPU renderer draws beside the interface. `GameScene` calls `ForgetState` after it, and then begins a pass.

## Native libraries on Linux and macOS

.NET does not try names such as `libFNA3D.so.0`, so a resolver must map them. .NET asks a resolver only for the imports of the assembly it is set for, and never for `NativeLibrary.Load`. So each assembly with an `FNA3D` or `SDL3` import needs its own, and exactly one: a second one for the same assembly throws at start. `NativeLibrariesTests` checks this from the compiled code, on Windows too. FNA3D and FAudio link SDL3, so `NativeLibraries` loads SDL3 by its file name before them.

- FNA: `FnaLibraries.Init`, called in `Main`.
- `ClassicUO.Graphics.Fna`: `FnaLibraries` sets it by itself. Load by name only through `NativeLibraries.Load` or `TryLoad`.
- `ClassicUO.Graphics`: no imports of its own; its SDL calls go through `Uo.Sdl3`.
- `Uo.Sdl3` (the SDL3 bindings for FNA and for all our projects): `SdlLibrary` sets it by itself, in a module initializer. The runtime runs that before the first call into the assembly, and NativeAOT runs it before `Main`. `Uo.Render` has no imports of its own.
- `ClassicUO.Client`: `Bootstrap.MapOwnImports` in `Main.cs`, for the `SDL3` import in `GpuDeviceLost`.

The FNA3D binaries for Linux and macOS lack our patch: they do not hand out their SDL_GPU device and have no `FNA3D_SDLGPU_GetTextureEXT`. `FnaHost.SdlGpuTexture` therefore gives zero there.

## The start of SDL

The order is fixed: the native libraries' names, the settings (`SdlPlatform.PrepareProcess`, `FnaHost.PrepareProcess`, the renderer choice), SDL's start, the window. On Windows SDL copies the environment at its first use, so a later variable does not reach it.

- With a device of FNA, FNA starts SDL: its `Game` does it, or `FnaHost.StartPlatform` for a window of ours.
- Any other backend calls `SdlPlatform.Start` instead. It starts video and gamepads, sets FNA's hints that matter to the client and ends SDL with the process. It does nothing when FNA has started SDL already. If FNA starts later, SDL counts both.

## Pictures

`Images` reads PNG and JPEG with SDL and writes PNG. The pixels are those FNA gave: SDL's reader is stb_image too, and `ImagesTests` compares the two byte for byte for every PNG and JPEG kind.

- Pixels are RGBA8, not premultiplied, but with colour 0 where alpha is 0. The batcher's blend adds the colour of a transparent texel, so every reader must do this.
- A `DecodedImage` owns native memory: dispose it. An RGBA PNG stays in the buffer it was decoded to; other kinds are converted.
- SDL has no function for JPEG files. `Images` passes one as a frame of motion JPEG, with the size from its header.
- FNA also read GIF, TGA and QOI files. SDL does not. The client looks for `.png` and `.jpg` only, so this matters for a file with a wrong extension.

## What a second backend still lacks

A second `GfxDevice` can be written, but the client cannot run on it yet:

- An abstract host. `FnaHost` (device creation, size, vsync, displays, read-back of the frame) is a concrete class that the client names.
- The end of a frame. The device has no submit and no present; both are on `FnaHost`.
- Recovery of a lost device or context, which loses every resource (WebGL2).
- A public texture size limit. `MaxTextureSize` is protected, so the atlases cannot fit their pages to a small one.

## The boundary

Outside `ClassicUO.Graphics.Fna` the client does not name `Microsoft.Xna.Framework.Graphics` or call FNA3D. Tests in `FnaTypesTests` check it in two ways:

- The source of `src`, `tests`, `tools` and `build` is searched for the namespace, for an alias of one of its parents, and for the library's name as a whole string. Each search has a short list of files that may have it, with the reason. A name that is put together at run time is not found.
- The compiled modules that the unit tests reference are searched for the types and for FNA3D imports. This sees only the variant that was built.

FNA's `Game` and `GraphicsDeviceManager` are still used; only the constructor of `GameController` names the manager.
