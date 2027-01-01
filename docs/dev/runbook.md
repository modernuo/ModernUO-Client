# Runbook: build, convert, run, test

This runbook covers building the ModernUO client, converting a UO install into an asset pack, running the client against a pack and a local ModernUO server and running the tests. Paths use `<repo>` (the checkout), `<uo-install>` (a UO client folder) and `<pack>` (a converted pack folder).

Everything else has its own page: see the [index](README.md). Settings are in [settings.md](settings.md), checkers and DevBench in [developer-tools.md](developer-tools.md).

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
- The checkers (`MUOC_*_CHECK`) and the overrides of settings.
- `MemLog` (`MUOC_MEM_LOG`).

Code that exists only for developers is guarded by `#if MUOC_DEVTOOLS`; the guard is its only marker.

A client without dev tools:

```
dotnet build <repo>/src/MUOC.Client/MUOC.Client.csproj -c Release -p:MuocDevTools=false
```

In that build the DevBench, those checkers and the environment overrides do nothing. The settings switches still work. Build and test both variants for any change that touches guarded code.

The variant without dev tools builds into its own folders: `bin/Release-nodev` (or `bin/Debug-nodev`) for the client, `bin/nodev` and `obj/nodev` inside each project. The two variants never share an assembly. At startup the client compares its own setting with that of the `Uo.Render.dll` it loaded and stops with a "Mixed build" error if they differ.

### Shader toolchain

Needed only to change a shader: [shaders.md](shaders.md).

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
- Damaged client files: a broken entry (it points past the end of its file, or its rows, runs or size make no sense) is left out, and the run ends with a list by file and id and the line `CONVERTED, WITHOUT THE DAMAGED PARTS LISTED ABOVE` instead of `OK`; the exit code stays 0. More than ten entries of one file: the whole list is `damaged-files.txt` in the debug folder. A file that is empty or cannot be read at all stops the run with exit code 1 and its name. Wrong pixels inside a well-formed entry cannot be detected.
- A `manifest.json` that is damaged or cut off is refused with exit code 1, by every command that reads one, and nothing is changed.

Other arguments (the full list is the usage line the converter prints on an unknown argument, in `tools/Uo.Converter/CommandLine.cs`; the signing options are in [signed-packs.md](signed-packs.md)):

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
2. A `pack` folder in the current directory (the folder the client is started from) that holds a `manifest.json`.
3. A `pack` folder in the UO directory that holds a `manifest.json`.

It stops with an error if `manifest.json` is missing (the message says whether the folder was set or is the default, and names the settings file) or the pack format is newer than the client supports.

The client needs no UO directory. It takes the client version from `clientversion` if that is valid (sanitized), else from the pack manifest's `sourceClientVersion`, and sends that text to the server; the resolved version is not written back to `settings.json`. `ultimaonlinedirectory` is optional: when it is set and exists, it is the folder for the remaining loose reads (`Clilocs.txt`, `Sounds/<id>.wav`); otherwise the current directory is. Gumps, fonts, cliloc and speech come only from the pack: there is no MUL/UOP fallback, and a pack without `gumps/gumps.bin` or one of the `text/` files is refused. Skills, skill groups, world map images, the string dictionary and the hand-edited text/def files come from the pack (pack-format.md). A pack converted before revision 1.2 has no `skills.bin` and is refused: convert again.

Settings come from `settings.json` in the current directory, or from the file named by `-settings <file>`. Command-line arguments start with `-` or `--`, take one value (flags such as `-skiploginscreen` take none) and override the file. `-name value` and `-name=value` are the same. An unknown argument is ignored with a warning in the log. All keys and their arguments are in [settings.md](settings.md). These arguments have no key: `-skiploginscreen`, `-nomessagebox` and `-packetlog`.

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
- **Memory** is per process: plan on roughly 0.7-0.9 GB working set per Legacy client and about 0.25 GB more with the GPU renderer. `DOTNET_GCHeapHardLimit` applies to each process separately.

## Tests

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
| `Ecs/WorldWriterTests`, `Ecs/WorldWriterMobileTests*` | The `WorldWriter` operations and their records |
| `Ecs/WorldState*Tests` | Readers of the records and their checkers (contents, equipment) |
| `Ecs/LayerRules*Tests` | The equipment layering rules |
| `Ecs/MobileClockTests`, `Ecs/MobileFrameCacheTests` | The mobile update clock and the frame cache |
| `Assets/PackOutputTests`, `Assets/PackLoadingTests` | Pack writing (never in place) and loading |
| `RendererSelectionTests` | World renderer selection |
| `Uo.Converter.Tests`: `BodyChoicesTests`, `LegacyImportTests` | `bodies.json` resolution and legacy install import |

Tests that guard the world state (the write-site budget, the stress build, the parity files) are explained in [world-state.md](world-state.md#checks-and-tests).

### The replay tests

The replay tests that watch static state and rented arrays (`StaticStateTripwire` among them) need a build of their own. An ordinary test run skips seven audit tests with the reason `Replay pool gate requires -p:MuocReplayPoolAudit=true`. Run the complete replay gate explicitly:

```
dotnet test tests/MUOC.UnitTests -c Release -p:MuocDevTools=true -p:MuocReplayPoolAudit=true --filter FullyQualifiedName~Replay
```

The audit flag only enables shared-pool instrumentation with developer tools; ordinary client builds retain their pool paths.
