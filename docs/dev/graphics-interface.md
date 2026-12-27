# Graphics interface

The client draws through `ClassicUO.Graphics`, a small interface of its own. FNA does the work behind it, in `ClassicUO.Graphics.Fna`. The XML comments in `GfxDevice.cs`, `GfxResources.cs`, `GfxEnums.cs` and `GfxValues.cs` are the contract; this page is the overview.

| Project | Holds |
|---|---|
| `ClassicUO.Graphics` | `GfxDevice`, `GfxTexture`, `GfxTarget`, `GfxBuffer`, the enums and value types. It does not reference FNA; the math types come from `Uo.Xna` |
| `ClassicUO.Graphics.Fna` | `FnaGfxDevice` (the interface on FNA), `FnaHost` (device creation, size, vsync, displays, screenshot, sharing with the GPU renderer), `FnaImage` (PNG), `FnaLog`, `FnaErrorHook`, `FnaDllMap` (the native libraries' file names on Linux and macOS) |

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

.NET does not try names such as `libFNA3D.so.0`, so a resolver must map them. .NET asks a resolver only for the imports of the assembly it is set for, and never for `NativeLibrary.Load`. So each assembly with an `FNA3D` or `SDL3` import needs its own, and exactly one: a second one for the same assembly throws at start. `FnaDllMapTests` checks this from the compiled code, on Windows too. FNA3D and FAudio link SDL3, so `FnaDllMap` loads SDL3 by its file name before them.

- FNA: `FnaDllMap.Init`, called in `Main`.
- `ClassicUO.Graphics.Fna`: `FnaDllMap` sets it by itself. Load by name only through `FnaDllMap.LoadFna3d`.
- `Uo.Sdl3` (the SDL3 bindings for FNA and for all our projects): `SdlLibrary` sets it by itself, in a module initializer. The runtime runs that before the first call into the assembly, and NativeAOT runs it before `Main`. `Uo.Render` has no imports of its own.
- `ClassicUO.Client`: `Bootstrap.MapOwnImports` in `Main.cs`, for the `SDL3` import in `GpuDeviceLost`.

The FNA3D binaries for Linux and macOS lack our patch: they do not hand out their SDL_GPU device and have no `FNA3D_SDLGPU_GetTextureEXT`. `FnaHost.SdlGpuTexture` therefore gives zero there.

## What a second backend still lacks

A second `GfxDevice` can be written, but the client cannot run on it yet:

- An abstract host. `FnaHost` (device creation, size, vsync, displays, read-back of the frame) is a concrete class that the client names.
- The end of a frame. The device has no submit and no present; both are on `FnaHost`.
- Recovery of a lost device or context, which loses every resource (WebGL2).
- A public texture size limit. `MaxTextureSize` is protected, so the atlases cannot fit their pages to a small one.
- PNG reading and writing outside the FNA project (`FnaImage`, with its rule for transparent texels).

## The SDL_GPU backend

`ClassicUO.Graphics.SdlGpu` draws everything but the program `HueGeo`, on Vulkan and Direct3D 12. It has no window yet, its back buffer is a texture that nothing presents, and the client does not use it. The shaders for Metal are there, but it was never run on it.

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

A pipeline (`SdlGpuPipelines.cs`) is found by program, blend, depth mode and target format, packed into one integer. Those of a normal frame on the back buffer are built with the device. Another one is built at its first draw and given to `SdlGpuGfxDevice.Log` once, in dev builds. If it cannot be built, its draws are left out and it counts once as a failed submit.

SDL is called through `ISdlGpuApi`, which must keep a single implementation in the client: NativeAOT then calls it directly. `SdlGpuUploadTests` runs on `FakeSdlGpu`, whose GPU can lag behind, and `SdlGpuDriverTests` on real devices without a window, in SDL's debug mode: a message of the Direct3D 12 debug layer or the Vulkan validation layers, where they are installed, fails the test, except for the few that `SdlGpuContext` lists. It also runs all of `GfxContractTests` on them and compares random scenes between the two.

## The boundary

Outside `ClassicUO.Graphics.Fna` the client does not name `Microsoft.Xna.Framework.Graphics` or call FNA3D. Tests in `FnaTypesTests` check it in two ways:

- The source of `src`, `tests`, `tools` and `build` is searched for the namespace, for an alias of one of its parents, and for the library's name as a whole string. Each search has a short list of files that may have it, with the reason. A name that is put together at run time is not found.
- The compiled modules that the unit tests reference are searched for the types and for FNA3D imports. This sees only the variant that was built.

FNA's `Game` and `GraphicsDeviceManager` are still used; only the constructor of `GameController` names the manager.
