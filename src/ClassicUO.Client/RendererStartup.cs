// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Utility.Logging;

namespace ClassicUO
{
    /// <summary>
    /// Runs RendererSelection at startup: <see cref="BeforeDevice"/> in Bootstrap before FNA creates its window and device,
    /// <see cref="AfterDevice"/> in GameController.Load after the assets load, before the login scene.
    /// CUO_RENDERER_PROBE_FAIL=device|world makes the matching probe fail, to test the fallbacks on a capable machine.
    /// </summary>
    internal static class RendererStartup
    {
        private static readonly string _simulateFail = Environment.GetEnvironmentVariable("CUO_RENDERER_PROBE_FAIL")?.Trim().ToLowerInvariant();

        private static PreDeviceDecision _pre;
        private static string _source = "default";

        public static WorldRendererMode Mode => _pre.Mode;

        /// <summary>The Gpu world can run in this session: dev runtime switching (CUO_DEVTOOLS) refuses "gpu" otherwise.</summary>
        public static bool GpuAvailable { get; private set; }

        /// <summary>The decision line, e.g. "auto: Gpu (SDL_GPU vulkan, NVIDIA GeForce RTX 3090 Ti)".</summary>
        public static string Summary { get; private set; } = "not decided";
        public static string Status { get; private set; }
        public static string ActiveStatus => Status ?? (Settings.GlobalSettings.UseGpuWorldRenderer ? null : _ownStatus) ??
            Resources.ResGeneral.ResourceManager.GetString(Settings.GlobalSettings.UseGpuWorldRenderer ? "ArtStatusGpu" : "ArtStatusCompatibility");

        private static string _ownStatus; // that of Compatibility with the driver's name, on a backend of ours; made once, as Options asks in each update

        /// <summary>What the player is told about a refused graphics_backend, once; null when there is nothing to tell.</summary>
        internal static string BackendNotice { get; private set; }

        /// <summary>world_renderer is not "compatibility", so a driver of ours must take the Gpu world's shaders.</summary>
        internal static bool MayDrawGpuWorld { get; private set; }

        private static GraphicsBackend _wanted;
        private static readonly List<string> _tried = new();

        /// <summary>The refusals so far, a line each, for the message when nothing starts; null when nothing was refused.</summary>
        internal static string Tried => _tried.Count == 0 ? null : string.Join("\n", _tried);

#if CUO_DEVTOOLS
        /// <summary>CUO_SDLGPU_DEBUG=1: SDL_GPU's checks and the driver's validation layers, for our own backend.</summary>
        internal static bool DebugDevices => Environment.GetEnvironmentVariable("CUO_SDLGPU_DEBUG") == "1";

        /// <summary>CUO_SDLGPU_COPY=1: every frame is copied to the window (SdlGpuHost.AlwaysCopies), for a comparison.</summary>
        internal static bool CopiesFrames => Environment.GetEnvironmentVariable("CUO_SDLGPU_COPY") == "1";
#else
        internal static bool CopiesFrames => false;
        internal static bool DebugDevices => false;
#endif

        /// <summary>graphics_backend against the other settings, after <see cref="BeforeDevice"/> and before the window. The
        /// drivers themselves are asked by <see cref="Host.SdlGameHost"/>.</summary>
        /// <returns>What to try before FNA, in this order.</returns>
        internal static BackendStep[] ChooseBackend(bool ownWindow)
        {
            string over = null;
#if CUO_DEVTOOLS
            over = Environment.GetEnvironmentVariable("CUO_GRAPHICS_BACKEND");
#endif
            WorldRendererMode mode = RendererSelection.ParseMode(Settings.GlobalSettings.WorldRendererSetting, Settings.WorldRendererOverride, out _, out _);
            MayDrawGpuWorld = mode != WorldRendererMode.Legacy;
            _tried.Clear(); // of this start only
            BackendNotice = null;
            _wanted = RendererSelection.ParseBackend(Settings.GlobalSettings.GraphicsBackend, over, out string warning);
            BackendDecision decision = RendererSelection.ChooseBackend(_wanted, mode, ownWindow, OperatingSystem.IsMacOS());

            if (warning != null)
            {
                Log.Warn($"[renderer] {warning}");
            }

            if (decision.Refusal != null)
            {
                Log.Warn($"[renderer] graphics_backend {RendererSelection.BackendName(_wanted)} refused: {decision.Refusal}; starting on FNA");
                Tell(decision.Refusal);
            }

            return RendererSelection.Steps(decision.Backend, Settings.GlobalSettings.ForceDriver, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), MayDrawGpuWorld);
        }

