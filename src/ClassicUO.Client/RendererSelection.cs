// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO
{
    /// <summary>The world_renderer setting (settings.json, -worldrenderer). Legacy is shown to players as "Compatibility".</summary>
    internal enum WorldRendererMode
    {
        /// <summary>Gpu when the machine supports it, else Legacy, decided once at startup.</summary>
        Auto,
        /// <summary>Forced Gpu: no Gpu world = error and exit (0xDEAF).</summary>
        Gpu,
        /// <summary>Forced Legacy (on whatever device FNA3D picks; SDL_GPU on a capable machine).</summary>
        Legacy
    }

    /// <summary>graphics_backend: the library that draws. Chosen once at the start; a window has one.</summary>
    internal enum GraphicsBackend
    {
        Fna,
        /// <summary>OpenGL ES 3.0 of our own, for the Compatibility renderer in our own window.</summary>
        Gles,
        /// <summary>SDL_GPU of our own (Direct3D 12, Vulkan or Metal) in our own window, for both renderers.</summary>
        SdlGpu,
        /// <summary>The first of ours that starts (<see cref="RendererSelection.Steps"/>), else FNA.</summary>
        Auto
    }

    /// <summary>What to start with. <see cref="Refusal"/>: why it is not the one that was asked for, or null.</summary>
    internal readonly record struct BackendDecision(GraphicsBackend Backend, string Refusal);

    /// <summary>One backend of ours to try.</summary>
    /// <param name="Driver">SDL's name of the driver, with SDL_GPU only.</param>
    internal readonly record struct BackendStep(GraphicsBackend Backend, string Driver = null)
    {
        public const string Direct3D12 = "direct3d12", Vulkan = "vulkan", Metal = "metal";

        /// <summary>For the log and the player.</summary>
        public string Name => Driver switch
        {
            null => "OpenGL ES",
            Direct3D12 => "Direct3D 12",
            Vulkan => "Vulkan",
            _ => "Metal"
        };
    }

    internal enum RendererOutcome
    {
        Gpu,
        Legacy,
        /// <summary>Forced gpu that can't run: GpuDeviceLost.FailWorldSetup (error, exit 0xDEAF).</summary>
        Fail
    }

    /// <summary>The pre-device probe's answer: can FNA3D's SDL_GPU driver run on Vulkan here?</summary>
    internal readonly record struct DeviceProbe(bool Ok, string Reason);

    /// <summary>Before FNA creates its device. <see cref="Fna3dDriver"/> non-null = set FNA3D_FORCE_DRIVER to it.</summary>
    internal readonly record struct PreDeviceDecision(WorldRendererMode Mode, bool GpuCandidate, string Fna3dDriver, string Reason, bool Probed);

    internal readonly record struct PostDeviceDecision(RendererOutcome Outcome, string Reason);

    /// <summary>
    /// The startup world-renderer choice, as pure functions (the unit tests cover them); RendererStartup runs the probes
    /// and applies the result. Decided once per session: device loss and a later world-pass failure (a facet change)
    /// still exit (GpuDeviceLost), they never switch to Legacy.
    /// </summary>
    internal static class RendererSelection
    {
        /// <summary>The effective mode: -worldrenderer (this run) over settings.json's world_renderer. Unknown or empty = auto.</summary>
        public static WorldRendererMode ParseMode(string setting, string commandLineOverride, out string source, out string warning)
        {
            warning = null;
            string value = setting;
            source = "settings.json";

            if (!string.IsNullOrWhiteSpace(commandLineOverride))
            {
                value = commandLineOverride;
                source = "-worldrenderer";
            }
            else if (string.IsNullOrWhiteSpace(setting))
            {
                source = "default";

                return WorldRendererMode.Auto;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "auto": return WorldRendererMode.Auto;
                case "gpu": return WorldRendererMode.Gpu;
                case "legacy":
                case "compatibility": return WorldRendererMode.Legacy;
                default:
                    warning = $"unknown world_renderer \"{value}\" ({source}); using auto";
                    source = "default";

                    return WorldRendererMode.Auto;
            }
        }

        /// <summary>graphics_backend, or the developer's override of it. Unknown or empty = fna.</summary>
        public static GraphicsBackend ParseBackend(string setting, string over, out string warning)
        {
            string value = string.IsNullOrWhiteSpace(over) ? setting : over;
            warning = null;

            switch (value?.Trim().ToLowerInvariant())
            {
                case null or "" or "fna": return GraphicsBackend.Fna;
                case "gles": return GraphicsBackend.Gles;
                case "sdlgpu": return GraphicsBackend.SdlGpu;
                case "auto": return GraphicsBackend.Auto;
                default:
                    warning = $"unknown graphics_backend \"{value}\"; using fna";

                    return GraphicsBackend.Fna;
            }
        }

        /// <summary>As in settings.json. Without a new string for each call: a recording asks in every frame.</summary>
        public static string BackendName(GraphicsBackend backend) => backend switch
        {
            GraphicsBackend.Fna => "fna",
            GraphicsBackend.Gles => "gles",
            GraphicsBackend.SdlGpu => "sdlgpu",
            GraphicsBackend.Auto => "auto",
            _ => throw new ArgumentOutOfRangeException(nameof(backend))
        };

        /// <summary>Whether what was asked for fits the other settings. The drivers are asked later (<see cref="Steps"/>).</summary>
        public static BackendDecision ChooseBackend(GraphicsBackend wanted, WorldRendererMode mode, bool ownWindow, bool macOS)
        {
            if (wanted == GraphicsBackend.Fna)
            {
                return new BackendDecision(wanted, null);
            }

            string refusal = macOS && wanted == GraphicsBackend.Gles ? "macOS has no OpenGL ES."
                // auto can choose the Gpu renderer too, which draws with SDL_GPU only
                : mode != WorldRendererMode.Legacy && wanted == GraphicsBackend.Gles ? "It works only with the Compatibility renderer: set \"world_renderer\" to \"compatibility\"."
                : !ownWindow ? "It needs \"own_window\": true."
                : null;

            return new BackendDecision(refusal == null ? wanted : GraphicsBackend.Fna, refusal);
        }

        /// <summary>The backends of ours to try, the first one first; none for fna.</summary>
        /// <param name="forceDriver">force_driver: 1 is OpenGL, 2 is Vulkan. It chooses among those of auto, and the driver of
        /// sdlgpu; what does not fit the backend or the system has no effect.</param>
        /// <param name="gpuWorld">The Gpu renderer may draw: no OpenGL ES, and Vulkan first, as with FNA.</param>
        public static BackendStep[] Steps(GraphicsBackend backend, byte forceDriver, bool windows, bool macOS, bool gpuWorld = false)
        {
            BackendStep gles = new(GraphicsBackend.Gles), d3d12 = Gpu(BackendStep.Direct3D12), vulkan = Gpu(BackendStep.Vulkan);
            bool auto = backend == GraphicsBackend.Auto;

            return backend switch
            {
                GraphicsBackend.Fna => [],
                GraphicsBackend.Gles => [gles],
                _ when macOS => [Gpu(BackendStep.Metal)],
                _ when forceDriver == 2 => [vulkan],
                _ when gpuWorld => windows ? [vulkan, d3d12] : [vulkan],
                _ when forceDriver == 1 && auto => [gles],
                _ when windows => auto ? [gles, d3d12, vulkan] : [d3d12, vulkan],
                _ => auto ? [gles, vulkan] : [vulkan]
            };

            static BackendStep Gpu(string driver) => new(GraphicsBackend.SdlGpu, driver);
        }

        /// <summary>The other driver of SDL_GPU among <paramref name="steps"/>, for a new device after a loss; null: there is none, or the
        /// user has forced one.</summary>
        public static string OtherDriver(BackendStep[] steps, BackendStep step) =>
            Array.Find(steps, other => other.Backend == GraphicsBackend.SdlGpu && other.Driver != step.Driver).Driver;

        /// <summary>The settings.json value the Options menu saves for a mode ("compatibility" is the player-facing name of Legacy).</summary>
        public static string SettingValue(WorldRendererMode mode) => mode switch
        {
            WorldRendererMode.Gpu => "gpu",
            WorldRendererMode.Legacy => "compatibility",
            _ => "auto"
        };

        /// <summary>FNA3D_FORCE_DRIVER values that select FNA3D's SDL_GPU driver ("Vulkan", "D3D12" and "Metal" are aliases for it).</summary>
        public static bool IsSdlGpuDriver(string fna3dDriver) =>
            fna3dDriver != null && (fna3dDriver.Equals("SDLGPU", StringComparison.OrdinalIgnoreCase) || fna3dDriver.Equals("Vulkan", StringComparison.OrdinalIgnoreCase) ||
                fna3dDriver.Equals("D3D12", StringComparison.OrdinalIgnoreCase) || fna3dDriver.Equals("Metal", StringComparison.OrdinalIgnoreCase));

        /// <param name="userDriver">The FNA3D driver the user forced (force_driver, or FNA3D_FORCE_DRIVER set outside), or null.</param>
        /// <param name="probe">Runs the SDL_GPU/Vulkan probe; only called when the answer matters.</param>
        /// <param name="legacyDriver">The FNA3D driver for a Legacy fallback (D3D11 on Windows if it can run, else OpenGL).</param>
        /// <param name="spirvShaders">The build embeds Uo.Render's SPIR-V shaders (Renderer.SpirvShadersEmbedded); the Gpu world
        /// runs on Vulkan only, so without them it can't run at all.</param>
        /// <param name="macOS">On FNA3D's device macOS has no Gpu world. On ours it has: <see cref="AfterDevice"/> does not go by this.</param>
        public static PreDeviceDecision BeforeDevice(WorldRendererMode mode, string userDriver, Func<DeviceProbe> probe, Func<string> legacyDriver,
            bool spirvShaders = true, bool macOS = false)
        {
            if (mode == WorldRendererMode.Legacy)
            {
                // forced Legacy keeps today's device (FNA3D's own order: SDL_GPU first), so Legacy-vs-Gpu parity compares the
                // same device; force_driver / FNA3D_FORCE_DRIVER still pick another one
                return new PreDeviceDecision(mode, false, null, "forced", false);
            }

            if (macOS)
            {
                // no probe: a Vulkan probe here loads MoltenVK, a device FNA3D can't use (MojoShader gives it only MSL on Apple).
                // FNA3D keeps its own order for Legacy, SDL_GPU on Metal and then OpenGL; forced gpu fails after the device
                return new PreDeviceDecision(mode, false, null, "the Gpu world renderer does not support Metal yet", false);
            }

            if (!spirvShaders)
            {
                // a build without the compiled SPIR-V shaders (src/Uo.Render/Shaders/compiled): no probe needed. Auto uses
                // Legacy on D3D11/OpenGL; forced gpu fails after the device with this reason
                const string reason = "this build has no SPIR-V world shaders (src/Uo.Render/Shaders/compiled), which the Gpu world renderer needs on Vulkan";

                return new PreDeviceDecision(mode, false, mode == WorldRendererMode.Auto && string.IsNullOrEmpty(userDriver) ? legacyDriver() : null, reason, false);
            }

            if (!string.IsNullOrEmpty(userDriver) && !IsSdlGpuDriver(userDriver))
            {
                return new PreDeviceDecision(mode, false, null, $"FNA3D driver forced to {userDriver}; the Gpu world renderer needs FNA3D's SDL_GPU driver", false);
            }

            DeviceProbe result = probe();

            if (result.Ok)
            {
                return new PreDeviceDecision(mode, true, null, null, true);
            }

            if (mode == WorldRendererMode.Gpu || !string.IsNullOrEmpty(userDriver))
            {
                // forced gpu: fails after the device (FailWorldSetup), as before. A user-forced SDL_GPU driver is kept even
                // though it will likely fail: the user chose it
                return new PreDeviceDecision(mode, false, null, result.Reason, true);
            }

            // auto: Legacy on D3D11/OpenGL, forced, so FNA3D doesn't try SDL_GPU again (and a simulated failure really
            // lands on another driver)
            return new PreDeviceDecision(mode, false, legacyDriver(), result.Reason, true);
        }

        // Microsoft's (WARP), Mesa's and Google's
        private static readonly string[] _software = ["Microsoft Basic Render", "llvmpipe", "softpipe", "SwiftShader"];

        /// <summary>The CPU draws, for want of a graphics chip or its driver.</summary>
        /// <param name="adapter">The name that the driver gives; null: not known.</param>
        public static bool IsSoftwareAdapter(string adapter) =>
            adapter != null && Array.Exists(_software, name => adapter.Contains(name, StringComparison.OrdinalIgnoreCase));

        // Why auto does not take the Gpu renderer on a device of ours that could carry it; null: it does.
        private static string AutoReason(string driver, string adapter) =>
            IsSoftwareAdapter(adapter) ? "a software graphics adapter is too slow for the Gpu renderer"
            // until a town at night has been seen on a Mac
            : driver == BackendStep.Metal ? "auto does not choose the Gpu renderer on Metal yet; \"world_renderer\": \"gpu\" does"
            : null;

        /// <summary>The device part of the [renderer] log line. <paramref name="sdlGpuDriver"/> is null when FNA3D isn't on SDL_GPU, and
        /// also on SDL_GPU with an FNA3D that doesn't hand out its device (the macOS and Linux binaries lack our patch).</summary>
        public static string DeviceText(string sdlGpuDriver, string adapter, string fna3dDriver, bool macOS)
        {
            if (sdlGpuDriver != null)
            {
                return $"SDL_GPU {sdlGpuDriver}, {adapter ?? "unknown adapter"}";
            }

            if (IsOurSdlGpu(fna3dDriver))
            {
                return $"{fna3dDriver}, {adapter ?? "unknown adapter"}";
            }

            // on Apple systems FNA3D asks SDL_GPU for a device that takes MSL, which only the Metal backend is
            return macOS && fna3dDriver == "SDLGPU" ? "FNA3D SDLGPU (Metal)" : LibraryText(fna3dDriver);
        }

        /// <summary>The driver for the log, with FNA3D's name before it when it is one of FNA3D's.</summary>
        public static string LibraryText(string driver) =>
            driver?.StartsWith("OpenGL ES ", StringComparison.Ordinal) == true || IsOurSdlGpu(driver) ? driver : $"FNA3D {driver ?? "unknown"}";

        /// <summary>The name of a driver of SdlGpuHost, "SDL_GPU vulkan". FNA3D calls its own "SDLGPU".</summary>
        public static bool IsOurSdlGpu(string driver) => driver?.StartsWith("SDL_GPU ", StringComparison.Ordinal) == true;

        /// <param name="sdlGpuDriver">The SDL_GPU backend FNA3D's device runs on ("vulkan"), or null when FNA3D isn't on SDL_GPU.</param>
        /// <param name="worldProbe">Creates the Gpu world pass (or fails): null on success, else the error. Only called when it matters.</param>
        /// <param name="ownDevice">Not FNA3D's device: SdlGpuHost has asked its driver for the world's shaders, so what was found
        /// out about FNA3D does not matter, and Direct3D 12 and Metal will do.</param>
        /// <param name="adapter">Of our own device: auto does not take the Gpu renderer on each.</param>
        public static PostDeviceDecision AfterDevice(PreDeviceDecision pre, string sdlGpuDriver, Func<string> worldProbe, bool ownDevice = false, string adapter = null)
        {
            if (pre.Mode == WorldRendererMode.Legacy)
            {
                return new PostDeviceDecision(RendererOutcome.Legacy, "forced");
            }

            RendererOutcome unavailable = pre.Mode == WorldRendererMode.Gpu ? RendererOutcome.Fail : RendererOutcome.Legacy;

            if (!ownDevice && !pre.GpuCandidate)
            {
                return new PostDeviceDecision(unavailable, pre.Reason);
            }

            if (sdlGpuDriver == null)
            {
                return new PostDeviceDecision(unavailable, "FNA3D did not create an SDL_GPU device (it fell back to another driver)");
            }

            if (!ownDevice && !sdlGpuDriver.Equals("vulkan", StringComparison.OrdinalIgnoreCase))
            {
                // MojoShader gives FNA's effects only SPIR-V, so SDL_GPU here should only ever be Vulkan
                return new PostDeviceDecision(unavailable, $"SDL_GPU is on {sdlGpuDriver}, not vulkan");
            }

            if (ownDevice && pre.Mode == WorldRendererMode.Auto && AutoReason(sdlGpuDriver, adapter) is { } reason)
            {
                return new PostDeviceDecision(RendererOutcome.Legacy, reason);
            }

            string error = worldProbe();

            return error == null ? new PostDeviceDecision(RendererOutcome.Gpu, null) : new PostDeviceDecision(unavailable, error);
        }
    }
}
