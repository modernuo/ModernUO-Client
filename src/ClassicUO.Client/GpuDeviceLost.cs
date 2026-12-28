// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using System;
using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ClassicUO.Utility.Logging;
using SDL3;

namespace ClassicUO
{
    // A driver reset (TDR) loses the GPU device. SDL_GPU can't recover from that, and its Vulkan backend leaks every
    // failed submit (the command buffer and everything it references), so a client that keeps drawing runs away on
    // memory within seconds. FNA3D's SDL_GPU driver ignores failed submits and swapchain acquires, so the only signal
    // is SDL's error text. On the first sign of a lost device the session continues without the GPU (DeviceLostRule):
    // nothing is drawn, presented or uploaded, and network, world updates, audio and input keep running until the user
    // closes the window. FNA3D errors go through ClassicUO.Graphics.Fna.FnaErrorHook: a loss reported by a call that returns
    // cleanly (D3D11's buffer and texture Maps) is recorded there and survived from the next safe point (TakePendingFnaLoss);
    // any other FNA3D error on the lost device can't be survived (FNA throws from its error callback, and SDL_GPU's failed
    // fence submit is followed by a wait on the NULL fence): we save what a normal exit saves and exit with ExitCode.
    // Our own backends notice a loss themselves (GfxDevice.IsLost) and make no native call after it; TakeDeviceLoss brings it here.
    // With device_recreate a backend of ours makes a new device (GameController.RecreateDevice), and OnDeviceRecreated resumes drawing.
    internal static unsafe partial class GpuDeviceLost
    {
        /// <summary>Process exit code after a lost GPU device (tools/fps-test/run-fps-test.ps1 recognises it): an FNA3D error on the lost
        /// device, or any loss during an automated run: DevBench, -ecsdriver or CUO_NET_REPLAY (DeviceLostRule.EndsAutomatedRun).</summary>
        public const int ExitCode = 0xDEAD;

        /// <summary>Process exit code when the GPU world renderer can't be set up (no SDL_GPU device, the pack can't be
        /// opened, a facet's world pass can't be created) after startup, or a forced gpu can't run. Auto picks Legacy at
        /// startup instead (RendererStartup); a session never switches to Legacy later.</summary>
        public const int WorldSetupExitCode = 0xDEAF;

        private static string _worldSetupError;

        /// <summary>The GPU world renderer can't be set up: logs why; at the end of the frame ClassicUO saves, tells the
        /// user and exits with <see cref="WorldSetupExitCode"/>, as for a lost device.</summary>
        public static void FailWorldSetup(string error)
        {
            if (_worldSetupError != null)
            {
                return;
            }

            _worldSetupError = error;
            Log.Error($"World renderer setup failed: {error}. ClassicUO exits with code 0x{WorldSetupExitCode:X} (world_renderer \"auto\" or \"compatibility\" in settings.json, or -worldrenderer, runs the Compatibility renderer instead).");
        }

        public static bool WorldSetupFailed => _worldSetupError != null;

        private static bool _shuttingDown;