        /// <summary>A driver or the window refused a backend.</summary>
        /// <param name="driver">As far as it is known, or "".</param>
        /// <param name="next">What is tried now; null: FNA.</param>
        internal static void RefuseStep(BackendStep step, string driver, string reason, BackendStep? next)
        {
            string known = string.IsNullOrEmpty(driver) ? "" : $" (driver: {driver})";
            bool gles = step.Backend == GraphicsBackend.Gles;
            Log.Warn($"[renderer] graphics_backend {RendererSelection.BackendName(step.Backend)} refused: {(gles ? "" : step.Name + ": ")}{reason}{known}; {(next is { } n ? $"trying {n.Name}" : "starting on FNA")}");
            _tried.Add($"{step.Name}: {reason}{known}");

            if (next == null)
            {
                Tell(gles ? "The graphics driver of this PC does not offer what it needs (OpenGL ES 3.0)." : Tried);
            }
        }

        // auto has selected nothing that the player could miss: only the log tells
        private static void Tell(string why)
        {
            if (_wanted != GraphicsBackend.Auto)
            {
                BackendNotice ??= $"The {(_wanted == GraphicsBackend.Gles ? "OpenGL ES" : "SDL_GPU")} graphics you selected could not be used, so ClassicUO starts with the standard graphics.\n\n{why}\n\nTo stop this message, set \"graphics_backend\" to \"fna\" in settings.json.";
            }
        }

        /// <summary>Shows <see cref="BackendNotice"/> once, until the player closes it; <paramref name="show"/> is not called
        /// in runs without a player.</summary>
        internal static void TellPlayer(Action<string> show)
        {
            string notice = BackendNotice;
            BackendNotice = null;

            if (notice != null && !GpuDeviceLost.NobodyWatches)
            {
                show(notice);
            }
        }

        internal static void UseCompatibility(Uo.Render.ArtFallbackReason reason)
        {
            Settings.GlobalSettings.WorldRenderer = "legacy";
            Status = RendererMessages.Status(reason);
            Summary = $"{Mode.ToString().ToLowerInvariant()}: Compatibility ({reason})";
        }

        internal static void UseGpuAfterArtRecovery()
        {
            Settings.GlobalSettings.WorldRenderer = "gpu";
            Status = Resources.ResGeneral.ResourceManager.GetString("ArtStatusRecovered");
            Summary = $"{Mode.ToString().ToLowerInvariant()}: Gpu (art demand recovered)";
        }

        public static void BeforeDevice()
        {
            Settings settings = Settings.GlobalSettings;
            WorldRendererMode mode = RendererSelection.ParseMode(settings.WorldRendererSetting, Settings.WorldRendererOverride, out _source, out string warning);

            if (warning != null)
            {
                Log.Warn($"[renderer] {warning}");
            }

            string userDriver = settings.ForceDriver switch
            {
                1 => "OpenGL",
                2 => "Vulkan",
                _ => FnaHost.ForcedDriver
            };

            if (string.IsNullOrWhiteSpace(userDriver))
            {
                userDriver = null;
            }

            _pre = RendererSelection.BeforeDevice(mode, userDriver, ProbeDevice, LegacyDriver, global::Uo.Render.Renderer.SpirvShadersEmbedded, OperatingSystem.IsMacOS());

            if (userDriver != null)
            {
                FnaHost.ForcedDriver = userDriver;
            }
            else if (_pre.Fna3dDriver != null)
            {
                FnaHost.ForcedDriver = _pre.Fna3dDriver;
            }

            if (GpuDriver(_pre, Environment.GetEnvironmentVariable("SDL_GPU_DRIVER")) is { } gpuDriver)
            {
                SdlPlatform.SetNativeSetting("SDL_GPU_DRIVER", gpuDriver);
            }

            if (Log.IsEnabled(LogTypes.Trace))
            {
                Log.Trace($"[renderer] world_renderer {mode.ToString().ToLowerInvariant()} ({_source}); FNA3D driver {(userDriver ?? _pre.Fna3dDriver ?? "default order")}" +
                    (_pre.Probed ? $"; SDL_GPU vulkan probe: {(_pre.GpuCandidate ? "ok" : _pre.Reason)}" : ""));
            }
        }

        /// <summary>The SDL_GPU backend to ask for, or null: the probe checked Vulkan, and FNA3D's SDL_GPU device must land on
        /// the same one. The user's own SDL_GPU_DRIVER stays.</summary>
        internal static string GpuDriver(PreDeviceDecision pre, string userGpuDriver) =>
            pre.GpuCandidate && string.IsNullOrEmpty(userGpuDriver) ? "vulkan" : null;

