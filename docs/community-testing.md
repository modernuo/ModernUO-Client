# Build, configure and test the client on your hardware

The client is getting its own window, sound and graphics code in place of the FNA library. It has been tested on one Windows PC with an NVIDIA card. We need results from other hardware, most of all **AMD and Intel graphics on Windows**, **Linux with a real screen**, **Macs with Apple silicon** and **laptops with two graphics chips**.

This page takes you from a download of the source to a useful report. The single switches are explained in [public-testing.md](public-testing.md); the developer reference is [dev/runbook.md](dev/runbook.md).

## What you need

| | |
|---|---|
| Computer | Windows or Linux on a 64-bit Intel or AMD processor, or a Mac with Apple silicon. The Windows program built below needs a processor with AVX2 (most since about 2013 to 2015). 32-bit systems and Intel Macs are not supported |
| .NET SDK | Version 11, from <https://dotnet.microsoft.com/download> |
| Git | On Windows, Git for Windows (<https://git-scm.com/download/win>) also brings Git Bash |
| Ultima Online files | Your own legal copy of the classic client, version 4.0.11c or later. You convert it once into an asset pack of about 1 GB. **Do not share the pack or the game files** |
| A shard | Address and port of a server where custom clients are allowed, and an account. Official servers forbid custom clients |

## 1. Get the source

```
git clone --recursive -b poc/modern-client-clean https://github.com/modernuo/ModernUO-Client.git
cd ModernUO-Client
```

To update later: `git pull`, then `git submodule update --init --recursive`, then build again.

## 2. Build

All commands are run in the `ModernUO-Client` folder.

### Windows

You also need the Visual Studio C++ tools: install Visual Studio, or only its Build Tools, with the workload **Desktop development with C++**.

```
dotnet publish src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -r win-x64 -p:CuoDevTools=false -o client
```

The program is `client\cuo.exe`.

Without the C++ tools you can build a version that needs the .NET SDK or runtime to run and is less smooth in its first minutes. It is good for looking at pictures, not for reports about speed:

```
dotnet build src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -p:CuoDevTools=false
```

The program is then in a folder below `bin/Release-nodev`.

### Linux

The names are for Ubuntu and Debian; other distributions have the same tools under similar names.

```
sudo apt-get install -y git cmake build-essential clang zlib1g-dev
bash src/native/cuo_mp3/build-linux.sh
dotnet publish src/ClassicUO.Client/ClassicUO.Client.csproj -c Release -r linux-x64 -p:CuoDevTools=false -o client
```

The program is `client/cuo`. Hardly anybody has run it on Linux yet, so a report that it does not start is useful too.

### macOS (Apple silicon)

Follow [dev/macos.md](dev/macos.md). It has a build script and a checklist of its own.

## 3. Convert your game files into a pack

```
dotnet run -c Release --project tools/Uo.Converter -- --uo "<your UO folder>" --out "<new pack folder>"
```

Use a new, empty folder for `--out`. It takes a few minutes and needs about 4 GB of free memory. The last step checks the pack; the end of the output tells you whether it passed. A pack works on every system, so you can copy it to your other computers. If the converter cannot read the version of your client, add for example `--client-version 7.0.103.0`.

## 4. Configure

Start the client once. It shows the message `No asset pack at ...` and ends, because no pack is set yet. That is expected: it has now written `settings.json` in its folder. On Linux and macOS start it from a terminal in its own folder. **Always close the client before you edit the file**, and keep a copy.

First set these keys. In paths, write `/` or `\\`, not a single `\`:

```json
"ip": "<shard address>",
"port": 2593,
"pack": "<pack folder>",
"performance_log": true
```

`performance_log` writes frame times, memory use and your changed settings to the log once a minute. It is off by default, sends nothing anywhere and is there for this kind of test.

Then choose the settings for your hardware. Change only these keys and leave the others as they are.

### First run for everyone: the old way

```json
"own_window": false,
"sdl_audio": false,
"graphics_backend": "fna",
"force_driver": 0,
"world_renderer": "auto"
```

Play for five minutes. This is what the other runs are compared with. If something is already wrong here, say so in the report.

### Which runs to do

There are two world renderers, **GPU** and **Compatibility**. Please test both if your computer can.

| Your hardware | Runs, in this order |
|---|---|
| Windows, AMD or NVIDIA card | A, B, C, D |
| Windows, Intel graphics | C, D, A, B |
| Laptop with two graphics chips | A and C, once on each chip (see below) |
| Linux, any card | A, C, D |
| Mac with Apple silicon | M1, M2 |
| Virtual machine, or no graphics driver | E |

All runs need `"own_window": true` and `"sdl_audio": true`. Then:

| Run | `world_renderer` | `graphics_backend` | `force_driver` | The log must say |
|---|---|---|---|---|
| A: GPU, Vulkan | `"gpu"` | `"sdlgpu"` | `2` | `graphics backend: SDL_GPU vulkan, <your card>` |
| B: Compatibility, Direct3D 12 | `"compatibility"` | `"sdlgpu"` | `0` | `graphics backend: SDL_GPU direct3d12, <your card>` |
| C: Compatibility, OpenGL ES | `"compatibility"` | `"gles"` | `0` | `graphics backend: OpenGL ES ...` |
| D: Compatibility, Vulkan | `"compatibility"` | `"sdlgpu"` | `2` | `graphics backend: SDL_GPU vulkan, <your card>` |
| E: whatever starts | `"auto"` | `"auto"` | `0` | any `graphics backend:` line |
| M1: Compatibility, Metal | `"compatibility"` | `"sdlgpu"` | `0` | `graphics backend: SDL_GPU metal, <your chip>` |
| M2: GPU, Metal | `"gpu"` | `"sdlgpu"` | `0` | `graphics backend: SDL_GPU metal, <your chip>` |

For example, run A:

```json
"own_window": true,
"sdl_audio": true,
"graphics_backend": "sdlgpu",
"force_driver": 2,
"world_renderer": "gpu"
```

If the log says `refused` and `starting on FNA`, your graphics driver did not accept the run. That is a result: send the log and go on with the next run.

### Laptops with two graphics chips

On Windows: **Settings > System > Display > Graphics**, add `cuo.exe`, **Options**, then **Power saving** for one round and **High performance** for the other. The `graphics backend:` line in the log names the chip that was used. If it does not change, tell us that. On Linux, say which chip the log names and how you chose it.

## 5. Play

Ten minutes for each run. Try to do the same things each time:

1. Log in, walk and run through a busy town, zoom in and out.
2. Visit a place with many players or creatures.
3. Go into a house or a dungeon. Look at a lit town at night.
4. Open your paperdoll, backpack, the world map and a crafting or vendor menu. Type in chat.
5. Resize the window, maximize it, go to borderless and back, Alt+Tab away for a minute, move it to a second monitor if you have one.
6. Listen: footsteps, spells, music, the volume sliders.
7. Close the client with the X and start it again. The window should come back at the same size and place.

Look for missing or wrongly coloured pictures, flicker while you walk, black areas, a cursor that lags, stutter, sound that crackles or stops, and anything that differs from the first run.

If the picture freezes while the title says `Graphics device lost`, the graphics driver was reset. Please send that log even if you test nothing else.

## 6. Report

Open an issue at <https://github.com/modernuo/ModernUO-Client/issues>, or post where your shard collects reports:

```
Computer: <processor, memory, graphics card, laptop or desktop>
System: <Windows version / Linux distribution, desktop, X11 or Wayland / macOS version>
Graphics driver version:
Monitors: <resolution, refresh rate and scaling of each; G-Sync or FreeSync on?>
Source version: <output of: git rev-parse --short HEAD>

First run (FNA): <fine / what was wrong>
Run A: <fine / refused / what was wrong, and whether it felt faster, the same or slower>
Run B:
Run C:
Run D:
Place of each problem: <facet and coordinates, zoom>
```

Attach for each run:

- The newest `..._client.log` from the `Logs` folder in the client's folder, and `..._crash.txt` if there is one.
- A screenshot of each problem, and the same place in the first run.

**Look through the log before you post it in public.** It never holds your password, but it can name your shard, account and characters, and folders on your computer. Never post `settings.json`.

### What the log tells us

| Line | Meaning |
|---|---|
| `window host: own`, `sound output: SDL`, `graphics backend: ...` | Which parts were really used |
| `[display]`, `[render-info]` | Monitor, graphics card, sizes, refresh rate and vsync |
| `[perf] settings that are not the defaults` | Your switches. No names, addresses or folders |
| `[perf] 60 s, ...` | One minute of play. `work` is the time the client needed for a frame and `present` the time it waited for the driver or the monitor. `p99 8.00` means that 99 of 100 frames took 8 ms or less |
| `[perf] slow frame` | A frame of 100 ms or more, a hitch you can see. Logging in causes some |

## Back to normal

Close the client and set `"own_window": false`, `"sdl_audio": false`, `"graphics_backend": "fna"`, `"force_driver": 0`, `"world_renderer": "auto"` and `"performance_log": false`.
