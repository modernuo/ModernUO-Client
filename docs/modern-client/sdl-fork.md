# SDL3 fork (github.com/modernuo/SDL)

The client ships an SDL3.dll built from our fork of SDL, not an upstream release binary. Written 2026-10-25 by the Tier 0 page-fault agent; the owner approved the fork the same day.

## Why we fork

- **The fault:** with SDL 3.4's Vulkan allocator, Uo.Render's 256 MiB art page atlas shares a 320 MiB memory allocation with FNA's render targets. The render targets' churn fragments that allocation. SDL then defragments it, copying the whole atlas inside FNA's swapchain submit.
- **What it caused:** every NVIDIA `Error_DMA_PageFault` we attributed to our client followed such a copy. That came to about 3% of logins, and a reset can take down every client on the GPU. See [device-lost-leak.md](device-lost-leak.md) part B and [testing/gpu-faults.md](testing/gpu-faults.md).
- **Why not fix it from the app:** SDL has no API to opt a texture out of sub-allocation or defragmentation. The app-side workarounds only reduce the odds:
  - a filler texture in the atlas's tail;
  - creating resources at frame boundaries.
- **Contribution policy:** upstream SDL refuses AI-generated contributions. So this patch lives in our fork only. Don't open issues or PRs upstream, and don't draft them.

## Branches

| Branch | Base | Contents |
|---|---|---|
| `modernuo/3.4.22-patched` | the upstream release tag `release-3.4.22` | **Exactly the tag plus our patches** (today: 2 commits ahead of the tag). `external/SDL` is pinned here |
| `modernuo/3.4.18-patched` | the upstream release tag `release-3.4.18` (829a65d76) | The branch before, with the same two patches (27ac7d26b, 911aba6b5). Keep it: older client commits point at it |
| tag `archive/modernuo-3.4.19` (b2a3160aa) | `release-3.4.x` at c17029909, a development snapshot after 3.4.18 | The former `modernuo/3.4.19` branch, **deleted 2026-10-25** (owner): its name looked like an SDL release that doesn't exist. The tag keeps the commit reachable, because `poc/modern-client` commits 08b952f3a..072ae4d88 point `external/SDL` at it |
| `diag/defrag` | the same c17029909 | Diagnostic only: allocator variants behind `CUO_SDL_VARIANT` (`dedicated`, `refguard`, `nodefrag`) and logging of every defrag move (`SDL diag: defrag …`). Never ship it |

The fork's `main` is untouched.

**Branch rule (owner, 2026-10-25):** a production branch is `modernuo/<release>-patched`, created from upstream's release tag, with our patches as the only commits on top. That keeps each patch a clean, separate commit we can re-apply to any later release, until the fix is upstream (the owner handles upstream contact). GitHub's "ahead/behind `main`" numbers are meaningless for these branches; compare with the tag (`git rev-list --count release-3.4.22..modernuo/3.4.22-patched` = number of our patches).

## What 3.4.22 brought (2026-12-24)

228 upstream commits after 3.4.18. No function was added or removed. What can matter to us:

- **Window size and display scale (Windows):** when the scale of a display changes, or the system moves the window to a display with another scale, SDL now gives a resizable window the size Windows suggests, which is larger or smaller by the ratio (811c2fc13). Before, it kept the client area. The client rescales the window itself (`ApplyDisplayScaleChange`), and applied the ratio a second time when Windows told the window its new DPI before SDL's scale event. It now starts from the last size at which Windows and SDL agreed about the scale, so the ratio counts once with either SDL. A window that grows over the edge of its display is scaled by SDL as well when it is moved back, so the client puts it in place before it sets the size and again after. When the border comes back it sets the size, the position and the size again, because the window is still as large as its display. `WindowScaleChangeTests` checks this for FNA's window and ours, on hidden windows with simulated Windows messages. With FNA's window one case is left: FNA centres on the display of its own adapter, and if that is not the window's display and has another scale, SDL scales the window on the way. In which order Windows really sends them, and a window that is really maximised, are not tested.
- **Defragmentation:** 932647423 puts the moved resources back into their usual layout, 6d8423631 corrects the copied depth of 3D textures. Neither runs here, because patch 2 stays. In the driver resets the write into the *new* image failed, and 932647423 concerns the old one, so it is probably not the fix; nobody has tested it.
- **GPU:** a buffer or transfer buffer of less than 4 bytes is refused (b8f305a1f). A window claimed while it has no size gets its swapchain later instead of never (a92c2f3c3).
- **Event wait:** an event pushed by another thread just before the wait no longer gets lost until the next wake-up (ece8a2438). The macOS event loop uses this wait.
- **Linux and macOS** get their fixes only once their libraries are built from the fork (below).

