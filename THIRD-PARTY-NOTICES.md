# Third-party notices

This client contains code from the projects below. Each copied file keeps its original header and names its source file and
commit.

## ModernUO

Files adapted or copied from ModernUO (https://github.com/modernuo/ModernUO). ModernUO is GPL-3.0; these files are used
here outside its GPL under agreement from its author, Kamron Batman.

| File here | ModernUO source | Commit |
|---|---|---|
| `src/ClassicUO.IO/Buffers/SpanReader.cs` | `Projects/Server/Buffers/SpanReader.cs` (namespace, partial, client text rules via `SpanText`) | 040425163 |
| `src/ClassicUO.IO/Buffers/SpanWriter.cs` | `Projects/Server/Buffers/SpanWriter.cs` (namespace, partial, `ArrayPool<byte>.Shared`, no interpolated or `Serial` overloads) | 15e506ffc |
| `src/Uo.Buffers/STArrayPool.cs` | `Projects/Server/Buffers/STArrayPool.cs` (adapted: one pool per thread) | 3161a5ba4 |
| `src/Uo.Buffers/PooledRefList.cs` | `Projects/Server/Collections/PooledRefList.cs` | b19149856 |
| `src/Uo.Buffers/PooledRefQueue.cs` | `Projects/Server/Collections/PooledRefQueue.cs` | ebaf10493 |
| `src/Uo.Buffers/ValueStringBuilder.cs` | `Projects/Server/Buffers/ValueStringBuilder.cs` | 61e41df00 |
| `src/Uo.Buffers/CollectionThrowStrings.cs` | `Projects/Server/Collections/CollectionThrowStrings.cs` | e1e1a7c64 |
| `src/ClassicUO.Utility/Cp1252.cs` | `Projects/Server/Text/TextEncoding.cs` (GetStringLatin1's single-allocation decode and safe-mode pre-scan, adapted to Windows-1252 and the client's safe rule; span encoders) | 8e2ddc7ab |

## .NET runtime (MIT)

`STArrayPool.cs` adapts .NET's `TlsOverPerCoreLockedStacksArrayPool`; `PooledRefList.cs`, `PooledRefQueue.cs` and
`ValueStringBuilder.cs` derive from .NET's `List<T>`, `Queue<T>` and `ValueStringBuilder`. Copyright (c) .NET Foundation and
Contributors, MIT License: [licenses/dotnet-MIT-LICENSE](licenses/dotnet-MIT-LICENSE).

## IORingGroup (BSD-3-Clause)

The event-loop waiters in `src/ClassicUO.Client/Loop/` (`LoopWin32.cs`, `LoopLinux.cs`, `LoopMacOS.cs` and their waiters)
and the double-mapped network ring `src/ClassicUO.Client/Network/NetRing.cs` (from `IORingBuffer`) adapt code from
IORingGroup: [licenses/IORingGroup-LICENSE](licenses/IORingGroup-LICENSE).

## FNA (Ms-PL)

`external/FNA` (https://github.com/modernuo/FNA), a fork of https://github.com/FNA-XNA/FNA, 26.10. FNA - Copyright
2009-2024 Ethan Lee and the MonoGame Team, Microsoft Public License: [licenses/FNA-LICENSE](licenses/FNA-LICENSE).
It includes:

- code from the Mono.Xna project, Copyright 2006 The Mono.Xna Team, MIT License:
  [licenses/MonoXna-LICENSE](licenses/MonoXna-LICENSE);
- `LzxDecoder.cs`, derived from libmspack, Copyright 2003-2004 Stuart Caie and 2011 Ali Scissons, dual licensed
  LGPL 2.1 or Ms-PL: [licenses/lzxdecoder-LICENSE](licenses/lzxdecoder-LICENSE);
- the C# bindings under `external/FNA/lib/`, all under the zlib license: SDL2# (Copyright (c) 2013-2024 Ethan Lee),
  Theorafile# (Copyright (c) 2017-2024 Ethan Lee), SDL3-CS (Copyright (c) 2024 Colin Jackson), FAudio's C# wrapper
  (Copyright (c) 2018-2024 Ethan Lee) and dav1dfile (Copyright (c) 2023 Evan Hemsley).

The basic types in `src/Uo.Xna` (points, rectangles, colours, vectors, matrices and their helpers) are copies of the files
at the same paths under `external/FNA/src`. They stay under the Microsoft Public License, with parts from Mono.Xna under the
MIT License: `src/Uo.Xna/LICENSE` and `src/Uo.Xna/monoxna.LICENSE`, the same texts as above.

`src/Uo.Sdl3` compiles the SDL3-CS bindings from `external/FNA/lib/SDL3-CS`; its `SdlNative.cs` holds some of their imports in
altered form. Copyright (c) 2024 Colin Jackson, zlib license: `src/Uo.Sdl3/LICENSE`.

## FNA3D (zlib)

The FNA3D native library, source in `external/FNA/lib/FNA3D` (https://github.com/modernuo/FNA3D). Copyright (c)
2020-2024 Ethan Lee, zlib license: `external/FNA/lib/FNA3D/LICENSE`. Compiled into it:

- MojoShader, Copyright (c) 2008-2025 Ryan C. Gordon, zlib license: `external/FNA/lib/FNA3D/MojoShader/LICENSE.txt`;
- the SPIR-V headers, Copyright (c) 2014-2016 The Khronos Group Inc., under their permissive notice:
  [licenses/SPIRV-Headers-LICENSE](licenses/SPIRV-Headers-LICENSE);
- stb_image and stb_image_write by Sean Barrett, public domain or MIT License;
- miniz by Rich Geldreich, public domain (unlicense).

## SPIRV-Cross (Apache-2.0), build tool only

SPIRV-Cross (https://github.com/KhronosGroup/SPIRV-Cross, `vulkan-sdk-1.4.370.0`) turns our own shader source into the
committed GLSL ES text of `src/ClassicUO.Graphics.Gles` and Metal text of `src/ClassicUO.Graphics.SdlGpu` and `src/Uo.Render`. The Metal text
contains small helper functions that SPIRV-Cross writes into its output. No other part of it is in this repository or in a build of the client.

## DirectX Shader Compiler (University of Illinois/NCSA), build tool only

DXC (https://github.com/microsoft/DirectXShaderCompiler, v1.9.2609) compiles our own shader source; no part of it is in this
repository or in a build of the client.

## FAudio (zlib)

The FAudio native library, source in `external/FNA/lib/FAudio`. Copyright (c) 2011-2024 Ethan Lee, Luigi Auriemma, and
the MonoGame Team, zlib license: `external/FNA/lib/FAudio/LICENSE`. Compiled into it:

- stb and stb_vorbis by Sean Barrett, public domain or MIT License;
- the QOA decoder, Copyright (c) 2024 Ethan Lee (zlib license), from the original by Dominic Szablewski, Copyright (c)
  2024, MIT License: [licenses/QOA-LICENSE](licenses/QOA-LICENSE).

## SDL (zlib)

The SDL3 native library, source in `external/SDL` (https://github.com/modernuo/SDL). Copyright (C) 1997-2026 Sam
Lantinga, zlib license: `external/SDL/LICENSE.txt`. The Windows library is built from that source; the Linux and macOS
libraries are prebuilt SDL 3.4.19. It includes:

- HIDAPI, Copyright (c) 2010 Alan Ott, Signal 11 Software, used under its BSD-style license:
  [licenses/SDL-hidapi-LICENSE](licenses/SDL-hidapi-LICENSE);
- yuv2rgb, Copyright (c) 2016 Adrien Descamps, BSD-3-Clause:
  [licenses/SDL-yuv2rgb-LICENSE](licenses/SDL-yuv2rgb-LICENSE);
- math routines in `external/SDL/src/libm`, Copyright (C) 1993 by Sun Microsystems, Inc. All rights reserved.
  Developed at SunPro, a Sun Microsystems, Inc. business. Permission to use, copy, modify, and distribute this software
  is freely granted, provided that this notice is preserved.
- in the Linux library, keysym conversion (`imKStoUCS`), the EDID parser, the XSETTINGS client and the XDG user
  directory lookup, under MIT-style licenses:
  [licenses/SDL-bundled-code-LICENSE](licenses/SDL-bundled-code-LICENSE);
- in the Linux library, code generated from the Wayland protocol descriptions:
  [licenses/SDL-wayland-protocols-LICENSE](licenses/SDL-wayland-protocols-LICENSE).

## .NET runtime libraries and NativeAOT runtime (MIT)

A published client has the .NET runtime compiled into it: `Microsoft.NETCore.App.Runtime.NativeAOT.<rid>` 11.0.1
(https://github.com/dotnet/dotnet, commit d203efbcc95e). Copyright (c) .NET Foundation and Contributors, MIT License:
[licenses/dotnet-MIT-LICENSE](licenses/dotnet-MIT-LICENSE). The notices for the code the runtime itself includes:
[licenses/dotnet-runtime-THIRD-PARTY-NOTICES](licenses/dotnet-runtime-THIRD-PARTY-NOTICES).

## CommunityToolkit.HighPerformance (MIT)

NuGet package `CommunityToolkit.HighPerformance` 8.4.0 (https://github.com/CommunityToolkit/dotnet, commit 638b41dad30d),
used by BCnEncoder.Net. Copyright (c) .NET Foundation and Contributors, MIT License:
[licenses/CommunityToolkit-LICENSE](licenses/CommunityToolkit-LICENSE), with the toolkit's own notices in
[licenses/CommunityToolkit-ThirdPartyNotices](licenses/CommunityToolkit-ThirdPartyNotices).

## BCnEncoder.Net (MIT OR Unlicense)

NuGet package `BCnEncoder.Net` 2.3.0 by Nominom (https://github.com/Nominom/BCnEncoder.NET, commit 74eda8a33075), used here
under the Unlicense, which asks for no notice. The package declares no copyright line.

## ZeroLog (MIT)

NuGet package `ZeroLog` 2.6.1 (https://github.com/Abc-Arbitrage/ZeroLog, commit fae263a0680f), the client's logging
library. Copyright (c) 2019 ABC arbitrage, MIT License: [licenses/ZeroLog-LICENSE](licenses/ZeroLog-LICENSE).