        // CUO_SIMULATE_DEVICE_LOST=<seconds>: that long after the first present, put Vulkan's device-lost error text into
        // SDL_GetError, as a failed submit does. Tests this handler without a real driver reset (which needs admin).
        private static readonly double _simulateAfter = double.TryParse(Environment.GetEnvironmentVariable("CUO_SIMULATE_DEVICE_LOST"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 0;
        private static long _simulateAt;

        // FnaErrorHook's survivable loss, recorded inside the native callback and acted on at the next safe point
        private static string _pendingFnaLoss;

        public static bool IsLost { get; private set; }

        /// <summary>The device is lost and the session continues without drawing.</summary>
        public static bool Surviving { get; private set; }

        private static long _surviveStart, _nextStatus;
        private static int _uploadEpochAtLoss;
        private static long _bufferUploadsAtLoss;
        private static long _drawsWhileSurviving;
        private static bool? _titleConnected;
        private static DeviceRetry _titleRetry;

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte* SDL_GetError();

        /// <summary>SDL's error texts for a lost device: Vulkan VK_ERROR_DEVICE_LOST, D3D12 DXGI_ERROR_DEVICE_REMOVED/HUNG/RESET.</summary>
        public static bool IsDeviceLostText(ReadOnlySpan<byte> text) =>
            text.IndexOf("DEVICE_LOST"u8) >= 0 ||
            text.IndexOf("DEVICE_REMOVED"u8) >= 0 ||
            text.IndexOf("DEVICE_HUNG"u8) >= 0 ||
            text.IndexOf("DEVICE_RESET"u8) >= 0;

        /// <param name="ownDevice">graphics_backend chose the device, so FNA's is another way out.</param>
        internal static string WorldSetupText(string reason, bool ownDevice) =>
            $"The GPU renderer you selected could not start.\n\nReason: {reason}\n\nTo recover, set the renderer to Automatic in Options (Video), or set \"world_renderer\" to \"auto\" in settings.json. " +
            (ownDevice ? "Or keep the GPU renderer and set \"graphics_backend\" to \"fna\". " : "") + "ClassicUO will close.";

        /// <summary>Call after every present: FNA3D drops a failed submit silently, but SDL leaves the reason in SDL_GetError.
        /// A lost device enters the survive state.</summary>
        public static void AfterPresent()
        {
            if (_worldSetupError != null && !IsLost)
            {
                Shutdown(WorldSetupText(_worldSetupError, Client.Game?.GraphicsHost is { SharesFrame: true }), WorldSetupExitCode,
                    "the world renderer setup failed");

                return;
            }

            if (Surviving)
            {
                return; // a present raced the loss report in the same frame; nothing else is presented
            }

            if (_simulateAfter > 0)
            {
                SimulateLoss();
            }

            if (TakePendingFnaLoss())
            {
                return;
            }

            if (!IsLost)
            {
                byte* error = SDL_GetError();

                if (error == null || *error == 0)
                {
                    return;
                }

                var text = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(error);

                if (!IsDeviceLostText(text))
                {
                    return;
                }

                Report("present", Encoding.UTF8.GetString(text));
            }

            if (!Surviving)
            {
                Shutdown(); // lost without surviving: only an FNA3D error does that, and it is already shutting down
            }
        }

        private static void SimulateLoss()
        {
            long now = Stopwatch.GetTimestamp();

            if (_simulateAt == 0)
            {
                _simulateAt = now + (long)(_simulateAfter * Stopwatch.Frequency);
            }
            else if (_simulateAt > 0 && now >= _simulateAt)
            {
                _simulateAt = -1;
                Log.Warn("CUO_SIMULATE_DEVICE_LOST: simulating a lost GPU device");
#if CUO_DEVTOOLS
                if (SimulateFnaCallbackLoss() || Client.Game?.Gfx?.SimulateLoss() == true)
                {
                    return;
                }
#endif
                SDL.SDL_SetError("vkQueueSubmit VK_ERROR_DEVICE_LOST (simulated)");
            }
        }

#if CUO_DEVTOOLS
        // CUO_SIMULATE_DEVICE_LOST_VIA=fna3d-d3d11 | fna3d-sdlgpu: the simulated loss arrives through FNA3D's error callback
        // instead of SDL_GetError: FnaErrorHook's installed callback is called through its native entry point with the text
        // FNA3D's D3D11 driver logs for a failed vertex buffer Map (survived from the next safe point) or SDL_GPU's driver logs
        // for a failed fence submit (save and exit 0xDEAD). FNA3D itself can't be made to log it without a real driver reset.
        private static bool SimulateFnaCallbackLoss()
        {
            string via = Environment.GetEnvironmentVariable("CUO_SIMULATE_DEVICE_LOST_VIA");
            string message = via switch
            {
                "fna3d-d3d11" => FnaLog.LostInD3D11Map,
                "fna3d-sdlgpu" => FnaLog.LostInSdlGpuSubmit,
                _ => null
            };

            if (message == null)
            {
                return false;
            }

            if (!FnaLog.ListensForLostDevice)
            {
                Log.Error($"CUO_SIMULATE_DEVICE_LOST_VIA={via}: the FNA3D error hook is not installed");
                return false;
            }

            Log.Warn($"CUO_SIMULATE_DEVICE_LOST_VIA={via}: FNA3D error callback (simulated): \"{message}\"");
            FnaLog.SimulateError(message);

            return true;
        }
#endif

        /// <summary>
        /// FnaErrorHook's survivable-loss handler. Runs inside FNA3D's native error callback on the thread of the failing call,
        /// so it only records the first message; <see cref="TakePendingFnaLoss"/> acts on it at the next safe point.
        /// </summary>
        internal static void RecordFnaLoss(string message) => Interlocked.CompareExchange(ref _pendingFnaLoss, message, null);

        /// <summary>FnaErrorHook recorded a lost device that no safe point has taken yet.</summary>
        public static bool FnaLossPending => Volatile.Read(ref _pendingFnaLoss) != null;

        /// <summary>
        /// Safe point (start of Update, after a present): a loss FnaErrorHook recorded enters the survive state as a lost
        /// device found after a present does. True when the session now survives.
        /// </summary>
        public static bool TakePendingFnaLoss()
        {
            if (Volatile.Read(ref _pendingFnaLoss) == null)
            {
                return false;
            }

            string message = Interlocked.Exchange(ref _pendingFnaLoss, null);

            if (message == null || _shuttingDown)
            {
                return false;
            }

            Report("FNA3D", message);

            return Surviving;
        }

        /// <summary>
        /// Safe point (start of Update, after a present): a loss that the backend itself noticed enters the survive state. Never
        /// with FNA, whose device cannot tell. True when the session now survives.
        /// </summary>
        public static bool TakeDeviceLoss(GfxDevice device)
        {
            if (device is not { IsLost: true } || IsLost || _shuttingDown)
            {
                return false;
            }

            Report("graphics backend", device.LostReason);

            return Surviving;
        }

        /// <summary>Marks the device lost and logs why; the session continues without drawing.</summary>
        public static void Report(string where, string sdlError)
        {
            if (IsLost)
            {
                return;
            }

            IsLost = true;
            Client.Game?.Gfx?.NoteLoss(sdlError); // our own backends then make no call to the driver any more
            Log.Error($"GPU device lost ({where}): {sdlError}. The graphics driver reset; ClassicUO stops drawing and stays connected. Close the window to log out.");
            EnterSurvive();
        }

        // No GPU call from here on: no teardown of the dead device either (it may hang). GameController skips draw and
        // present, the texture uploads that run outside a draw check ClassicUO.Renderer.GpuSuspend, and closing the window
        // exits without the device dispose (ExitAfterSurvive).
        private static void EnterSurvive()
        {
            Surviving = true;
            ClassicUO.Renderer.GpuSuspend.Enter();
            _surviveStart = Stopwatch.GetTimestamp();
            _nextStatus = _surviveStart + StatusIntervalTicks();
            _uploadEpochAtLoss = ClassicUO.Renderer.TextureUploads.Epoch;
            _bufferUploadsAtLoss = ClassicUO.Renderer.GpuSuspend.BufferUploads;
            _drawsWhileSurviving = 0;
            _titleConnected = null;
        }

        /// <summary>
        /// There is a new device: drawing resumes. Clears the survive state
        /// and the upload gate; the caller restores the window title (GameController.SetWindowTitle) and draws the next frame.
        /// </summary>
        internal static void OnDeviceRecreated()
        {
            if (!Surviving)
            {
                return;
            }

            Log.Info($"[device-lost] device recreated after {(Stopwatch.GetTimestamp() - _surviveStart) * 1000 / Stopwatch.Frequency} ms: drawing resumes");
            Surviving = false;
            IsLost = false;
            ClassicUO.Renderer.GpuSuspend.Exit();
            _titleConnected = null;
        }

        /// <summary>Tests only: back to a live device (the state is process-wide).</summary>
        internal static void ResetForTests()
        {
            Volatile.Write(ref _pendingFnaLoss, null);
            IsLost = false;
            Surviving = false;
            ClassicUO.Renderer.GpuSuspend.Exit();
            _titleConnected = null;
            _drawsWhileSurviving = 0;
        }

        /// <summary>Counts a Draw that ran while surviving (the live check expects none).</summary>
        internal static void NoteDrawWhileSurviving() => _drawsWhileSurviving++;

        /// <summary>
        /// Once per Update while surviving: the window title says the device is lost and whether the session is still
        /// connected, and whether a new device is tried (the title is set only when that changes), and a status line is logged every
        /// <see cref="DeviceLostRule.StatusIntervalMs"/>. Returns the title to show when it changed, else null.
        /// </summary>
        internal static string SurviveUpdate(bool connected, DeviceRetry retry = DeviceRetry.None)
        {
            string title = null;

            if (_titleConnected != connected || _titleRetry != retry)
            {
                bool first = _titleConnected == null;
                (_titleConnected, _titleRetry) = (connected, retry);
                title = DeviceLostRule.Title(connected, retry);
                Log.Warn($"[device-lost] {title}");

                if (first)
                {
                    LogStatus(connected);
                }
            }

            long now = Stopwatch.GetTimestamp();

            if (now >= _nextStatus)
            {
                _nextStatus = now + StatusIntervalTicks();
                LogStatus(connected);
            }

            return title;
        }

        private static void LogStatus(bool connected)
        {
            long now = Stopwatch.GetTimestamp();
            using var p = Process.GetCurrentProcess();
            Log.Warn($"[device-lost] surviving {(now - _surviveStart) / Stopwatch.Frequency} s: connected {connected}, private bytes {p.PrivateMemorySize64 >> 20} MiB, " +
                $"managed {GC.GetTotalMemory(false) >> 20} MiB, draws {_drawsWhileSurviving}, texture uploads {ClassicUO.Renderer.TextureUploads.Epoch - _uploadEpochAtLoss}, " +
                $"buffer uploads {ClassicUO.Renderer.GpuSuspend.BufferUploads - _bufferUploadsAtLoss}, " +
                $"uploads skipped {ClassicUO.Renderer.GpuSuspend.SkippedUploads}");
        }

        private static long StatusIntervalTicks()
        {
            long ms = DeviceLostRule.StatusIntervalMs;
#if CUO_DEVTOOLS
            // CUO_DEVICE_LOST_STATUS_MS: a shorter status interval for the live survive check (with CUO_SIMULATE_DEVICE_LOST)
            if (long.TryParse(Environment.GetEnvironmentVariable("CUO_DEVICE_LOST_STATUS_MS"), out long env) && env > 0)
            {
                ms = env;
            }
#endif
            return ms * Stopwatch.Frequency / 1000;
        }

        /// <summary>
        /// Window close while surviving (GameController.Exiting, after the scene logged out): saves what Unload saves
        /// and exits with code 0, without Unload's texture disposal and the device dispose, which may wait on the lost
        /// device.
        /// </summary>
        internal static void ExitAfterSurvive()
        {
            _shuttingDown = true;

            try
            {
                Client.Game?.SaveSettingsOnDeviceLost();
            }
            catch (Exception ex)
            {
                Log.Error($"Saving settings after the GPU device was lost failed: {ex}");
            }

            Log.Warn($"[device-lost] window closed after {(Stopwatch.GetTimestamp() - _surviveStart) / Stopwatch.Frequency} s without drawing: logged out, exiting without the GPU teardown.");
            Environment.Exit(0);
        }

        /// <summary>FNALoggerEXT.LogError hook, for every FNA3D error FnaErrorHook does not survive. FNA throws from the native
        /// callback after this returns, which NativeAOT turns into a fail-fast, so for a lost device this exits instead of
        /// returning.</summary>
        public static void OnFnaError(string message)
        {
            Log.Error($"FNA: {message}");

            if (_shuttingDown)
            {
                return;
            }

            if (IsLost || FnaLossPending || IsDeviceLostText(Encoding.UTF8.GetBytes(message)))
            {
                // FNA throws from its native callback after this returns (fail-fast), so this loss can't be survived
                Log.Error("[device-lost] FNA3D failed on the lost device; FNA throws after its error callback, so ClassicUO saves and exits instead of surviving.");

                if (!IsLost)
                {
                    IsLost = true;
                    Volatile.Write(ref _pendingFnaLoss, null);
                    Log.Error($"GPU device lost (FNA3D): {message}. The graphics driver reset; ClassicUO stops drawing and exits with code 0x{ExitCode:X}.");
                }

                Shutdown();
            }
        }

        /// <summary>Saves what a normal exit saves (no GPU teardown: FNA3D and SDL can't tear down a lost device cleanly),
        /// tells the user unless the run is automated, and exits with <see cref="ExitCode"/>.</summary>
        public static void Shutdown()
        {
            Shutdown("The graphics driver reset (GPU device lost). ClassicUO will close.", ExitCode, "the GPU device was lost");
        }

        private static void Shutdown(string userMessage, int exitCode, string why)
        {
            if (_shuttingDown)
            {
                return;
            }

            _shuttingDown = true;

            try
            {
                Client.Game?.SaveOnDeviceLost();
            }
            catch (Exception ex)
            {
                Log.Error($"Saving after {why} failed: {ex}");
            }

            if (!NobodyWatches)
            {
                SDL.SDL_ShowSimpleMessageBox(
                    SDL.SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR,
                    "ClassicUO",
                    userMessage,
                    IntPtr.Zero
                );
            }

            Log.Error($"Exiting after {why} (exit code 0x{exitCode:X}).");
            Environment.Exit(exitCode);
        }

        /// <summary>A message box would hold up this run: nobody closes it.</summary>
        internal static bool NobodyWatches => CUOEnviroment.NoMessageBox || DevBench.Enabled || HasBenchEnvironment();

        private static bool HasBenchEnvironment()
        {
            foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            {
                if (e.Key is string k && k.StartsWith("CUO_BENCH_", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(e.Value as string))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
