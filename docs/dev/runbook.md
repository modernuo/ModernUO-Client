# Runbook: build, convert, run, test

This runbook covers building the ModernUO client, converting a UO install into an asset pack, running the client against a pack and a local ModernUO server, running the tests, and the switches and checkers used to verify changes. Paths use `<repo>` (the checkout), `<uo-install>` (a UO client folder) and `<pack>` (a converted pack folder).

Related docs: [pack-format.md](pack-format.md), [data-formats.md](data-formats.md), [bodies.md](bodies.md), [layer-rules.md](layer-rules.md), [render-order.md](render-order.md), [graphics-interface.md](graphics-interface.md), [macos.md](macos.md) (build, run and test on Apple silicon).

## Prerequisites

- .NET 11 SDK (`global.json` pins 11.0.100, rolling forward to later feature bands). Every project targets `net11.0` and uses `LangVersion` preview; FNA and FileEmbed keep their own targets (net8.0, netstandard2.0). FNA references `src/Uo.Xna` and `src/Uo.Sdl3`, so both have its target; `Uo.Xna` also has its C# version.
- Git submodules:

  ```
  git submodule update --init --recursive
  ```

  | Path | Upstream | Fork |
  |---|---|---|
  | `external/FNA` | `modernuo/FNA`, branch `modernuo/26.10-patched` | yes |
  | `external/SDL` | `modernuo/SDL`, branch `modernuo/3.4.22-patched` | yes |
  | `external/FileEmbed` | `SirCxyrtyx/FileEmbed` | no |

  FNA carries nested submodules (FNA3D among them; `tools/fna3d/build-fna3d.ps1` builds FNA3D from the `modernuo` fork), so the recursive flag is required. A fresh worktree has empty submodule folders until you run the command.
- FNA's basic types (points, rectangles, colours, vectors, matrices) are compiled into `Uo.Xna.dll` from the copies in `src/Uo.Xna`. `external/Directory.Build.targets`, which MSBuild imports by itself, takes them out of `FNA.dll`; the fork is not changed for this. It does the same with SDL3's C# bindings, which `src/Uo.Sdl3` compiles from the submodule's own file (`SDL3.Legacy.cs`, the one that FNA's sources are written against). After moving the FNA submodule:
  - build error `UOXNA`: FNA renamed or dropped a file of the list. Correct the list and the copies;
  - build error `UOSDL3`: FNA compiles the bindings from another file. Name that one in `Uo.Sdl3.csproj` and in the list;
  - `FnaReferenceTests.OurExtraImports_AreThoseOfSdl3Cs` fails: SDL3-CS changed an import that `src/Uo.Sdl3/SdlNative.cs` copies from `SDL3.Core.cs`. Copy it again;
  - `FnaReferenceTests.OurCopies_AreFnasSources` fails: FNA changed a copied file. Read the change, then copy the file again;
  - `BasicTypesTests.Types_LiveInOurAssembly` fails: FNA defines one of the types in another file too.

  Files that FNA adds are compiled into `FNA.dll` without a change here.
- Prebuilt native libraries are committed under `external/x64`, `external/lib64` and `external/osx`. The client build copies the set for the host OS next to the executable.
- A NativeAOT publish also needs a C++ toolchain (Visual Studio C++ tools on Windows) and the static `muoc_mp3` library (see below).

## Build the client

The solution `ModernUOClient.sln` holds every project: `src/`, `tests/`, the C# projects in `tools/`, and the FNA and FileEmbed projects from `external/`.

```
dotnet build <repo>/src/MUOC.Client/MUOC.Client.csproj -c Release
dotnet build <repo>/src/MUOC.Client/MUOC.Client.csproj -c Debug
```

Output goes to `<repo>/bin/Release/` and `<repo>/bin/Debug/`. The executable is `muoc`.

### The `MuocDevTools` property