        /// <summary>Decides Gpu or Legacy for the session and logs it. With Gpu, <paramref name="createWorld"/> has created the
        /// world pass (returns null, or the error). A forced gpu that can't run calls GpuDeviceLost.FailWorldSetup.</summary>
        public static void AfterDevice(GfxHost host, Func<string> createWorld)
        {
            _tried.Clear(); // the graphics started: no later error is about them
            var fna = host as FnaHost;
            string sdlDriver = host.SdlGpuBackend;
            string fna3d = host.DriverName ?? "unknown";
            string adapter = fna != null ? fna.SdlGpuAdapterName : host.AdapterName; // on D3D11/OpenGL FNA3D logs its adapter itself
            _ownStatus = fna != null ? null : $"{Resources.ResGeneral.ResourceManager.GetString("ArtStatusCompatibility")}, {fna3d}";

            PostDeviceDecision post = RendererSelection.AfterDevice(_pre, sdlDriver, () =>
                _simulateFail == "world" ? "simulated (CUO_RENDERER_PROBE_FAIL=world)" : createWorld(), ownDevice: fna == null && _simulateFail != "device", adapter);

            if (fna == null && RendererSelection.IsSoftwareAdapter(adapter))
            {
                Log.Warn($"[renderer] software graphics adapter: {adapter} ({fna3d}). The CPU draws; is the driver of the graphics chip installed?");
            }

            string deviceText = RendererSelection.DeviceText(sdlDriver, adapter, fna3d, OperatingSystem.IsMacOS());
            string mode = _pre.Mode.ToString().ToLowerInvariant();

            Settings.GlobalSettings.WorldRenderer = post.Outcome == RendererOutcome.Gpu ? "gpu" : "legacy";
            // dev runtime switching to gpu: a forced-legacy session on SDL_GPU creates the world on demand, as before
            GpuAvailable = post.Outcome == RendererOutcome.Gpu || (_pre.Mode == WorldRendererMode.Legacy && fna != null && sdlDriver != null);

            switch (post.Outcome)
            {
                case RendererOutcome.Gpu:
                    Summary = $"{mode}: Gpu ({deviceText})";
                    Log.Info($"[renderer] {Summary}");

                    break;

                case RendererOutcome.Legacy:
                    Summary = _pre.Mode == WorldRendererMode.Legacy
                        ? $"legacy: Legacy (forced by {_source}; {deviceText})"
                        : $"auto: Legacy ({post.Reason}; {deviceText})";
                    Log.Info($"[renderer] {Summary}");

                    break;

                default:
                    Summary = $"gpu: unavailable ({post.Reason}; {deviceText})";
                    Log.Error($"[renderer] {Summary}");
                    GpuDeviceLost.FailWorldSetup(post.Reason);

                    break;
            }
        }

#if CUO_DEVTOOLS
        // runtime renderer switching is dev tooling (parity shots, picking, the FPS test's Legacy column).
        /// <summary>Switches this session's world renderer ("gpu" or "legacy"). Refuses "gpu" when the session has no usable
        /// Gpu world (a Legacy fallback), which would otherwise exit through FailWorldSetup.</summary>
        public static bool TrySwitch(string renderer, out string message)
        {
            renderer = renderer?.Trim().ToLowerInvariant();

            if (renderer != "gpu" && renderer != "legacy")
            {
                message = $"unknown world renderer \"{renderer}\" (gpu or legacy)";

                return false;
            }

            if (renderer == "gpu" && !GpuAvailable)
            {
                message = $"the Gpu world renderer is not available in this session ({Summary})";
                Log.Warn($"[renderer] runtime switch to gpu refused: {message}");

                return false;
            }

            if (Client.Game?.ArtFallbackActive == true && renderer == "gpu")
            {
                Client.Game.RequestArtRetry();
                message = Settings.GlobalSettings.GpuArtStarvation ? "GPU recovery queued" : "restart with gpu_art_starvation enabled to retry";
                return Settings.GlobalSettings.GpuArtStarvation;
            }
            if (Client.Game?.ArtRetryActive == true && renderer == "legacy")
                Client.Game.RequestArtFallback(new Uo.Render.ArtCapacityOutcome { Reason = Uo.Render.ArtFallbackReason.GrowthRecoveryTimeout });
            Settings.GlobalSettings.WorldRenderer = renderer;
            if (Client.Game?.ArtFallbackActive != true) Status = null;
            message = renderer;

            return true;
        }
#endif

        private static DeviceProbe ProbeDevice()
        {
            if (_simulateFail == "device")
            {
                return new DeviceProbe(false, "simulated (CUO_RENDERER_PROBE_FAIL=device)");
            }

            return FnaHost.ProbeSdlGpu(out string reason) ? new DeviceProbe(true, null) : new DeviceProbe(false, reason);
        }

        private static string LegacyDriver()
        {
            if (Environment.GetEnvironmentVariable("CUO_RENDERER_LEGACY_DRIVER") is { Length: > 0 } forced)
            {
                return forced;
            }

            return FnaHost.FallbackDriver();
        }
    }
}