## Patches on `modernuo/3.4.22-patched`

1. **743a6b4a3 (27ac7d26b on 3.4.18): Vulkan images of 64 MiB or more get a dedicated memory allocation.**
   - **Change:** `VULKAN_INTERNAL_BindMemoryForImage` passes `dedicated = size >= LARGE_ALLOCATION_INCREMENT` instead of `false`. The allocation is then exactly the image's size, with no free region, so `VULKAN_INTERNAL_MarkAllocationsForDefrag` never selects it.
   - **What it affects:** our art atlas (256 MiB) and anim atlas (64 MiB). Nothing else we create is that large: render targets are 3.75–8 MiB.
   - **Cost:** one extra `vkAllocateMemory` per large image, and no packing of other resources into those images' tails (up to 64 MiB of tail that render targets used to share). Render targets still sub-allocate; until patch 2 they were still defragmented among themselves.
   - **Measured:** see [device-lost-leak.md](device-lost-leak.md) part B, "Results". In short: 0 atlas copies and 0 own faults.
   - **Re-verified on the 3.4.18 tag (2026-10-25):** the repro loop (`tools/gpu-fault-repro`, kbatman2, default plan) ran 120 logins with the `modernuo/3.4.18-patched` DLL: 0 faults, 0 foreign faults, 118 reached the game (2 stalled connecting to the local server before any GPU world work). Every log shows `SDL3 SDL-3.4.18-27ac7d26b (modernuo modernuo/3.4.18-patched 27ac7d26b)`.

2. **bff1ad60b (2026-12-24; 911aba6b5 on 3.4.18): memory defragmentation is off, on every platform and without a switch.**
   - **Why:** the driver was reset (`VK_ERROR_DEVICE_LOST`) at the first enlargement of the window after a login. In the client's own window (branch `fna/phase-2`) that happened in 3 of 14 logins with defragmentation and in 0 of 45 without. Each of the 3 times a defragmentation had started about 10 ms before. FNA's window had 0 of 14 with and 0 of 45 without that night, but 14 losses of the same kind on 2 and 3 December. The cause inside the driver is not known.
   - **Change:** `VULKAN_INTERNAL_BindResourceMemory` never calls `VULKAN_INTERNAL_MarkAllocationsForDefrag`. Nothing is marked, so `VULKAN_INTERNAL_DefragmentMemory` never runs.
   - **Cost:** a partly filled allocation stays until its last resource is released. Free regions are still merged and reused, and empty allocations are still freed, so the waste is bounded by what is alive. Video memory was measured in one session of about 10 minutes (7 rounds) per variant, GPU renderer: no upward trend, 954 to 1030 MiB with and without defragmentation. In the session with defragmentation all of its runs came before the first reading. Longer sessions and the Compatibility renderer were not measured.
   - **Patch 1 stays:** it also keeps other resources out of an atlas's allocation while the atlas lives. After its release the empty allocation is kept until the next present, and something that fits nowhere else can settle there.
   - **Test:** `SdlDefragmentationTests` (unit tests) takes a Vulkan device without a window through the steps that made SDL move four images. It fails with the DLL of patch 1 alone, and where the six images it starts with do not land in one 64 MiB allocation, because it cannot test anything there. It is skipped where there is no Vulkan device and on Linux and macOS.

## Linux and macOS

`external/lib64/libSDL3.so.0` and `external/osx/libSDL3.0.dylib` are upstream 3.4.19 development builds from fnalibs-dailies (2026-10-24). They have **neither patch**. The Linux client draws through SDL's Vulkan backend, so it still defragments. macOS draws through Metal, which these patches do not touch.