`build/DevTools.props` defines `MuocDevTools`, once for `src/`, `tools/`, `research/` and `tests/` (each folder's `Directory.Build.props` imports it). It defaults to `true` in every configuration. When true it adds the `MUOC_DEVTOOLS` compile constant.

What `MUOC_DEVTOOLS` includes:

- `DevBench` (scripted runs) and the per-phase timings of `FrameStats`.
- Runtime world-renderer switching and the `-ecsdriver` argument.
- The checkers `MUOC_LAYER_CACHE_CHECK` and `MUOC_FUNNEL_CHECK`.
- `MemLog` (`MUOC_MEM_LOG`).

Code that exists only for developers is guarded by `#if MUOC_DEVTOOLS`; the guard is its only marker.

A client without dev tools:

```
dotnet build <repo>/src/MUOC.Client/MUOC.Client.csproj -c Release -p:MuocDevTools=false
```

In that build the DevBench, those checkers and the environment overrides do nothing. The settings switches still work. Build and test both variants for any change that touches guarded code.

The variant without dev tools builds into its own folders: `bin/Release-nodev` (or `bin/Debug-nodev`) for the client, `bin/nodev` and `obj/nodev` inside each project. The two variants never share an assembly. At startup the client compares its own setting with that of the `Uo.Render.dll` it loaded and stops with a "Mixed build" error if they differ.

The replay static-state and rental gate (including `StaticStateTripwire`) requires a separate audit build. An ordinary test run skips seven audit tests with the reason `Replay pool gate requires -p:MuocReplayPoolAudit=true`. Run the complete replay gate explicitly:

```
dotnet test tests/MUOC.UnitTests -c Release -p:MuocDevTools=true -p:MuocReplayPoolAudit=true --filter FullyQualifiedName~Replay
```

The audit flag only enables shared-pool instrumentation with developer tools; ordinary client builds retain their pool paths.

### NativeAOT publish

`MUOC.Client.csproj` sets `PublishAot` to true. A standalone executable:

```
dotnet publish <repo>/src/MUOC.Client/MUOC.Client.csproj -c Release -r win-x64 -o <out>
```

Notes:

- `win-x64` publishes target x86-64-v3 (`IlcInstructionSet`): a CPU with AVX2, FMA and BMI2.
- On Windows, ILC finds the linker through Visual Studio. `tools/fps-test/publish-aot.ps1` (on `poc/modern-client` only) wraps the command in `vcvars64` and adds `-p:IlcUseEnvironmentalTools=true`.
- The publish links the static MP3 decoder (`external/x64-static/muoc_mp3.lib`, `external/lib64-static/libmuoc_mp3.a`, `external/osx-static/libmuoc_mp3.a`). If the library is missing the publish fails with `CUOMP3`. Build it with `src/native/muoc_mp3/build-windows.sh`, `build-linux.sh` or `build-macos.sh`, or pass `-p:MuocMp3Optional=true` to publish without music.
- `-p:MuocMibcPath=<file.mibc>` applies a static PGO profile (opt-in; `tools/pgo/collect_mibc.py` on `poc/modern-client` collects one).

### Shader toolchain

`FrameUniforms` and the HLSL frame buffer share a 160-byte layout. The final `WorldModes` word stores option A in bit 0 and CoT Gradient in bit 1; their masked properties preserve the other mode. Regenerate the shaders after changing that encoding.

The default-off explicit tie prototype adds separate `sprite_vstie`, `sprite_pstieopaque` and `sprite_pstiealpha` variants in all formats. Its second vertex uniform and typed indirection/winner resources leave the compatibility variants unchanged. Logical world viewports clamp to 640x480 through 7680x4320 independently of the switch. See [GPU tie order](gpu-tie-order.md) for the depth/order contract and incomplete GEO/LAND_SURFACE/device coverage.

The Gpu world renderer's shaders are compiled ahead of time and committed: `src/Uo.Render/Shaders/compiled/` holds DXIL (D3D12), SPIR-V (Vulkan) and MSL (Metal, as text) for each shader variant, and `Uo.Render` embeds them. A normal build or NativeAOT publish needs no shader compiler and no Windows SDK. On FNA3D's device the client's Gpu path always runs on Vulkan and needs the SPIR-V files. On our own device (`graphics_backend` `sdlgpu` or `auto`) it runs on Vulkan, on Direct3D 12, which takes the DXIL files, or on Metal, which takes the MSL files (written for it, never run). A build without them runs `auto` on the Compatibility renderer and logs why; `gpu` exits with an error.

You need DXC only when you change a shader source (`src/Uo.Render/Shaders/*.hlsl`) or the variant list (`ShaderVariant` items in `Uo.Render.csproj`). Three tools are used:

- DXIL: the `dxc.exe` of the Windows SDK 10.0.26100.0 (`C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\dxc.exe`). Override with `-p:Dxc=<path>`.
- SPIR-V: the official DXC release v1.9.2609 from https://github.com/microsoft/DirectXShaderCompiler/releases (the SDK's dxc has no SPIR-V backend). Unpack it anywhere; the default path is `C:\Repositories\tools\dxc\v1.9.2609\bin\x64\dxc.exe`. Override with `-p:DxcSpirv=<path>`.
- MSL: SPIRV-Cross `vulkan-sdk-1.4.370.0` (commit `9386697ee`, https://github.com/KhronosGroup/SPIRV-Cross), built from source: `cmake -S <spirv-cross> -B <build>`, then `cmake --build <build> --config Release`. Taken from `PATH` unless given with `-p:SpirvCross=<path>`.

Regenerate:

```
dotnet build <repo>/src/Uo.Render/Uo.Render.csproj -c Release -p:CompileShaders=true
```

It rewrites the compiled files and `Shaders/compiled/<name>.hlsl.sha256`: the SHA-256 of the source with CR removed, then that of each compiled file. Leave `MuocDevTools` on. The build fails if a tool is missing. Commit the compiled files and hash files with the source change. `ShaderBundleTests` fails when a source or a compiled file no longer matches its stored hash, and when `Uo.Render` does not embed all three formats.

The MSL (version 2.1) comes from a SPIR-V compiled with `METAL` defined, which is not kept:

- `METAL` makes the vertex position `precise` and invariant, because SDL compiles the text with Metal's default options, fast maths included. SDL does not set Metal's `preserveInvariance`, without which, as far as we know, `[[invariant]]` has no effect, so equal depths in two programs rest on equal arithmetic. It also adds 0.5 to the interpolated atlas page before the cut to an integer (`PAGE` in `sprite.hlsl`). The other formats keep their bytes.
- SDL's order on Metal is one row for all buffers of a stage, uniform buffers first, then storage buffers; textures and samplers have rows of their own. A new or moved resource needs its number in the `Msl...` properties of `Uo.Render.csproj`; a variant names one of them in `Msl`.
- `ShaderBundleTests` compares bindings, entry points, buffer layouts and the values passed between the stages with the SPIR-V and with the renderer's `CreateShader` calls. No Metal compiler is involved: only `xcrun metal` or a Mac proves that the text compiles: `bash tools/macos/build.sh shaders`, also a step of the workflow `macOS`.
- Draws start at instance and vertex 0. On Metal and Vulkan the shader's numbers contain the first instance, on Direct3D they do not.

The Legacy renderer's `src/MUOC.Renderer/shaders/IsometricWorld.fxc` is a separate, FNA effect. Regenerate it only with the repo-local `src/MUOC.Renderer/shaders/fxc.exe` (9.29.952.3111), using `/T fx_2_0 /O3 /Fo` as in `compile_shaders.bat`; the Windows Kits `fxc` and the default optimization produce different bytes even for the unchanged shader.

#### OpenGL ES shaders

`MUOC.Graphics.Gles` embeds GLSL ES 3.00 text, committed in `src/MUOC.Graphics.Gles/Shaders/compiled/`: two vertex shaders and one pixel shader, made from `src/MUOC.Graphics/Shaders/HueSprite.hlsl`, which it shares with the SDL_GPU backend below. That source is a port of the techniques of `IsometricWorld.fx` except `HueGeoTechnique` (OpenGL ES has `HueTechnique` and `HueInstancedTechnique` only). FNA keeps drawing with the `.fx` file, so a change to those is made in both, and both backends' shaders are regenerated. `IsometricWorld.fx.sha256` beside the source holds the hash of the `.fx` file the port was last compared with; `GlesShaderTests` fails when that file changes, and its message says what to do. A normal build or NativeAOT publish needs neither compiler.

You need the two tools only when you change `HueSprite.hlsl` or the generator in `MUOC.Graphics.Gles.csproj`:

- DXC v1.9.2609, the same official release as for the Gpu shaders above.
- SPIRV-Cross `vulkan-sdk-1.4.370.0` (commit `9386697ee`, https://github.com/KhronosGroup/SPIRV-Cross), built from source: `cmake -S <spirv-cross> -B <build>`, then `cmake --build <build> --config Release`.

Both are taken from `PATH` (`dxc`, `spirv-cross`) unless given. The Windows SDK's `dxc` has no SPIR-V backend, so on Windows pass the path:

```
dotnet build <repo>/src/MUOC.Graphics.Gles -c Release -p:CompileGlesShaders=true -p:DxcSpirv=<dxc> -p:SpirvCross=<spirv-cross>
```

The one change made to SPIRV-Cross's text is the pixel shader's default float precision, `mediump` to `highp`; line ends are LF, which `.gitattributes` keeps. Each `<name>.glsl.sha256` holds the hash of the source and of the file, both without CR. Commit them with the source change. `GlesShaderTests` fails when either no longer matches, and when the text no longer fits `GfxUniforms` or the vertex layouts.

#### SDL_GPU sprite shaders

`MUOC.Graphics.SdlGpu` embeds the four programs `Hue`, `HueInstanced`, `LandClip` and `LandSurface`, made from the same `HueSprite.hlsl` with `SDL_GPU` defined and committed in `src/MUOC.Graphics.SdlGpu/Shaders/compiled/`: SPIR-V (Vulkan), DXIL (Direct3D 12), DXBC (Direct3D 12 chips without shader model 6) and MSL (Metal). A normal build needs no compiler.

To regenerate you need DXC and SPIRV-Cross as above, and the `fxc.exe` of the Windows SDK 10.0.26100.0 (`bin/10.0.26100.0/x64`), so it works on Windows only. Do not use the old `fxc.exe` in `src/MUOC.Renderer/shaders`: it has no shader model 5.1. All three are taken from `PATH` unless given:

```
dotnet build <repo>/src/MUOC.Graphics.SdlGpu -c Release -p:CompileSdlGpuShaders=true -p:DxcSpirv=<dxc> -p:SpirvCross=<spirv-cross> -p:Fxc=<fxc>
```

The same tools give the same bytes whatever the folder or the line ends of the source. Each `<name>.sha256` holds the hash of the source without CR and those of the four files. `SdlGpuShaderTests` fails when one no longer matches, and when the bindings are not the ones `SDL_CreateGPUShader` documents.

## Convert a UO install into a pack

The converter is `tools/Uo.Converter`. Full conversion:

```
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --uo <uo-install> --out <pack>
```

- `--out` is required. There is no default output folder.
- `--uo` is the client folder (the one with `tiledata.mul`, `client.exe` and the art, map and sound files).
- The client version comes from, in order: `--client-version x.y.z.w` (the letter form such as `4.0.11c` also works), `--cuo-settings <settings.json>` (its `clientversion`), then `client.exe` (version resource, else the version format call of pre-resource clients). Pass `--client-version` when the exe has no readable version.
- Supported installs: 4.0.11c and later, MUL or UOP. Below 7.0.9 the converter uses the old tile data and multi layouts. `verdata.mul` is not applied; the converter prints a warning if one is present.
- The run ends with a verify step that reads the pack back and compares it with the loaders in `tools/MUOC.Assets.Mul`. The exit code is 0 on success, 2 when verify fails and 1 on argument errors.
- Debug PNGs go to a temp folder, or to `--debug <dir>`. The animation previews go to its `anim` folder. If either is the pack or lies below it, the run is refused before anything starts.
- A `manifest.json` that is damaged or cut off is refused with exit code 1, by every command that reads one, and nothing is changed.

Other arguments (the full list is the usage line the converter prints on an unknown argument, in `tools/Uo.Converter/CommandLine.cs`; the signing options are in [Signed packs](#signed-packs-optional)):

| Argument | Meaning |
|---|---|
| `--previous <pack>` | The last published pack: its sprites and frames keep their places (see "The next release of a pack") |
| `--created <UTC time>` | Write this time into the manifest. Without it the manifest has no time, so equal input gives an equal pack |
| `--only <a,b,...>` | Convert only these sections into an existing `--out` and keep everything else |
| `--facet-base 1=0[,a=b]` or `none` | Overlay facet = base facet pairs (pack-format.md, "Facet overlays"). Default: `1=0` when facets 0 and 1 both convert with the same size. `none` writes every facet self-contained |
| `--no-maps`, `--no-anims`, `--no-gumps`, `--no-fonts`, `--no-cliloc`, `--no-speech`, `--no-sounds`, `--no-music` | Skip one section in a full run |
| `--body-choices <bodies.json>` | The shard's body set, read when anims are converted (see [bodies.md](bodies.md)) |
| `--bodies 400,0xC8` | Convert only these body ids (debugging) |
| `--verify-only` | Read and verify an existing pack; write nothing |
| `--format b5g5r5a1\|rgba8\|bc7`, `--page-size`, `--anim-page-size`, `--raw-pages`, `--compress-pages` | Experimental page format and compression variants. The defaults are the ship profile in [pack-format.md](pack-format.md) |
| `--threads n`, `--facets 0,1`, `--pages a-b`, `--regions n` | Limit threads or the converted subset (debugging) |
| `--gump-def <file>` | Read this `gump.def` instead of the install's |
| `--gump-report`, `--audio-report <pack>` | Read-only reports; they write nothing |
| `--packs-root <dir>` | Add a protected packs root (see below); may appear anywhere in the arguments |

`--only` section names: `art`, `tex`, `hues`, `tiledata`, `data`, `layers`, `gumps`, `fonts`, `cliloc`, `speech`, `sounds`, `music`, `maps`, `anims`. `--anims-only` is shorthand for `--only anims`. `data` writes multis, lights, tileart and equipconv. `layers` writes `layerrules.bin` from the built-in rules. (The printed usage line omits `layers`; the code accepts it.)

An `--only` run matches the page format of the pack it extends (taken from the first art page) unless `--format` is given, and it does not clear the output folder. A full run deletes only the files listed in the previous output's `manifest.json` and refuses a non-empty folder that is not a converter output.

### bodies.json

`--body-choices <bodies.json>` is the shard admin's choice of animation bodies, made once at import. Keys: `preset` (`t2a`, `uor`, `lbr`, `aos`), `forceOldAnimations`, `remodels`, `additions` (`standins`, `newest`), `sequences` (`none`, `target`) and `extras`. The pack holds exactly the resolved set; the client does no body remapping. Without the argument the default choices apply. The choices are recorded in the manifest, so `--verify-only` and later `--only` runs that do not rebuild anims reuse them. Details: [bodies.md](bodies.md).

### Pre-UOP (legacy) installs

Point `--uo` at the pre-UOP folder (MUL files only, down to 4.0.11c). Give `--client-version` if `client.exe` has no readable version. No other flag is needed.

### Reusing unchanged files

When only some sections change, build the new pack from a hard-linked copy of the old one, then run `--only` for the changed sections:

```
cp -al <old-pack> <new-pack>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --uo <uo-install> --out <new-pack> --only gumps,layers
```

The converter never writes a pack file in place. It writes a temp file in the same folder and moves it over the target, which replaces the directory entry and leaves the hard-linked source untouched. It also drops stale files that an older pack linked in (`hues.bin`, `tiledata_ext.bin`) so the manifest stays correct. The manifest is rewritten with new hashes.

### The next release of a pack

Players download only what changed, so art must not move between releases. Give the last published pack:

```
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --uo <uo-install> --out <new-pack> --previous <last-published-pack>
```

- Keep every published pack until the next one is made from it. Always use the last published one; an older one makes players download the art added since again.
- The previous pack is only read, and may lie in a protected folder. The converter checks its files against its manifest and stops, before it writes anything, when they differ, when `--out` overlaps it, or when this run's page format, page size or chunk size is another one.
- It works with `--only` too. It affects `art`, `tex` and `anims`.
- Removed and edited art leaves unused space, and the animation tables only grow. Leave `--previous` out for a full repack: when the converter says that a table is full, or when much of the art was redrawn. Players then download all pages once. A full table shows only while anims are converted, so that run leaves an incomplete `--out` folder (exit code 1): do not use or publish it.

### Protected pack folders

Packs under a configured packs root are immutable: the converter refuses to write or delete there. The roots are the `UO_PACKS_ROOTS` environment variable (separated by `;`), any `--packs-root <dir>` arguments, and on Windows a built-in default root. Convert into a folder outside every root. `--verify-only` and `--verify-files` may read a protected pack.

## Run the client against a pack

The client reads its assets from the pack. It finds the pack folder in this order:

1. `-pack <dir>` on the command line, or `"pack"` in `settings.json`.
2. A `pack` folder next to the executable that holds a `manifest.json`.
3. A `pack` folder in the UO directory that holds a `manifest.json`.

It stops with an error if `manifest.json` is missing or the pack format is newer than the client supports.

The client needs no UO directory. It takes the client version from `clientversion` if that is valid (sanitized), else from the pack manifest's `sourceClientVersion`, and sends that text to the server; the resolved version is not written back to `settings.json`. `ultimaonlinedirectory` is optional: when it is set and exists, it is the folder for the remaining loose reads (`Clilocs.txt`, `Sounds/<id>.wav`); otherwise the executable's folder is. Gumps, fonts, cliloc and speech come only from the pack: there is no MUL/UOP fallback, and a pack without `gumps/gumps.bin` or one of the `text/` files is refused. Skills, skill groups, world map images, the string dictionary and the hand-edited text/def files come from the pack (pack-format.md). A pack converted before revision 1.2 has no `skills.bin` and is refused: convert again.

Settings come from `settings.json` next to the executable, or from the file named by `-settings <file>`. Command-line arguments start with `-`, take one value (flags such as `-skiploginscreen` take none) and override the file. Relevant keys:

| `settings.json` key | Command line | Meaning |
|---|---|---|
| `ip`, `port` | `-ip`, `-port` | Server address; defaults `127.0.0.1` and `2593` |
| `clientversion` | `-clientversion` | Protocol version, for example `7.0.103.0` |
| `ultimaonlinedirectory` | `-uopath` | UO install folder |
| `pack` | `-pack` | Pack folder |
| `username`, `password` | `-username`, `-password` | Account; `saveaccount` must be true for the file to keep them |
| `autologin`, `saveaccount` | `-autologin true`, `-saveaccount false` | Log in at startup; do not store the account |
| `fps`, `vsync` | `-fps 0`, `-vsync false` | `0` is uncapped (the frame-limit slider's "Off" step in Options) |
| `world_renderer` | `-worldrenderer auto\|gpu\|compatibility` | See below |
| `window_display` | `-display <index\|name>` | The monitor the window opens on; see [Monitor and GPU](#monitor-and-gpu) |
| `own_window` | | The client opens its window and runs its frames itself (`SdlGameHost`) instead of through FNA, which still draws, and plays sound unless `sdl_audio` is on. Off by default; read once at startup. The log says `window host: own` or `window host: FNA`. In dev builds only, the variable `MUOC_OWN_WINDOW=1` or `0` overrides the key |
| `graphics_backend` | | What draws: `fna` (default), `gles`, our own OpenGL ES 3.0 (`GlesHost`), `sdlgpu`, our own SDL_GPU (`SdlGpuHost`: Direct3D 12, then Vulkan on Windows; Vulkan on Linux; Metal on macOS, never run), or `auto`, the first that starts of OpenGL ES, Direct3D 12 and Vulkan (Metal alone on macOS). All but `fna` need `own_window`. With `world_renderer` `gpu` or `auto`, `sdlgpu` and `auto` both try Vulkan and then Direct3D 12 (Vulkan alone on Linux), and `gles` is refused. macOS has Metal alone, for both renderers; `gles` is refused there and `force_driver` has no effect on the other two. `force_driver` `2` leaves only Vulkan to `sdlgpu` and `auto`, and `1` only OpenGL ES to `auto`. With `world_renderer` `gpu` or `auto`, `1` has no effect on `sdlgpu` and `auto`: OpenGL cannot draw that world, so both still try Vulkan and then Direct3D 12. SDL_GPU: SDL is asked for the driver before there is a window; device, window and pipelines can still refuse after that. Each refusal is logged as `graphics_backend sdlgpu refused: <driver>: <reason> (driver: <adapter>, ...); trying ...` or `starting on FNA`, and the player is told once when FNA draws instead, but not with `auto`. The log says `graphics backend: SDL_GPU <driver>, <adapter>`, and `[renderer] software graphics adapter: ...` when the CPU draws (WARP, llvmpipe, SwiftShader; also with `gles`). `vsync_mailbox` works, `land_surface_clip` too, `depth_model` stays off. OpenGL ES: it is tried on a hidden window first (context, 24-bit depth, 8-bit stencil, no sRGB, our shaders); if anything is refused, the client starts on FNA, tells the player once and logs `graphics_backend gles refused: <reason> (driver: ...)`. `vsync_mailbox` has no effect with it, and `depth_model` and `land_surface_clip` stay off. Read once at startup. The log says `graphics backend: FNA` or `graphics backend: OpenGL ES ...; loss notices: ...` ([signs of a lost context](graphics-interface.md#a-lost-context)). In dev builds only, the variable `MUOC_GRAPHICS_BACKEND` with one of the values overrides the key, `MUOC_SDLGPU_DEBUG=1` makes our SDL_GPU devices in SDL's debug mode, and `MUOC_SDLGPU_COPY=1` copies every frame of theirs to the window instead of drawing into the window's texture ([presenting](graphics-interface.md#the-sdl_gpu-backend)) |
| `device_recreate` | | After a loss of the device the client makes a new one on a new window and goes on (`GameController.RecreateDevice`). Off by default; with `graphics_backend` `gles` and `sdlgpu`; read at each loss. The contents of all textures are made again; no real driver reset has been tried yet. See [graphics-interface.md](graphics-interface.md#a-new-device-after-a-loss) |
| `sdl_audio` | | Sound effects and music play through SDL (`SdlSoundOutput`) instead of through FNA, which mixes with FAudio; FAudio is then not started. Off by default; read once at startup. The log says `sound output: SDL` or `sound output: FNA` |
| `profilespath` | `-profilespath <dir>` | Profile folder (never saved to the file) |
| | `-skiploginscreen`, `-nomessagebox`, `-packetlog` | Flags |

Example against a local ModernUO server on the default port:

```
<repo>/bin/Release/net11.0/muoc -settings <settings.json> -profilespath <profiles> \
    -ip 127.0.0.1 -port 2593 -autologin true -skiploginscreen -saveaccount false \
    -pack <pack> -username <account>
```

The client stores a password in `settings.json` as an encrypted string (`Crypter.Encrypt`, a machine-specific key). Write the encrypted `<password>` into a throwaway `settings.json` instead of passing it on the command line. `-password <password>` is encrypted on read but is visible in the process list. `-password_enc` takes an already encrypted value. ModernUO creates an account on first login by default.

### Running several instances

Several clients can run on one machine against one install and one pack.

- **The pack** is opened read-only with `FileShare.Read`, so any number of clients share it. Do not regenerate a pack in place while clients run (on Windows the rename over an open page fails); publish a new pack folder and start new clients with `-pack`.
- **Files are written atomically** (temp file, then rename; `AtomicFile`), so no instance ever reads a half-written `settings.json`, `profile.json`, `gumps.xml`, `macros.xml` or world map image. A save waits at most about 200 ms for another instance's read (Windows), then is dropped and logged; the next save retries. A file that failed to load is copied to `<name>.bak` before the next save replaces it.
- **Shared files are last-writer-wins.** Two instances logged in as the same character share one profile folder and the last one to save wins; the same holds for `globalprofile.json`, `lastcharacter.json` and `settings.json`. There is no locking. For independent state give each instance its own `-settings <file>` and `-profilespath <dir>`.
- **Logs, journals, screenshots and crash dumps** carry the process id in their name (`2026-11-10_01-02-03_<pid>_packets.log`), so instances started in the same second do not share a file.
- **The client's log** goes to the console and to `Logs/<local start time>_<pid>_client.log` in the current directory, with UTC times. A file is continued in `..._client.1.log` at 16 MB, and the ten newest `*_client*.log` files are kept. It names the shard, the account given on the command line and new characters, never the password. A stalled console (a QuickEdit selection) also holds up the file: past 4,096 waiting lines the rest are dropped and counted.
- **Memory** is per process: plan on roughly 0.7-0.9 GB working set per Legacy client and about 0.25 GB more with the Gpu world (see `memory-footprint.md`). `DOTNET_GCHeapHardLimit` applies to each process separately.

### World renderer

`world_renderer` (or `-worldrenderer`, which wins for one run and is not saved) is `auto`, `gpu` or `compatibility` (`legacy` is still accepted). Players set it in Options (Video): Automatic (recommended), GPU or Compatibility; it takes effect on the next start. The initial choice is logged as a `[renderer]` line; runtime art-capacity safety can temporarily select Compatibility while preserving that preference. `auto` picks the Gpu renderer when SDL_GPU on Vulkan works (or on Direct3D 12, with `graphics_backend` `sdlgpu` or `auto`) and the Compatibility (FNA batcher, code name Legacy) renderer otherwise. With those two backends it also picks Compatibility on a software adapter, and on Metal until the GPU renderer has been seen on a Mac; `gpu` runs on both. `gpu` exits with an error if the Gpu world cannot start. The window title shows `[Compatibility renderer]` in dev builds only.

`gpu_art_starvation` defaults to false in both build variants, until its GPU proving gates pass. GPU art grows immediately for distinct submitted-page demand within a per-client byte allowance, calculated from the actual upload format and mip chain. `ArtAllowance` holds the provisional Low/Medium/High steady ceilings (256/320/512 MiB) and the 256 MiB replacement reserve in one place. Art, texmaps and non-indexed animations share that allowance; Indexed8 animations, staging, targets and Legacy atlases are separate. A known starved frame cannot overwrite the displayed world/light targets, including after the ordinary settle timeout. An unfit or failed growth requests Compatibility at a frame boundary; loading after growth has a 1500 ms deadline.

Compatibility warms into a temporary world/light pair, committing only a complete current frame. Required asynchronous animation misses and retained looks block commit; speculative decodes do not. After 1500 ms, or with no complete preserved frame, localized loading text replaces the stale world while UI/input/network continue. Two candidate allocation failures terminate with a renderer resource error. Resize invalidates preserved dimensions. Device loss remains fatal.

After a complete Compatibility frame, a conservative CPU survey counts fresh-GPU-view scenery (including shader-hidden art), whole Legacy meshes and current dynamic references. GPU retry requires 120 consecutive fitting frames with 20% headroom and a 5..60 second exponential backoff; a stable 30-second GPU recovery resets strikes on later fallback. GPU resources are created only after admission, and a temporary candidate must be complete before the effective renderer changes. Options shows the active renderer/reason; failed retry candidates do not repeat the localized fallback notice. A live tier grant change uses this same teardown and retry path to apply the new allowance. No in-world art-array shrinking is implemented. Four-client memory measurements must revisit these provisional ceilings.

With FrameStats enabled, `art_required_pages`, `art_required_kib`, `art_live_kib`, `art_retiring_kib` and `art_allowance_kib` report per-frame demand/headroom. Exact window peaks, including held frames, are `gpu_art_peak_required_pages`, `gpu_art_peak_required_bytes`, `gpu_art_peak_live_bytes` and `gpu_art_peak_retiring_bytes`; `gpu_art_starved_frames`, `gpu_art_fallbacks` and `gpu_art_retries` record recovery activity. Compatibility retry demand is a conservative upper bound, rather than pixel-exact visibility. Counter data, allocation deltas and real growth/fallback/retry captures remain required before claiming practical frequency or performance benefits.

### Monitor and GPU

`window_display` (or `-display`, which also writes the key) picks the monitor the window opens on: an SDL display index (0-based, in SDL's display order) or a display name, matched exactly first (ignoring case), then as part of a name, so `-display 1` and `-display "LG HDR"` both work. The window keeps its saved `window_position` when that lies on the chosen monitor and is centred on it otherwise; a maximized or borderless window then fills that monitor. An index or name that matches nothing opens on the primary. Without `window_display`, `window_position` alone decides, on whatever monitor holds it: positions left of or above the primary are negative and are kept (they were clamped to 0 before); a position on no monitor opens at the primary's top-left. The client saves the window position at exit.

At startup the client logs one `[display]` line: the display index, name, id and usable bounds, what chose it, the graphics adapter in use and its driver (FNA3D D3D11, OpenGL or SDLGPU with its backend), and `FNA3D_PREFER_LOW_POWER`. With FNA3D on D3D11 or OpenGL the adapter name is the one FNA3D reports (`D3D11 Adapter`, `OpenGL Renderer`); with SDL_GPU it is the SDL_GPU device name.

Rendering on an integrated GPU (a laptop or a desktop with a monitor on the integrated GPU's output):

- Set `FNA3D_PREFER_LOW_POWER=1` in the environment before starting the client. FNA3D's D3D11 driver then opens the low-power adapter, and the SDL_GPU (Vulkan) device is created with `preferlowpower` (the same hint is checked by the Gpu renderer probe, `RendererStartup.cs`). Check the adapter in the `[display]` line.
- If the driver still picks the discrete GPU, use the Windows per-app GPU preference: Settings > System > Display > Graphics, add `muoc.exe`, Options > Power saving. It applies at the next start.
- A window on a monitor wired to one GPU while another GPU renders works, but every presented frame is copied across adapters; time on the GPU that owns the monitor.

Display changes (screens unplugged or turned off, mode, scale or orientation changes, the window moving display) are guarded (`DisplayChangeGuard.cs`, `GameControllerDisplayGuard.cs`). Explicit sizes (`SetWindowSize`, DevBench and driver `winsize`, the DPI rescale) are clamped to the usable bounds of the window's display and logged. Sizes taken from the window itself (a user or OS resize, maximize, borderless, the sync after a change) are not clamped, so a window spanning monitors or left on a small virtual display keeps its size. SDL display events start a display-set change that settles 1.5 s after the last event; presents are held while it lasts. The window moving to another display, or its effective scale changing, with the displays unchanged, starts a window change that settles after 250 ms and does not hold presents; the scale event SDL raises at startup is ignored. While either lasts, explicit resizes, FNA's resize and adapter resets and the DPI rescale wait, and are applied once at the settle. A change still receiving events 8 s after its first event is cut off (a change starting less than 1.5 s after the previous settle counts as the same run, so events spaced just over the settle period are capped too): what it held is applied, presents resume, and display events get the usual handling until they stop for 1.5 s (the DPI rescale still waits for Windows to give the window its new DPI). Presents are also held while the window has no output, and while it is minimized, occluded or hidden (automation ignores the window flags). Logs `[display]` lines.

A lost GPU device (driver reset, VK_ERROR_DEVICE_LOST) does not end the session (`GpuDeviceLost.cs`, `DeviceLostSurvive.cs`). Nothing is drawn or presented again (every frame takes the minimized path, at a 16 ms legacy-loop sleep or the event loop's wait), atlas sprite uploads (with FNA an atlas with no page yet creates none), the multi map, the minimap, the world map image and marker icons are skipped, chunk meshes are not built (they stay dirty), atlas page evictions stop, and resize and window-display events that would reset the device are dropped; packets, world updates, audio and input keep running, so the character stays logged in. A server disconnect does not auto-reconnect (`reconnect`) while surviving, a login that completes while surviving disconnects instead of entering the world, and first-sight art, texmap and gump requests count as handled (no decode is queued). The window title says `Graphics device lost: still connected, close the window to log out` (or `disconnected`), the taskbar flashes once, and a `[device-lost]` status line (private bytes, draws, texture uploads, vertex/index/instance buffer uploads, uploads skipped) is logged every 30 s (`MUOC_DEVICE_LOST_STATUS_MS`, dev builds). Closing the window logs out as usual and exits with code 0 without the GPU teardown. A loss FNA3D reports through its error callback goes through the client's `FnaErrorHook` (`MUOC.Renderer/FnaErrorHook.cs`, installed in `Client.Run` over FNA's callback): a D3D11 buffer or texture Map that failed with a DXGI device-removed code returns to FNA3D, and the loss enters the survive state at the next Update or present. Every other FNA3D error keeps FNA's callback (log, then throw): SDL_GPU's failed fence submit on a lost device (`SDL_SubmitGPUCommandBufferAndAcquireFence failed`) still saves and exits with 0xDEAD, because FNA3D waits on the NULL fence right after it, and so does a creation failure on a lost device. With `MUOC_SIMULATE_DEVICE_LOST=<s>` the simulated loss enters the same state; in a release build it now leaves the client running without drawing (before the bake-in a release build exited 0xDEAD). Any automated run (dev builds) ends on a loss instead: a DevBench run (plan, go, spots, ui, pick or relog; `MUOC_FRAMESTATS` alone is normal play), a `-ecsdriver` script session or a `MUOC_NET_REPLAY` replay logs one `[bench]`, `[driver]` or `[replay]` `GPU device lost (survive): ... exit code 0xDEAD` line and exits with 0xDEAD without a message box, so `run-fps-test.ps1`, `gpu-fault-repro` and the `-ecsdriver` harnesses detect it by exit code instead of waiting for their timeout; only interactive play survives. With `graphics_backend` `gles` a lost context enters the same state, and no OpenGL function is called any more. With `sdlgpu` and `device_recreate` the client makes a new device and leaves the state in the same Update if that works; then an automated run goes on too.

## Signed packs (optional)

**Signing is optional.** With the defaults nothing is signed and nothing is checked. An unsigned pack is a normal pack. There is no central key and the project has no key of its own. A shard that wants signed packs makes its own key. The file format is in [pack-format.md](pack-format.md), "Signature".

### Converter options

| Option | Meaning |
|---|---|
| `--create-pack-key <key.pem>` | Write a new P-256 private key and print its fingerprint. Stands alone, apart from the password options |
| `--sign-key <key.pem>` | Sign the pack that this command writes. At most twice, for two different keys. Needs `--out` |
| `--sign-key-password-file <file>` | Read the key's password from this file. Line ends at its end are dropped |
| `--no-key-password` | The key has no password. Required for such a key, and for making one |
| `--sign-only --out <pack> --sign-key <key.pem>` | Sign an existing pack. Takes no other command or stage |
| `--verify-files --out <pack>` | Compare all files with the manifest and show the signature. Needs no UO install. Writes nothing |
| `--expect-key <fingerprint>` | With `--verify-files` or `--verify-only`: fail unless this key signed the pack |

```
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --create-pack-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --uo <uo-install> --out <pack> --sign-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --sign-only --out <pack> --sign-key <key.pem>
dotnet run -c Release --project <repo>/tools/Uo.Converter -- --verify-files --out <pack> --expect-key <fingerprint>
```

The password comes from `--sign-key-password-file`, else from the environment variable `UO_PACK_KEY_PASSWORD`, else from a question on the console. It is never an argument. Without a console and without the other two the command fails instead of waiting. Two keys given by file or variable share one password.

Exit codes:

| Command | 0 | 1 | 2 |
|---|---|---|---|
| `--create-pack-key` | key written | refused | |
| `--sign-only` | signed | refused, or the manifest cannot be read | files differ from the manifest, the manifest is not usable, or the folder holds a copy of a key or password file |
| `--verify-files` | files match; the signature, if any, is intact (and by the expected key) | refused, or the manifest cannot be read | files differ, the manifest is not usable, the signature is damaged or wrong, or the expected key did not sign |
| `--verify-only` | verify passed | refused, or an error | verify failed, the signature is damaged or wrong, or the expected key did not sign |
| a conversion with `--sign-key` | converted and signed | refused, or stopped by an error | verify failed, or the pack could not be signed |

**Without `--expect-key` a pack signed by anyone passes, and so does an unsigned one.** The check then only says that a signature, if there is one, fits the manifest. Give `--expect-key` to check who signed.

Signing rules:

- A signature goes only on a manifest that matches every file of the folder. Signing hashes the whole pack once more.
- The command refuses a key or password file inside the output pack, and a folder that holds a copy of one.
- With `--only` for `render-clips`, `render-poses`, `render-profiles` or `render-placement-patches` and a key, the folder is compared first. If it differs, nothing is changed (exit code 2).
- A command that writes a pack without `--sign-key` removes an old signature before its first change. It says `the pack is now unsigned`.
- Report commands refuse the signing options. `--verify-only` refuses `--sign-key`.
- A published pack in a protected packs root is immutable, so `--sign-only` refuses it. Sign before you publish. `--verify-files` may read it.

### Keys

**Make a key.** `--create-pack-key` asks for a password (twice at a console) and writes an encrypted PEM file (PKCS#8, AES-256-CBC, PBKDF2 with SHA-256, 600,000 rounds). On Linux and macOS only the owner can read the file. On Windows it gets the folder's rights, so pick a folder that only you can read. The command never overwrites a file. It refuses a path inside a pack, inside a git checkout or under a protected packs root. It prints the fingerprint, which is what goes into `pack_keys`. It is public.

**Keep it.** One key per shard, with the person who publishes. Never put the key or its password in a pack, a repository or anything that players download.

**Back it up.** Keep a copy of the key file on a medium that is not online, and the password apart from it. A lost key or password cannot be recovered. You then make a new key and every client needs the new fingerprint.

**Change it.** `pack_keys` is a list and a pack can carry two signatures.

1. Make the new key.
2. Sign each pack with both: `--sign-key <old.pem> --sign-key <new.pem>`, in the same command. Signing replaces the whole file, so a later command with one key leaves one signature.
3. Ship settings that list both fingerprints.
4. When your players have those settings, sign with the new key only and drop the old fingerprint.

If a key is stolen, drop its fingerprint from the settings you ship and sign with a new key at once. There is no other way to revoke a key: a client that still lists it still accepts it.

### Client settings

All are in `settings.json`. The client has no command line or environment override for them.

| Key | Default | Values |
|---|---|---|
| `pack_signature` | `"off"` | `"off"`: `manifest.sig` is not opened. `"warn"`: the client starts, and says on the login screen and in the log what is wrong. `"require"`: the client does not start without a good signature by a key in `pack_keys`, and says why. Case is ignored. An unknown word counts as `warn`. Read once at startup |
| `pack_keys` | `[]` | The trusted fingerprints, `p256:` and 64 hex digits. Used when `pack_signature` is not `"off"`. With `require` and an empty list, every pack is refused. The client adds nothing to the list by itself |
| `pack_report` | `false` | `true`: answer a shard that asks which pack the client uses (see "Shard messages") |
| `loose_files` | `true` | `false`: read no loose files from outside the pack (see below). Independent of the other three. Read once at startup |

**The file check.** When `pack_signature` is not `"off"` or `pack_report` is on, the client also compares the pack's files with the manifest. It does this after the start, on one low-priority thread. With both off there is no thread and no file is opened.

- A difference is shown on the login screen and, in the game, as a system message each time you enter the game. With `require` a message box opens too, if the login screen is up when the result arrives. **The client does not stop or disconnect, in any mode.** `require` refuses only at start, and only for the signature.
- With `pack_report` alone the player is told nothing about the result.
- `anim/`, `gumps/`, `text/` and `audio/` files are hashed only when their size or date is not the one in the note of the last complete check. A change that keeps both is not found. All other files are hashed at every check.
- The note is written after a check with no difference. It lies in the per-user folder `pack-checks` beside `art-layouts` (`%LOCALAPPDATA%\ModernUO\pack-checks`, `$XDG_CACHE_HOME/ModernUO/pack-checks`, `~/Library/Caches/ModernUO/pack-checks`; `<dir>-pack-checks` beside `MUOC_SHARED_CACHE_DIR` when set). Deleting it only means that the next check hashes everything.
- The check runs once after the start. It does not watch the folder. A shard's question lists the folder again (see "Shard messages").
- At the end of a check the folder is listed once more. If a file is new, gone, or has another size or date, the result is dropped and the check runs again. If the folder has changed again by then, the pack counts as different and the message says that it was changed during the check. The player and a shard that asked get the same result.
- When a check runs again, the login screen's earlier message about the files is withdrawn until the new result is there.
- While `pack_signature` is not `"off"` or `pack_report` is on, `art_layout_cache` does nothing, because the client must use the art that is checked.
- On Windows a patcher cannot replace a pack file with a move over it while the client has the file open, which includes this check. `File.Replace` works on a file that only this check has open. Other parts of the client keep pack files open during play and do not allow it, `gumps/gumps.bin` for example. Do not update the pack of a running client: publish a new folder and start new clients with it.

**A pack that is not complete.** With any setting, a pack file that is missing, cannot be read or is damaged when the client first loads its files opens a message box with the file's name and the advice to repair the pack. The client then ends. A damaged `text/cliloc.bin` or `text/speech.bin`, and a missing or damaged sound or music file, are only logged; the client goes on without them. An entry of `loose/prof.txt` that is not complete (no `end`, or a keyword without its value) is skipped and logged.

**`loose_files: false`.** The client does not read `files_override`, `Clilocs.txt`, `Sounds/*.wav` or the text and def tables in the UO folder, nor the world map's own files beside the client (`Data/Client` `*.map`, `*.csv`, `*.xml`, `*.zones.json` and `MapIcons`). The pack's `loose/` folder is still read. One trace line in the log starts with `loose_files is off:` and names what was ignored. A pack converted before `loose/` existed then has none of those tables, so convert it again.

### For shard operators

Signing is optional. Use it if you want players to know that a pack is yours and complete, or want to know which pack a client says it runs.

A closed client is these settings, shipped by your launcher or download:

```json
"pack_signature": "require",
"pack_keys": [ "<your fingerprint>" ],
"loose_files": false
```

Add `"pack_report": true` if your server asks.

**What it gives:**

- The client refuses to start with an unsigned pack, a pack signed by another key, or a manifest that was changed after signing.
- Changed, missing and extra files are found and shown to the player, and reported to a server that asks.
- Loose files and overrides are not read.

**What it does not give:**

- The client is open source. A changed client can skip every check and say anything. **A report proves nothing.** Use it to flag and ask, not to ban. The reverse also holds: an unknown hash can be an honest player with an old or self-converted pack.
- A player can edit `settings.json`. The refusal message even says to set `warn`. These settings hold for a player who leaves them alone.
- A player with changed files can still play. See "The file check".
- An old pack that you signed stays valid. Compare the reported hash with the packs you have released.
- `Data/Client/*.txt` beside the client (vegetation, trees, chairs, containers and other lists) is still read, with `loose_files` off too, and is not checked. Editing `vegetation.txt` can change what "Hide vegetation" removes. You can forbid that option (see "Shard messages").
- In `anim/`, `gumps/`, `text/` and `audio/`, a change that keeps a file's size and date passes the check.
- Nothing looks at the client's memory, the graphics driver or overlays.

**Publishing.** Convert, sign, then run `--verify-files --expect-key <your fingerprint>`. Publish `manifest.sig` with the pack. Your patcher must fetch it too, although the manifest does not list it. Do not let a launcher put its own files into the pack folder: an extra file counts as a difference.

### Shard messages

For server authors. **ModernUO does not send these messages yet.** Both are sub-commands of packet `0xF0`. Lengths and numbers are big-endian.

**Which pack do you use (`0xF0 0x50`).** Server to client, 5 bytes:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 05` |
| 3 | 1 | `50` |
| 4 | 1 | version, `01` |

Client to server, 38 bytes:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 26` |
| 3 | 1 | `50` |
| 4 | 1 | version, `01` |
| 5 | 1 | state of the file check: 0 not checked, 1 running, 2 match, 3 differ |
| 6 | 32 | SHA-256 of the `manifest.json` that the client loaded at start |

- The client answers only with `pack_report` on. Otherwise it sends nothing. A question of another length or version is ignored.
- One question per connection is answered. Later ones are ignored.
- State 1 is followed by one more answer when the check ends, if the connection is still open. That answer can be 0 (the check failed), 2 or 3.
- Before it says match or differ, the client lists the folder again. If a file is new, gone, or has another size or date, the check runs again (answer 1, then the result). A folder that changes again meanwhile is answered with 3.
- The player is told at the question, with one log line and one system message. The answer to a question during the login is sent at once, and the system message comes when the player enters the game. It is dropped if the connection ends before that.
- The answer does not say whether the pack is signed or what `pack_signature` is.

**Allow or forbid options (`0xF0 0x51`).** Server to client, 9 bytes, no answer:

| Offset | Bytes | Value |
|---|---|---|
| 0 | 1 | `F0` |
| 1 | 2 | length, `00 09` |
| 3 | 1 | `51` |
| 4 | 1 | version, `01` |
| 5 | 4 | forbidden bits: bit 0 (value 1) "Hide vegetation", bit 1 (value 2) "Trees to stumps" |

- Unknown bits are ignored. A message of another length or version changes nothing.
- A later message replaces the earlier one. A new connection starts with nothing forbidden. A server that sends nothing forbids nothing.
- While an option is forbidden, it has no effect, its box in the options is greyed out and its macro only says that it is not allowed. The player's profile keeps the choice.
- It needs no setting and works with any pack. As with the report, a changed client can ignore it.

## Unit tests

```
dotnet test <repo>/tests/MUOC.UnitTests -c Release
dotnet test <repo>/tests/Uo.Converter.Tests -c Release
```

Both projects use xUnit and FluentAssertions. `MUOC.UnitTests` references the client project. Filter with `--filter <ClassName>`.

Tests that need a pack or an install skip themselves when it is not available:

| Variable | Used by |
|---|---|
| `MUOC_TEST_PACK` | Pack-reading tests such as `TileDrawOracleTests` |
| `MUOC_TEST_GUMP_PACK`, `MUOC_TEST_TEXT_PACK` | `GumpPackTests`, `TextPackTests` (a pack with a gump or text section) |
| `MUOC_TEST_GUMP_DEF`, `MUOC_TEST_GUMP_DEF_PACK` | Gump alias test (a `gump.def` and a pack converted with it) |
| `MUOC_LEGACY_UO`, `MUOC_LEGACY_PACK` | Pre-UOP import tests (an install with `map0.mul`; a pack converted from it) |
| `MUOC_CLASSIC_UO` | `Uo.Converter.Tests` body tests (an install with `anim.mul` and `Bodyconv.def`) |
| `MUOC_REPO_ROOT` | `WriteSiteBudgetTests`, to name the repo root explicitly |

Notable test classes:

| Class | Covers |
|---|---|
| `Ecs/ClassAMemberTests` | Fails when a record-only world-state field gets a setter or a backing field, or a cache field loses its setter |
| `Ecs/WriteSiteBudgetTests` | Fails when direct writes to the world-state fields that keep a setter grow or shrink against `Ecs/WriteSiteAllowlist.txt` |
| `Ecs/WorldWriterTests`, `Ecs/WorldWriterMobileTests*` | The `WorldWriter` operations and their ECS mirror |
| `Ecs/WorldState*Tests` | ECS readers and their checkers (contents, equipment) |
| `Ecs/LayerRules*Tests` | The equipment layering rules |
| `Ecs/MobileClockTests`, `Ecs/MobileFrameCacheTests` | The mobile update clock and the frame cache |
| `Assets/PackOutputTests`, `Assets/PackLoadingTests` | Pack writing (never in place) and loading |
| `RendererSelectionTests` | World renderer selection |
| `Uo.Converter.Tests`: `BodyChoicesTests`, `LegacyImportTests` | `bodies.json` resolution and legacy install import |

### The write-site budget

`WriteSiteBudgetTests` scans `src/MUOC.Client` with a regex scanner. It compares the count of direct writes to the class A (ECS-owned) fields that still have a setter (X/Y/Z, `Serial`, the Mobile's notoriety, input and step-sound fields, an item's animation fields and `IsMulti`, the Mobile's step-queue methods), per file and field, with `tests/MUOC.UnitTests/Ecs/WriteSiteAllowlist.txt`. The count may only go down. The test fails on a new write, and also when the allowlist is above the real count. Regenerate the allowlist only on purpose, and say why in the PR:

```
MUOC_WRITE_BUDGET_REGEN=1 dotnet test <repo>/tests/MUOC.UnitTests -c Release --filter WriteSiteBudgetTests
```

`MUOC_WRITE_BUDGET_DUMP=<file>` writes every found site as `file:line:field:receiver:kind`.

### The record store: refs, the stress build and the reference files

Client code reads and writes records through `Records` and `RecordQueries` (`src/MUOC.Ecs/Records.cs`). A `ref` or an `EcsRow` from them is valid only until the next structural change of the store: a record created or deleted, or a component or a tag added or removed. Read it again after every call that may do one of these. A release build does not detect a ref kept too long: it reads old values, loses writes, or writes to another record. The remarks on `RecordStore` list the other misuse that is silent.

`-p:MuocRecordStress=true` builds a variant that finds such refs. Every structural change moves the store's arrays and fills the old ones with nonsense, so a kept ref shows at once. It has output folders of its own (`stress`), works with both `MuocDevTools` values and is slow; do not measure with it.

```
dotnet test <repo>/tests/MUOC.UnitTests -c Release -p:MuocRecordStress=true
```

One failure is expected there: `EffectPoolTests.A_Warm_Pool_Allocates_Nothing_Per_Effect`, because the new arrays are allocations.

`MirrorParityTests` and `ReplayReferenceTests` drive a world with server packets and compare hashes of its state with `Ecs/MirrorParity.txt` and `Replay/ReplayReference.txt`. When a change of behaviour is intended, write the files again; that run fails on purpose, and the next one without the variable must pass:

```
MUOC_PARITY_REGEN=1 dotnet test <repo>/tests/MUOC.UnitTests -c Release --filter "MirrorParityTests|ReplayReferenceTests"
```

A regeneration accepts whatever the code gives. The commit that has the new files must therefore name the intended change.

To find or show a difference, run `MirrorParityTests` on the code before the change with `MUOC_PARITY_DUMP=<folder>/before` and on the code after it with `MUOC_PARITY_DUMP=<folder>/after`. Each run writes what every step changed. A run that finds, beside its own dump, another one that differs from it fails with the first packet after which the states differ, and with the records and components of both sides.

## Settings switches

These `settings.json` keys select ECS, renderer, network and frame-pacing paths. Defaults are from `src/MUOC.Client/Configuration/Settings.cs`. A new ECS path lands with its switch off; the old path stays until the new one is the default and has been verified.

| Key | Default | Meaning |
|---|---|---|
| `world_renderer` | `auto` | World renderer: `auto`, `gpu`, `compatibility` (or `legacy`) |
| `gump_decode_budget` | `false` | Count gump worker decodes in their own 32 MiB in-flight budget ([buffer-pools.md](buffer-pools.md)) |
| `vsync_mailbox` | `false` | With vsync on, present in mailbox mode where supported. Off (since 2026-11-22): FIFO vsync with present on change is the default; mailbox at the display rate can show a frame twice or skip one as presents drift against the scanout. A saved value is kept |
| `motion_above_display_rate` | `false` | With present on change and a present that does not wait for the vblank (vsync off, or mailbox), frames while something moves present at three times the display rate; an idle screen still presents on change. Up to three times the draws while moving |
| `gpu_art_starvation` | `false` | The Gpu art array grows within the tier allowance; an unfit or failed growth falls back to Compatibility and retries Gpu later. See [World renderer](#world-renderer). Checker `MUOC_GPU_ART_STARVATION_CHECK=1` |
| `gpu_shadow_source_parity` | `false` | The Gpu renderer maps shadow sources as Legacy does (the full shadow source quad and inset point samples), so shadow placement matches between renderers. Checker `MUOC_GPU_SHADOW_SOURCE_CHECK=1` |
| `cot_gradient_shader` | `true` | Gpu renderer, circle of transparency in Gradient mode: the gradient is computed in the shader. See [GPU Gradient circle of transparency](#gpu-gradient-circle-of-transparency-stage-1). Checker `MUOC_COT_GRADIENT_SHADER_CHECK=1` |
| `mobile_strip_order` | `false` | Depth key mode. A mobile's strip below its anchor row is split at the standing tile's bottom vertex (25 px under the anchor): the rows above it take + 0.75 instead of + 2, so they draw under a mobile one diagonal ahead (a horse's hooves no longer show through a player standing south or east of it) and still over the land and statics there; the rows further down keep + 2 (the land two diagonals ahead). `mobile_wall_order` caps and raises the near rows as the strip. No scan; an extra instance only for a layer whose lower strip crosses the split. Env `MUOC_MOBILE_STRIP_ORDER=1\|0`; checker `MUOC_MOBILE_STRIP_CHECK=1` |
| `effect_mobile_order` | `false` | Depth key mode. Each mobile gets one comparison anchor for effects (mount, rider, seated parts and equipment as one unit) while its world strips keep their depths, so an effect is drawn wholly in front of or behind a mobile. See [effect-mobile-order.md](effect-mobile-order.md). Checker `MUOC_EFFECT_MOBILE_CHECK=1` |
| `pick_drawn_order` | `false` | Of two objects under the cursor, the one drawn in front is selected: the walk's pick compares their drawn depth at the cursor (a mobile's and an item's strips and adds from the records their extract's select makes for the draw, with the frame cache's wall scan, submerged and chair inputs; a multi piece's transparent - 0.01; land and statics + 0.5) instead of the bare base key, which picked a static one diagonal ahead over the mobile legs drawn in front of it. Equal depths keep the walk's later object. Env `MUOC_PICK_DRAWN_ORDER=1\|0`; checker `MUOC_PICK_ORDER_CHECK=1` |
| `effect_pool` | `false` | The effects a world drops (duration, arrival, range, clear) are reused for later effect packets instead of allocating one per packet (`EffectPool`: a destroyed effect waits 2 s, then is reset field by field; 256 per kind, about 0.4 MB when full). Env `MUOC_EFFECT_POOL=1\|0`; no checker (a reflection unit test checks the reset) |
| `render_metadata` | `false` | Loads the pack's authored render metadata (`render/*.bin`: placement patches, clip, pose, shadow, roof and item facts). A pack without it changes nothing. See [render-placement-patches.md](render-placement-patches.md), [pack-format.md](pack-format.md). Checkers `MUOC_RENDER_METADATA_CHECK=1` and the per-family `MUOC_RENDER_*_CHECK` in [diagnostics.md](diagnostics.md) |
| `render_group_metadata` | `false` | Uses the pack's authored render groups (enclosure membership) for ordering. See [render-groups.md](render-groups.md). Checkers `MUOC_RENDER_GROUP_CHECK=1`, `MUOC_RENDER_GROUP_ORDER_CHECK=1` |
| `render_animation_phase` | `false` | Experimental: needs the High preset and `render_metadata`; applying any preset clears it. See [animation-phase.md](animation-phase.md). Checker `MUOC_RENDER_ANIMATION_PHASE_CHECK=1` |
| `land_ready` | `false` | The last complete world and light pair stays on screen while this frame's draw still waits for CPU chunk publication, held at most 250 ms. Checker `MUOC_LAND_READY_CHECK=1` |
| `mobile_fade_in` | `false` | A mobile the server creates fades in from alpha 0 (the upstream behaviour). Off: drawn at its target alpha from its first frame (no flash when a dismount leaves the horse). Env `MUOC_MOBILE_FADE_IN=1\|0`; checker `MUOC_MOBILE_FADE_CHECK=1` |
| `item_fade_in` | `false` | As `mobile_fade_in`, for items placed in the world. Costs walking frames up to 0.16 ms at p95. Env `MUOC_ITEM_FADE_IN=1\|0` |
| `fade_time_based` | `true` | Object fades (roof, max Z, new objects) catch up the 20 ms steps a long frame missed, so a fade takes about 220 ms at any frame rate. Env `MUOC_FADE_TIME_BASED=1\|0` |
| `idle_on_spawn` | `false` | A new mobile plays its first idle on its first update (the upstream behaviour; a crowd fidgets in sync). Off: its first idle comes at the steady-state residual of the idle delay. Env `MUOC_IDLE_ON_SPAWN=1\|0` |
| `view_margin_cull` | `false` | With `view_margin` on, the Legacy walk leaves out margin chunk-mesh sprites (land, statics, multi pieces) whose quad misses the view. Env `MUOC_VIEW_MARGIN_CULL=1\|0`; `MUOC_VIEW_MARGIN_CHECK=1` also tests each sprite left out |
| `view_margin_body` | `false` | With `view_margin` on, each mobile is tested against the view grown by its own body's reach (frames, shadow, mount, equipment; capped at 320 beside, 300 above, 200 below) instead of the fixed 160/260 px. Env `MUOC_VIEW_MARGIN_BODY=1\|0`; checker `MUOC_VIEW_MARGIN_BODY_CHECK=1` |
| `chunk_light_cache` | `false` | Each chunk keeps its light emitters in offer order, so the light search reuses them instead of rescanning; invalidated on season and pack changes. Env `MUOC_CHUNK_LIGHT_CACHE=1\|0`; checker `MUOC_CHUNK_LIGHT_CACHE_CHECK=1` |
| `legacy_flush_lazy`, `legacy_small_flush` | `false`, `0` | Legacy renderer, with `legacy_instanced_sprites`. Lazy: after an instance flush the instanced technique stays applied until a quad, mesh or direct draw needs the other one, so back-to-back instance flushes (and the last one before End) skip the technique restore, the pass re-apply and the quad stream bind; a parameter change or Begin still re-applies. Small flush: an instance flush of at most that many sprites (at most 256), drawn while the normal technique is applied and it is `HueTechnique`, goes up as the quads the instances expand to, so it switches no technique. Same draws and pixels either way. FrameStats keys `leg_pass_applies`, `leg_technique_sets`, `leg_stream_binds`, `leg_small_flushes`, `leg_small_flush_sprites` (whole frame, all passes); small-flushed sprites are also counted in `leg_quad_sprites` (they go up as quads), so compare `leg_quad_sprites - leg_small_flush_sprites` across small-flush on and off. A `legacy_small_flush` above 256 or below 0 is clamped on load. Env `MUOC_LEGACY_FLUSH_LAZY=1\|0`, `MUOC_LEGACY_SMALL_FLUSH=<n>`; driver `legacyflush on\|off`, `smallflush <n>`; checker `MUOC_LEGACY_FLUSH_CHECK=1` |
| `legacy_chunk_items` | `false` | Legacy renderer, with `legacy_instanced_sprites`, circle of transparency off: settled chunk items are replayed at their original walk positions instead of rebuilding their sprites. Env `MUOC_LEGACY_CHUNK_ITEMS=1\|0` |
| `light_occlusion_cache` | `true` | With `light_occlusion`: each surface glow keeps the objects its occluder search found and later frames test only those, until a chunk, the light or the drawn chunks change. Same occluders as the full search. Env `MUOC_LIGHT_OCCLUSION_CACHE=1\|0`; checker `MUOC_LIGHT_OCCLUSION_CACHE_CHECK=1` |
| `light_occlusion_bake` | `true` | With `light_occlusion`, its cache and `light_batch`: a masked glow is drawn once with its occluders cut out into a 1024 x 1024 atlas slot (8 MB with its stencil) and later frames draw the slot as one quad. Env `MUOC_LIGHT_OCCLUSION_BAKE=1\|0`; checker `MUOC_LIGHT_OCC_BAKE_CHECK=1` |
| `light_occlusion_bake_world_phase` | `true` | With `light_occlusion_bake`: a bake's key holds the light's world-pixel sub-pixel phase instead of the frame matrix's, so walking at a fractional zoom does not re-bake every glow each frame. Env `MUOC_LIGHT_OCC_BAKE_WORLD_PHASE=1\|0` |
| `span_reader` | `true` | Read packets with SpanReader and build them with SpanWriter. A packet a handler reads past its end ends the connection, logged with its bytes. Off: the old StackDataReader/Writer path. Read once at startup |
| `net_ring` | `false` | Decode received bytes into a double-mapped 256 KB ring per connection and frame and read packets in place; send through a bounded 128 KB ring that ends the connection when the socket takes nothing for 5 s. A platform that cannot map the ring keeps the old path (one log line). Read once at startup |
| `event_loop_macos` | `false` | macOS: wait between frames in SDL's Cocoa wait, ended by a kqueue over the socket and the cross-thread wake, instead of the legacy loop. Windows always uses its event loop and ignores the key |
| `device_lost_survive` | `false` | A lost GPU device (driver reset, VK_ERROR_DEVICE_LOST) no longer exits the client with 0xDEAD. Nothing is drawn or presented again (every frame takes the minimized path, at a 16 ms legacy-loop sleep or the event loop's wait), atlas sprite uploads (an atlas with no page yet creates none), the multi map, the minimap, the world map image and marker icons are skipped, chunk meshes are not built (they stay dirty), atlas page evictions stop, and resize and window-display events that would reset the device are dropped; packets, world updates, audio and input keep running, so the character stays logged in. A server disconnect does not auto-reconnect (`reconnect`) while surviving, a login that completes while surviving disconnects instead of entering the world, and first-sight art, texmap and gump requests count as handled (no decode is queued). The window title says `Graphics device lost: still connected, close the window to log out` (or `disconnected`), the taskbar flashes once, and a `[device-lost]` status line (private bytes, draws, texture uploads, vertex/index/instance buffer uploads, uploads skipped) is logged every 30 s (`MUOC_DEVICE_LOST_STATUS_MS`, dev builds). Closing the window logs out as usual and exits with code 0 without the GPU teardown. A loss FNA3D itself reports (its error callback throws) still saves and exits with 0xDEAD. With `MUOC_SIMULATE_DEVICE_LOST=<s>` the simulated loss enters the same state. Device recreation is a later step. No checker: nothing is computed differently. Off until a live check with a simulated loss |

## Environment variables

Checkers compare a new path with the old one and log mismatches. Do not measure performance with a checker on. Variables marked "dev" work only with `MuocDevTools=true`.

| Variable | Meaning |
|---|---|
| `MUOC_LAYER_CACHE_CHECK=1\|N` | Dev. Compare cached `LayerDecision` entries with a fresh decision on every hit (`N`: every Nth hit); logs `[layers] cache checks` every 5 s |
| `MUOC_MOBILE_UPDATE_CHECK=1\|stats` | Dev. Mobile clock and step system statistics (counts and times; `Mobile.Update` and its comparison are gone) |
| `MUOC_FUNNEL_CHECK=1` | Dev. Report writes to the class A fields that keep a setter (X/Y/Z and the other caches) and the Mobile's record helpers made outside the `WorldWriter` funnel |
| `MUOC_PREP_CHECK=1`, `MUOC_GPU_ITEM_CHECK=1\|every`, `MUOC_GPU_SKIP_CHECK` | Check the Gpu world prepare shortcuts against the full work |
| `MUOC_W5_CHECK=1`, `MUOC_MOBILE_CACHE_CHECK=1`, `MUOC_MOBILE_INPUT_CHECK=1` | Check the active item list, the mobile frame cache and the pushed inputs |
| `MUOC_UI_CACHE_CHECK=1\|N` | Compare the UI render cache's target with a replay of its recordings every N frames |
| `MUOC_TILE_ORDER_CHECK=1\|every\|N`, `MUOC_RECYCLE_CHECK=1\|reuse` | Check the tile lists (order, links, no item, mobile or effect in a list), the dynamic tile index (entries valid and sorted, the merged walk in key order, every placed object reachable) and map object reuse |
| `MUOC_ANIM_SYNC=1`, `MUOC_ART_SYNC=1`, `MUOC_CHUNK_SYNC=1` | Decode animations, art or map chunks synchronously |
| `MUOC_MOBILE_STRIP_CHECK=1` | Dev. Checker of `mobile_strip_order`: every split (with the switch off too) against the old add; MISMATCH when the near rows would draw later than before or, without a wall rule moving them, outside (0.5, 1); summary every 5 s with the switch state |
| `MUOC_PICK_ORDER_CHECK=1` | Dev. Checker of `pick_drawn_order`: runs the bare-key and drawn-depth pick chains side by side through each walk (with the switch off too) and compares their final picks once per walk; MISMATCH once per (bare, drawn) pair with both keys and drawn depths, CHAIN when the selection is not the switch's chain; summary every 5 s with the switch state, walks, picks, mismatched walks and pairs |
| `MUOC_COT_MESH_OUTSIDE_CHECK=1` | Dev. Checker of `cot_gradient_mesh_outside` |
| `MUOC_VIEW_MARGIN_WHATIF=1` | Dev. With FrameStats on, `view_margin_cull`, `view_margin_walk` and `view_margin_body` count what they would leave out while switched off (FrameStats `vm_margin_*`, `vm_ring_*`, `vm_body_mobiles_skipped`). Leave it unset in timing runs: the counting runs the switch's decision every frame |
| `MUOC_LEGACY_INSTANCED_CHECK=1` | Dev. Checker of `legacy_instanced_sprites`: every call routed to the instance path also builds the old quad, expands the instance and compares the bytes (expected identical); logs at most 20 mismatches (texture size, source and destination rectangles, hue, both vertex sets) and a summary every 5 s with the checked and mismatch counts |
| `MUOC_LEGACY_FLUSH_CHECK=1` | Dev. Checker of `legacy_flush_lazy` and `legacy_small_flush`: at every draw the graphics device must hold the program the draw needs (the selected one for quad, mesh and direct draws, `HueInstanced` for instance draws) and the batcher's current uniforms, the state the switch-off path gives every draw; a small flush must draw with `Hue`. Buffers are not checked: each draw names its own. Logs at most 20 mismatches and a summary every 300 world frames with both switch states, the draws checked and the mismatch count; run it with the switches off too for the baseline |
| `MUOC_WORLD_MAP_TILES_CHECK=1` | Dev. Checker of `world_map_tiles`: also builds the old whole-facet image from the pack and compares every 1:1 tile with it, before the rounding to 16 bits (zoom 0.75 or closer; coarser levels and the detail tiles of `world_map_ground_textures` have no old counterpart, but the 1:1 tiles under the detail tiles are compared). Cells where a static now shows on land that is never drawn, and the cells their height shades, are the intended difference and are counted as `nodraw`; the rest are logged (at most 50) and counted as `mismatches`, expected 0. The first tile of a facet waits a second or more for the old image, which holds about 150 MB. `[worldmap-tiles-check]` summary with the switch state every 5 s when there are new tiles |
| `MUOC_ART_LAYOUT_CHECK=1` | Dev. Checker of `art_layout_cache`: decodes every sprite from the pack too and compares; logs at most 20 mismatches and a summary every 1,000 sprites. The Gpu world reads whole pages, which the builder compares with the pack before a layout is used |
| `MUOC_RENDERER_PROBE_FAIL=device\|world`, `MUOC_RENDERER_LEGACY_DRIVER=OpenGL` | Force the renderer selection fallbacks for testing |
| `MUOC_SIMULATE_DEVICE_LOST=<s>` | Device-loss handler test: the simulated loss enters the survive state (with `gles` in dev builds through the backend, as a real one; a release build keeps running without drawing; a DevBench run or a `-ecsdriver` session, dev builds, exits 0xDEAD) |
| `MUOC_SIMULATE_DEVICE_LOST_VIA=fna3d-d3d11\|fna3d-sdlgpu` | Dev. With `MUOC_SIMULATE_DEVICE_LOST`: the simulated loss arrives through FNA3D's error callback (`FnaErrorHook`) instead of `SDL_GetError`: `fna3d-d3d11` is a survivable D3D11 Map failure, `fna3d-sdlgpu` the SDL_GPU fence-submit failure that saves and exits 0xDEAD |
| `MUOC_DEVICE_LOST_STATUS_MS=<ms>` | Dev. Lost-device `[device-lost]` status line interval (default 30000) |
| `MUOC_POOL_AUDIT=1`, `MUOC_GUMP_BUDGET_CHECK=1`, `MUOC_GUMP_DECODE_BUDGET=1\|0` | Dev. Buffer pool audit, gump decode budget checker and switch override ([buffer-pools.md](buffer-pools.md)) |
| `MUOC_MEM_LOG=<seconds>` | Dev. Log the GC heap every N seconds |
| `MUOC_NET_TRACE=1` | Track per-frame network parse cost |
| `MUOC_FRAMESTATS=1` | Dev. Per-phase frame timings every 5 s (see DevBench) |
| `MUOC_EVENT_LOOP_MACOS=1\|0` | Dev. Override `event_loop_macos` |
| `MUOC_SPAN_READER=1\|0`, `MUOC_SPAN_READER_CHECK=1` | Dev. Override `span_reader`; run both readers and writers on every packet and log differences |
| `MUOC_NET_RING=1\|0`, `MUOC_NET_RING_CHECK=1` | Dev. Override `net_ring`; frame every received slice with the old path too and compare, and shadow the sends |
| `MUOC_MOTION_RATE_CHECK=1` | Dev. Run the display-rate present decision beside the one in force and log the draws only `motion_above_display_rate` made, draws closer than half the display period, and extra draws with the switch off |
| `MUOC_GEOM_LOG=1` | Dev. Log each pass's target, device viewport, projection and camera next to the window, back buffer, DPI scale and composite rects whenever one of them changes (`[geom]` lines) |
| `MUOC_LOOP_STATS=1`, `MUOC_LOOP_STATS_SEC=<s>` | Dev. Log a `[loop]` line (mode, ticks, draws, waits, wake reasons, late waits, process CPU ms/s) every 5 s or `<s>` |

DevBench variables are in the next section.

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

Main plan entries: `name:x y:zoom` (go there and measure), `travel`, `walk`, `say:text`, `vsync:on|off`, `world:gpu|legacy`, `size:WxH`, `shot:name`, `gumps`, `ecsdump:<hex serial>|player|nearest`, `lightframes:N` (log N consecutive frames of the light pass: the offset its lights were placed at and the world's offset; `MUOC_LIGHT_FRAMES=N` does it in every measured scene, `MUOC_LIGHT_FRAMES_READBACK=0` skips the readbacks), `altlights:on|off`, `cot:on|off` (the circle of transparency; `cot:on:full|gradient[:radius]` also sets its type and radius), and `on|off` entries that switch a setting for the rest of the plan. The entries of retired switches (`uicache`, `gpuskip`, `itemcache`, `itemmixed`, `fxserve`, `textskip`, `w5`) are skipped.

Typical run:

```
MUOC_FRAMESTATS=1 MUOC_BENCH_PLAN="vsync:off;world:gpu;spot:1495 1629:1" MUOC_BENCH_SIZE=1920x1080 <muoc> <arguments as above>
```

Go-to and teleport entries need an account with staff access on the shard.

### Session driver: world map commands

`-ecsdriver <file>` plays a script, one command per line, once the client is in game (`EcsSessionDriver`, `MuocDevTools=true` only). These commands photograph and time the world map, with `world_map_tiles` on or off (the switch, or `MUOC_WORLD_MAP_TILES=1|0`). They act on the open map, so run `open worldmap` first.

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

## Perf gate expectations

- Compare a base build and a new build made from the same tip: the base is the commit the change started from, and the new build adds only the change. Never compare builds from different bases.
- Run the variants interleaved (base, new, base, new, ...), at least four runs each, on the same machine under similar load. A difference inside the run-to-run spread is noise.
- For timing series use a NativeAOT build, or the JIT build with `DOTNET_TieredCompilation=0`. A tiered JIT run is for quick checks only.
- Compare CPU phases (`update`, `world_prepare`, `world_draw`, `draw`) and call counts, not only FPS. Report allocations per frame.
- Turn every checker off when measuring.
- For a switch change, run both settings states (off and on). When guarded code changed, run both `MuocDevTools` variants.


## Land surface clipping

`land_surface_clip` is an opt-in geometric land predicate for both world renderers. It changes
land acceptance for effects, items, mobiles and scenery, including objects above their own land
but behind a foreground hill. Object hardware depth, packed keys, comparisons, write policy,
submission order, blend runs, option A ties and shadow bias retain their existing policies.
The new fragment shaders output color only; object depth is still generated by vertices.

The image stores camera-relative q (tile sum along the camera ray) over the rendered land
triangles. A sprite uses its physical tile centre plus horizontal motion, before artistic screen
alignment, chair/mount deformation or strip priority. A mobile's body, equipment and mount share
one anchor. Equality is visible with epsilon 1/256 tile sum (0.021484375 Z units); empty land uses
-32768. Flat/fallback art and animated land use their actual raster coverage. Water items/statics,
roofs, walls and shadows never generate the land image.

One R32F image is allocated only while effective. Legacy attaches conservative four-byte depth
scratch, preserves world color and clears the old land depth at the land/object boundary. GPU
reuses its existing D32 attachment sequentially and shares the R32F image with deferred FNA
lightning, capture fallbacks and auras. The GPU overlay uses the surface's snapped-camera q origin.
Retained target estimates per client: Legacy 15.82 MiB at 1080p / 63.28 MiB at 4K; GPU 7.91 / 31.64
MiB plus lazy anchors (4 bytes per host slot, 4 per world dynamic slot, 8 per GPU anchor slot for
buffer and transfer). All capacities at 131072 add about 2 MiB. Native alignment, in-flight peaks
and pipeline overhead need device measurements. Active Legacy sprites use existing quads instead
of instance/resident runs, increasing upload cost while preserving the off instance ABI.

GEO/depth_model, MSAA >1, non-Color world targets, unavailable R32F and refused feature resources
report an effective-off reason and use the old path. Legacy clipping currently requires FNA3D's
SDL_GPU backend, where native color/depth attachments can be validated; D3D11/OpenGL are refused
before attempting the extra target. The saved preference is retained. Legacy allocation failures cache
the complete reason until the switch is toggled off. Native GPU failures remain latched through
ordinary host frames while the request is unchanged; dimensions, format, depth, samples or preference
changes invalidate the latch. A replacement device has a new renderer. Off binds no surface and uses the original
compiled shader programs. Regenerate the FNA effect with the bundled fxc 9.29.952.3111 and `/O3`;
newer compilers change the original pixel programs. `LegacyShaderIdentityTests` pins the complete
original vertex/pixel blobs, including CTAB, by technique and pass against the pre-feature hashes.
No empty-candidate pass shortcut is enabled. The host reads the preference once at its world
boundary, resolves refusal and carries a shared value-type submission through capture, effects,
preview, world payload, upload and native drawing. Standalone renderers select at their own frame
entry. A later GPU resource refusal uses ordinary submission, and FNA overlay replay follows that
actual outcome. Window swapchain acquisition follows page uploads: a continuing or newly set art hold
submits uploads without presenting, and a hold released by that upload draws in the same frame.
Window land draw resources resolve after acquisition supplies the actual target dimensions.
Disabled frame boundaries skip land preparation and request reconciliation after transition cleanup.
Ordinary host begin/render and window continuations perform no land-state reads or writes, including
through helpers. Enabled refused windows carry a separate frame specialization for acquired-size
request invalidation, then draw through ordinary submission. Legacy mode transitions invalidate all
loaded meshes once; chunk walking, mesh construction and resident eligibility carry the selected type.
`LandWorkSpy` instruments executed test assemblies to count stores, preparation/cleanup calls and
land-field reads after selection across 1,024 ordinary host/window frames, including held frames,
consecutive disabled frames and returns from Legacy. Device boundaries are managed stand-ins.
Inactive sprites and binds call the original methods directly.
Ordinary batcher quad/instance/resident code, Flush and End contain no land hooks. Active
EndLandClip performs teardown outside ordinary End. Active blend pipelines have their own cache.

Active Legacy transient groups record after mesh submission, stamp physical anchors across all
recorded state segments, then use a separate replay entry before the land technique is disabled.
GPU overlays reuse their existing deferred recorder. Failed owned recordings are dropped and
replay restores saved state in finally. Recording retains two vertex/texture queues and two segment
lists: about 400 bytes per peak recorded sprite across both queues, or 9.54 MiB at 25,000 sprites
before capacity rounding. The incremental cost depends on the ordinary batcher's peak capacity;
the queues stay cached on the batcher after disabling the switch. State capture/replay also adds
active CPU work. Gameplay allocation and paired timing acceptance
remain device gates.

Developer checker `MUOC_LAND_CLIP_CHECK=1|every|N` prints `[land-clip-check]` summaries (first frame,
then every 300 frames, every frame, or N frames respectively). Contained Conditional hooks compare
live GPU draw ordinals/counts/uniform ranges, native vertex count and first-vertex/first-instance,
shader/depth/blend policy, storage/sampler arguments
and anchor uploads against the same immutable frame. Exact used table/translucent/run/override
bytes and non-land instances supplement the command reference. Legacy records emitted vertices
before q stamping and compares actual upload slices, textures and independent object policies.
Quad commands must draw the expected source sprites at the upload's ring-buffer destination,
including base vertex, minimum vertex, vertex count, first index, primitive count and type. Native
draws and observations share argument values; guards reject removing a native call or changing
only its arguments. Executable corruption tests drop a texture-run offset, shift an inner draw
base and delete a native draw in isolated assembly copies with managed device substitutes.
Mesh runs are compared with their source ranges. Separate land/surface/object phases require the
completed surface during object draws. GEO is unsupported and skips the key-mode queue invariant.
Explicitly checked inactive Legacy frames keep real instance and resident submissions. A retained
observer uses the existing capture hook to flush checked object boundaries; separate checked upload
and binding entries inspect their actual arguments. A capture that requires quads keeps that policy.
Gumps, weather and selection use checked recordings, with reference state from each emission segment.
Checking may split batches and must remain off during performance acceptance. Checker hooks and
mode tests are absent from ordinary entries; native driver and pixel parity remain device gates.
No extract, animation or RNG replay occurs. Hook mutation tests remove each essential compiled
call site separately, including both recording and object SetLandClip roles. Artifact tests follow
the SPIR-V surface fetch through epsilon comparison to fragment rejection. Counts describe
predicate candidates, not readback counts of discarded fragments. Actual pixels, driver execution,
framebuffer identity and warmed alloc/frame plus GC counts remain consolidated device gates.

Shadow integration interface: with clipping effective, shadows use their caster's physical q,
the same predicate as the body. A foreground hill cuts the shadow, and it cannot darken land
in front of its caster. `LandSurfaceClip.ShadowCasterAnchor` exposes this interim receiver for
shadow-order phase 2b to replace with a footprint receiver. Projection, object tests, submission
order and bias retain their existing policies. `GameScene` owns `_landSurface` and
`_landClipActive` for Legacy; GPU receives `WorldRenderer.LandSurfaceTarget`, guarded by
`Renderer.LandClipActive`, and exposes `Renderer.LandSurfaceCameraQ`. Consume only the completed
image from the current world frame, never a held/failed candidate or an image bound for writing.


### Replay session integration

Developer sessions require `replay_schedule=true` in settings.json and a fully
admitted T1 source/T2 manifest. Reset/Apply/Reach/CaptureInput/Dispose run on the
mutation thread. Reach always reconstructs the prefix; portable seek checkpoint
restoration belongs to T13. Use a fresh arm generation for every Reset.

T6 supplies actual resource preparation and historical draw delegates, retains
the epoch lease for worker publication, and checks RequireScoredFrame after Reach plus its
native target receipt before capture. Resource preparation holds logical time
fixed. Missing readiness is INCOMPLETE, never a successful comparison.
`MUOC_REPLAY_SCHEDULE_CHECK=1` enables scalar schedule cross-checking. Full replay
verification also needs the existing `-p:MuocReplayPoolAudit=true` command above.
T10 source checkpoints use CUOCHK1; renderer pair digests use frozen CUORID4.
Current unsupported source classes and evidence are listed in the T4 report.
