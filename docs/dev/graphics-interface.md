# Graphics interface

The client draws through `ClassicUO.Graphics`, a small interface of its own. FNA does the work behind it, in `ClassicUO.Graphics.Fna`. The XML comments in `GfxDevice.cs`, `GfxResources.cs`, `GfxEnums.cs` and `GfxValues.cs` are the contract; this page is the overview.

| Project | Holds |
|---|---|
| `ClassicUO.Graphics` | `GfxDevice`, `GfxTexture`, `GfxTarget`, `GfxBuffer`, the enums and value types. Of FNA it uses only the math types |
| `ClassicUO.Graphics.Fna` | `FnaGfxDevice` (the interface on FNA), `FnaHost` (device creation, size, vsync, displays, screenshot, sharing with the GPU renderer), `FnaImage` (PNG), `FnaLog`, `FnaErrorHook`, `FnaDllMap` |

The GPU world renderer (`Uo.Render`) does not use the interface. It draws with SDL_GPU on the device that FNA3D made, which `FnaHost` hands out.

## Rules

- **Passes.** `BeginPass` names a target (null: the back buffer) and says for colour and for depth/stencil whether the old contents are kept, cleared or discarded. Discarded contents are undefined, not black. The back buffer, and a target made without `preserve`, cannot be kept.
- **State.** A draw needs clip, pipeline, uniforms and the textures of its program. A backend skips what is set already. A viewport change drops a clip rectangle, so set it again.
- **Closed sets.** Programs, blends, depth modes and samplers are enums. A new one is a new value in every backend, and a row in `GfxStateTableTests`.
- **Checks are shared.** The public methods of `GfxDevice` check the call and then make the backend's `...Core` method, so all backends refuse the same calls. `GfxContractTests` runs the contract on the FNA backend and on `RecordingGfxDevice`, the backend of the tests.
- **Coordinates.** The origin is the top left for viewport, clip, uploads and read-backs, on every driver. Clip space has y up and z from 0 to 1.
- **Uploads** have no order to the draws of the same frame: do not change pixels that a draw of the frame has sampled.
- **Optional formats.** Ask `Supports` before a texture of a 16-bit format is made.
- **Failed targets.** `CreateTarget` gives null and `TargetError` says why.
- **Foreign use of the device.** Only the GPU renderer draws beside the interface. `GameScene` calls `ForgetState` after it.

## The boundary

Outside `ClassicUO.Graphics.Fna` nothing names `Microsoft.Xna.Framework.Graphics` or calls FNA3D. Two tests in `FnaTypesTests` hold this: one reads the source of `src`, `tests` and `tools` (with a short list of tests that compare with FNA), the other reads the compiled modules. FNA's math types, `Game` and `GraphicsDeviceManager` are still used; only the constructor of `GameController` names the manager.