The manual workflow `SDL natives` (`.github/workflows/sdl-natives.yml`) builds both from `external/SDL`: Linux in the Steam Runtime 3 container, macOS as one file for arm64 and x86_64. It compares the functions with the committed files and uploads the libraries, each with a `.version` file. It has **not run yet**. To take the files over:

1. The fork's branch must be on GitHub, and the workflow file on the client's default branch: GitHub offers a manual workflow only then.
2. Run it, download both artifacts, and check the SHA-256 against the `.version` files.
3. Start the client once on Linux (X11 and Wayland, Vulkan) and once on a Mac.
4. Commit the two libraries and their `.version` files. In the same change let `SdlDefragmentationTests` run on Linux (`VulkanDeviceFactAttribute` skips everything but Windows), and correct the SDL section of `THIRD-PARTY-NOTICES.md` and this one.

## Using it in the client

- `external/SDL` is a git submodule of the fork, branch `modernuo/3.4.22-patched`.
- The built `external/x64/SDL3.dll` is committed, so normal builds and `tools/fps-test/publish-aot.ps1` need no C toolchain.
- `external/x64/SDL3.version` records:
  - the fork commit;
  - the `SDL_VENDOR_INFO` string;
  - the build date;
  - the DLL's SHA-256.
- **At runtime** the client logs `SDL3 SDL-3.4.22-… (modernuo modernuo/3.4.22-patched bff1ad60b)` at startup, from `SDL_GetRevision()`. `publish-aot.ps1` adds the same vendor string to `build-info.txt`. The old upstream DLL reads `SDL-3.4.19-6389a16` with no vendor part.

## Rebuilding

```
git submodule update --init external/SDL
powershell -ExecutionPolicy Bypass -File tools\sdl\build-sdl.ps1
```

- **Needs:** CMake and the Visual Studio C++ tools (found with vswhere).
- **Build settings:** Release, NMake, MSVC x64, `SDL_LIBC=OFF`. Like the DLL it replaced, it has no CRT dependency (no VCRUNTIME140), so it runs without the VC++ redistributable.
- The build folder is `%TEMP%\cuo-sdl-build`.
- **Output:** the script copies the DLL to `external/x64/SDL3.dll` and rewrites `SDL3.version`. Commit both together with the submodule pointer.
- **Not identical to the old upstream binary:** that one also referenced `libusb-1.0.dll` (HIDAPI over libusb, loaded only if present). Ours is built without libusb support, which only matters for exotic HID controllers.

## Moving to a newer SDL release

1. In a clone of the fork, fetch upstream's new release tag:
   ```
   git fetch https://github.com/libsdl-org/SDL.git tag release-<version>
   ```
   Fetch by URL, without adding a remote. Use a release tag (even micro number), never a branch tip.
2. Create `modernuo/<version>-patched` from that tag.
3. Cherry-pick the patches listed above. Check that `VULKAN_INTERNAL_BindMemoryForImage` still calls `BindResourceMemory` with a `dedicated` flag, and that `LARGE_ALLOCATION_INCREMENT` still exists. If upstream gains its own dedicated-allocation rule, drop that patch. For patch 2, check that `VULKAN_INTERNAL_MarkAllocationsForDefrag` still has one caller, and run `SdlDefragmentationTests`: it reads SDL's internal structs, and if they have changed it fails or the test process crashes.
4. Push the branch to the fork, point `external/SDL` at it (`.gitmodules` `branch =`), and run `tools/sdl/build-sdl.ps1`.
5. Verify before committing the DLL:
   - `poc/Uo.Render.App --external-test --driver vulkan` and `--driver direct3d12` pass;
   - the client logs the new `SDL3 …` line in both Gpu and Legacy;
   - a short repro loop with the diagnostic branch rebased too shows no defrag moves ([testing/gpu-faults.md](testing/gpu-faults.md)).
6. Keep `diag/defrag` rebased alongside if you still need it. It is a separate branch and is never merged into the production branch.
