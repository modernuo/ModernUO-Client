# macOS: build, run and test on Apple silicon

This guide takes a Mac from a fresh clone to a tested client. It is written so that a person, or Claude Code running on the Mac, can follow it from top to bottom. Everything it needs is in this repository, except two things that you supply: an asset pack and a server address.

## What works

| | |
|---|---|
| Hardware | Apple silicon (arm64), native, no Rosetta. Intel Macs are not a target |
| World renderer | Compatibility, on FNA3D's SDL_GPU driver, which uses Metal. If Metal can't be used, FNA3D falls back to OpenGL |
| GPU world renderer | Not on FNA3D: `world_renderer: auto` picks Compatibility, and `gpu` stops with an error that says so. On our own graphics it can run: see [below](#our-own-graphics-on-metal) |
| Vulkan, MoltenVK | Not used. The files are copied next to the client, but nothing loads them |

## You supply

1. **An asset pack**: a folder of about 1.1 GB with a `manifest.json` at its top, made by `Uo.Converter` (see [the runbook](runbook.md)). Packs do not depend on the operating system, so copy one from another machine whole. Do not commit it or upload it anywhere.
2. **A server**: the address and port of a ModernUO server the Mac can reach, and an account on it.

This guide writes `<repo>` for the checkout, `<pack>` for the pack folder, and `<address>` and `<port>` for the server.

## Prerequisites

| Tool | Get it with |
|---|---|
| Apple's command line tools | `xcode-select --install` |
| .NET 11 SDK, **Arm64** | The macOS Arm64 installer from <https://dotnet.microsoft.com/download>. `global.json` pins the version |
| CMake 3.16 or later | With [Homebrew](https://brew.sh): `brew install cmake`. Without it: the macOS installer from <https://cmake.org/download/>, then `export PATH="/Applications/CMake.app/Contents/bin:$PATH"` in the terminal (or in `~/.zprofile`) |

The NativeAOT publish needs several GB of memory. On an 8 GB Mac, close other programs first.

```
git clone --recursive -b macos-support https://github.com/modernuo/ModernUO-Client.git <repo>
```

In an existing checkout: `git submodule update --init --recursive`.

## Build

```
cd <repo>
bash tools/macos/build.sh
```

This checks the tools, builds the MP3 decoder, builds the client with and without dev tools, publishes the NativeAOT client, checks the result and runs both test projects. It stops at the first failure and says what is wrong. Run one step at a time with `bash tools/macos/build.sh <step>`; the steps are `check`, `shaders`, `natives`, `build`, `publish`, `verify` and `test`.

`shaders` compiles every committed Metal shader, as a check. It needs Xcode, not only the command line tools (Xcode 26: also `xcodebuild -downloadComponent MetalToolchain`); without it the whole run leaves the step out and says so.

The tests run last, so when they fail the client is already published and checked. The script still exits with an error: record the failures, then go on with [Run](#run). To build only the client, without the tests: `bash tools/macos/build.sh check natives publish verify`.

| Output | What it is |
|---|---|
| `bin/publish-osx-arm64/muoc` | The NativeAOT client, without dev tools. **Test this one** |
| `bin/Release/net11.0/muoc` | The JIT build with dev tools, for diagnosis. It needs the .NET runtime |
| `external/osx/libmuoc_mp3.dylib`, `external/osx-static/libmuoc_mp3.a` | The MP3 decoder. Do not commit them |

Publishing again renames the previous publish folder to `bin/publish-osx-arm64.<time>`. Copy your `settings.json` and `Data` folder from there, and delete old folders yourself.

### Or: download a build from GitHub Actions

The workflow `macOS` (`.github/workflows/macos.yml`) runs the same steps on an Apple silicon runner. It starts on a push to `macos-support`, or by hand: **Actions > macOS > Run workflow**, choose the branch. GitHub shows it in the list once it has run once or is on the default branch. From a terminal:

```
gh workflow run macos.yml --ref macos-support
gh run list --workflow macos.yml
gh run download <run-id> -n muoc-osx-arm64
```

The artifact is kept for 7 days. It holds one file, `muoc-osx-arm64.tar.gz`; a tar, because an artifact by itself loses the executable bit.

```
tar -xzf muoc-osx-arm64.tar.gz
cd publish-osx-arm64
xattr -dr com.apple.quarantine .
```

- **Quarantine**: macOS marks files that a browser downloaded and refuses to run them, because the build is not notarised. The `xattr` line removes the mark. Only do this for a build whose run you know.
- **Executable bit**: if `./muoc` reports "permission denied", run `chmod +x muoc`.
- **Signature**: Apple silicon kills a program without a valid signature ("Killed: 9"). The build signs ad hoc. Check with `codesign --verify -a arm64 --verbose muoc` (`-a arm64` because the unused Intel half of a universal `.dylib` is not signed); repair with `codesign --force -s - muoc` (the same for a `.dylib`).

## Run

Start the client from its own folder in a terminal. It reads `settings.json`, and writes `Data` and `Logs`, in the **current directory**, not next to the program, so do not double-click it in Finder.

```
cd <repo>/bin/publish-osx-arm64
./muoc -pack <pack> -ip <address> -port <port> 2>&1 | tee client.log
```

The first start writes `settings.json`. To avoid the arguments, set the same values there while the client is closed: `"pack"`, `"ip"`, `"port"`.

Type the account name and password in the login screen. Do not put a password on the command line or in a log. A password saved on another computer does not work here: it is encrypted with the computer's name.

Near the start, the log must have these lines:

```
process: Arm64, OS ... (Arm64), .NET 11...
[renderer] auto: Legacy (the Gpu world renderer does not support Metal yet; SDL_GPU metal, Apple M1)
```

`Legacy` is the log's name for the Compatibility renderer. `FNA3D OpenGL` in the second line means that Metal was refused: record it as a failure, with the lines above it.

## Our own graphics on Metal

`graphics_backend` `"sdlgpu"` or `"auto"` with `"own_window": true` draws without FNA3D, on Metal only. It has never run on a Mac. `world_renderer` `"compatibility"` and `"gpu"` both work with it; `"auto"` picks Compatibility for now. The log then has these lines:

```
graphics backend: SDL_GPU metal, Apple M1
[renderer] gpu: Gpu (SDL_GPU metal, Apple M1)
```

`graphics_backend sdlgpu refused: Metal: ...; starting on FNA` means that Metal was refused, with the reason. A shader that Metal does not compile is named by SDL only in the terminal, not in `Logs`: keep the terminal's text.

## Checklist

Do these in order, in the published client, and note pass or fail for each, with one line on what you saw. Items marked (person) need someone who can see, hear or touch the Mac.

1. The log has both lines above, and Activity Monitor shows `muoc` with Kind "Apple", not "Intel".
2. Login screen: art and text are correct, and typing works. (person)
3. Log in, choose a character, enter the world. The world draws: land, statics, mobiles, hues, lights at night. (person)
4. Walk and run with the mouse, including across hills and into a building. Nothing flickers or draws in the wrong order. (person)
5. Gumps: open the paperdoll, backpack, status, options, a spellbook and the world map. Drag them. (person)
6. Text: speech, journal, item names, and a long line of text. (person)
7. Sound effects and music. (person)
8. Clipboard: Cmd+C, Cmd+V, Cmd+X and Cmd+A in a text box, and the same with Ctrl. Cmd counts as Ctrl everywhere in the client, also in macros. (person)
9. Mouse: left and right click, wheel, and a two-finger click on the trackpad. (person)
10. Resize the window, and maximise it. The picture fills the window, and clicks land where the pointer is. (person)
11. Retina: repeat 5 and 10 after starting with `-highdpi`. Without it the window is scaled up and looks soft; with it, it is sharp. (person)
12. Fullscreen with the green button, change Spaces, come back; Cmd+Tab away and back. No key stays held. (person)
13. Sleep the Mac for a minute and wake it. The picture returns; a dropped connection is reported, not a crash. (person)
14. Move a gump, then quit with Cmd+Q. Start again: the gump is where you left it. (person)
15. Play for 30 minutes. No crash. Every 5 minutes, record the memory: `footprint -p muoc | head -5`, or the Memory column in Activity Monitor. It must level off, not keep growing.
16. Forced GPU, with `graphics_backend` `"fna"`: `./muoc -worldrenderer gpu ...` stops with an error that names Metal. It must not hang.
17. Optional: set `"event_loop_macos": true` in `settings.json` and repeat 3, 4 and 12. The log line `main loop:` names the loop in use. Set it back to `false` afterwards.

## Record

Copy this block into the report and fill it in. Leave out account names, passwords and server addresses.

```
uname -m:
Mac model and memory:
macOS version (sw_vers -productVersion):
.NET SDK (dotnet --version) and macOS SDK (xcrun --show-sdk-version):
commit (git rev-parse --short HEAD), and built here or downloaded:
log line "process:":
log line "[renderer]":
log line "main loop:":
MUOC.UnitTests: failed / passed / skipped:
Uo.Converter.Tests: failed / passed / skipped:
checklist 1-17: pass, fail or not done, each with a note:
memory at 0, 5, 10, 15, 20, 25, 30 minutes:
```

Tests that need another operating system, a UO install or a pack are reported as skipped, with the reason. A skip is not a failure.

## When something fails

Report the failing step, the exact command, the last 50 lines of its output, and the block above. Add the newest `Logs/*_client.log` and, after a crash, `Logs/*crash.txt` from the client's folder and the newest `muoc-*.ips` from `~/Library/Logs/DiagnosticReports`. For a wrong picture add a screenshot and say what is wrong in it.

| Symptom | Likely cause |
|---|---|
| `error CUOMP3` | The MP3 decoder is not built: `bash tools/macos/build.sh natives` |
| Tests fail at the end of the build | The client is already in `bin/publish-osx-arm64`: record the failures and test it |
| `Killed: 9` at once | A missing or stale signature: see **Signature** above |
| `DllNotFoundException` for `FNA3D`, `SDL3` or `FAudio` | The `.dylib` files are not next to `muoc`. If they are there, run with `DYLD_PRINT_LIBRARIES=1` and record what was loaded |
| `Library not loaded: @rpath/libSDL3.0.dylib` | Record it. To go on, start with `DYLD_LIBRARY_PATH="$PWD" ./muoc ...` |
| Black window, or an error about a shader | A shader that Metal refused. Record the log, then try `FNA3D_FORCE_DRIVER=OpenGL ./muoc ...` and say whether that draws |
| "Incomplete asset pack" or no manifest | The pack is not whole, or `-pack` names the wrong folder: it is the one that holds `manifest.json` |
| Can't connect | Check with `nc -vz <address> <port>`. macOS asks once whether the terminal may reach the local network: System Settings > Privacy & Security > Local Network |

Do not change code to get past a failure before you have recorded it.
