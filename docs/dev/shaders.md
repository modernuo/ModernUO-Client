# Shaders

All shaders are compiled ahead of time and committed. A normal build or NativeAOT publish needs no shader compiler. You need the tools below only when you change a shader.

| Source | Used by | Compiled to |
|---|---|---|
| `src/Uo.Render/Shaders/*.hlsl` | GPU renderer | DXIL, SPIR-V, MSL |
| `src/MUOC.Graphics/Shaders/HueSprite.hlsl` | Our OpenGL ES and SDL_GPU backends | GLSL ES; SPIR-V, DXIL, DXBC, MSL |
| `src/MUOC.Renderer/shaders/IsometricWorld.fx` | FNA | `.fxc` |

## GPU renderer

The GPU renderer's shaders are compiled ahead of time and committed: `src/Uo.Render/Shaders/compiled/` holds DXIL (D3D12), SPIR-V (Vulkan) and MSL (Metal, as text) for each shader variant, and `Uo.Render` embeds them. They need no Windows SDK in a normal build. On FNA3D's device the client's GPU renderer always runs on Vulkan and needs the SPIR-V files. On our own device (`graphics_backend` `sdlgpu` or `auto`) it runs on Vulkan, on Direct3D 12, which takes the DXIL files, or on Metal, which takes the MSL files (written for it, never run). A build without them runs `auto` on the Compatibility renderer and logs why; `gpu` exits with an error.

You need DXC only when you change a shader source (`src/Uo.Render/Shaders/*.hlsl`) or the variant list (`ShaderVariant` items in `Uo.Render.csproj`). Three tools are used:

- DXIL: the `dxc.exe` of the Windows SDK 10.0.26100.0 (`C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\dxc.exe`). Override with `-p:Dxc=<path>`.
- SPIR-V: the official DXC release v1.9.2609 from https://github.com/microsoft/DirectXShaderCompiler/releases (the SDK's dxc has no SPIR-V backend). Unpack it anywhere and pass its path with `-p:DxcSpirv=<path>`.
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

### Layouts to keep in step

`FrameUniforms` and the frame buffer in HLSL share a layout of 160 bytes. In the last word, `WorldModes`, bit 0 is the order of rainbow and field effects, bit 1 the gradient circle of transparency, and bit 2 that the circle also fades the floor the player stands on. Compile the shaders again after changing it. The variants for `gpu_tie_order_explicit` (`sprite_vstie`, `sprite_pstieopaque`, `sprite_pstiealpha`) have a second vertex uniform and leave the others unchanged ([gpu-tie-order.md](gpu-tie-order.md)). The game view is limited to between 640x480 and 7680x4320.

## FNA effect

The Compatibility renderer's `src/MUOC.Renderer/shaders/IsometricWorld.fxc` is a separate FNA effect. Regenerate it only with the repo-local `src/MUOC.Renderer/shaders/fxc.exe` (9.29.952.3111), using `/T fx_2_0 /O3 /Fo` as in `compile_shaders.bat`; the Windows Kits `fxc` and the default optimization produce different bytes even for the unchanged shader.

## OpenGL ES shaders

`MUOC.Graphics.Gles` embeds GLSL ES 3.00 text, committed in `src/MUOC.Graphics.Gles/Shaders/compiled/`: two vertex shaders and one pixel shader, made from `src/MUOC.Graphics/Shaders/HueSprite.hlsl`, which it shares with the SDL_GPU backend below. That source is a port of the techniques of `IsometricWorld.fx` except `HueGeoTechnique` (OpenGL ES has `HueTechnique` and `HueInstancedTechnique` only). FNA keeps drawing with the `.fx` file, so a change to those is made in both, and both backends' shaders are regenerated. `IsometricWorld.fx.sha256` beside the source holds the hash of the `.fx` file the port was last compared with; `GlesShaderTests` fails when that file changes, and its message says what to do. A normal build or NativeAOT publish needs neither compiler.

After a change to `HueSprite.hlsl` or to the generator in `MUOC.Graphics.Gles.csproj` you need the official DXC and the SPIRV-Cross named above. Both are taken from `PATH` (`dxc`, `spirv-cross`) unless given. The Windows SDK's `dxc` has no SPIR-V backend, so on Windows pass the path:

```
dotnet build <repo>/src/MUOC.Graphics.Gles -c Release -p:CompileGlesShaders=true -p:DxcSpirv=<dxc> -p:SpirvCross=<spirv-cross>
```

The one change made to SPIRV-Cross's text is the pixel shader's default float precision, `mediump` to `highp`; line ends are LF, which `.gitattributes` keeps. Each `<name>.glsl.sha256` holds the hash of the source and of the file, both without CR. Commit them with the source change. `GlesShaderTests` fails when either no longer matches, and when the text no longer fits `GfxUniforms` or the vertex layouts.

## SDL_GPU sprite shaders

`MUOC.Graphics.SdlGpu` embeds the four programs `Hue`, `HueInstanced`, `LandClip` and `LandSurface`, made from the same `HueSprite.hlsl` with `SDL_GPU` defined and committed in `src/MUOC.Graphics.SdlGpu/Shaders/compiled/`: SPIR-V (Vulkan), DXIL (Direct3D 12), DXBC (Direct3D 12 chips without shader model 6) and MSL (Metal). A normal build needs no compiler.

To regenerate you need DXC and SPIRV-Cross as above, and the `fxc.exe` of the Windows SDK 10.0.26100.0 (`bin/10.0.26100.0/x64`), so it works on Windows only. Do not use the old `fxc.exe` in `src/MUOC.Renderer/shaders`: it has no shader model 5.1. All three are taken from `PATH` unless given:

```
dotnet build <repo>/src/MUOC.Graphics.SdlGpu -c Release -p:CompileSdlGpuShaders=true -p:DxcSpirv=<dxc> -p:SpirvCross=<spirv-cross> -p:Fxc=<fxc>
```

The same tools give the same bytes whatever the folder or the line ends of the source. Each `<name>.sha256` holds the hash of the source without CR and those of the four files. `SdlGpuShaderTests` fails when one no longer matches, and when the bindings are not the ones `SDL_CreateGPUShader` documents.
