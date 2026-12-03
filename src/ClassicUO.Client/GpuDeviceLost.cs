// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using SDL3;

namespace ClassicUO
{
    // A driver reset (TDR) loses the GPU device. SDL_GPU can't recover from that, and its Vulkan backend leaks every
    // failed submit (the command buffer and everything it references), so a client that keeps drawing runs away on
    // memory within seconds. FNA3D's SDL_GPU driver ignores failed submits and swapchain acquires, so the only signal
    // is SDL's error text. On the first sign of a lost device we stop drawing, save what a normal exit saves and exit
    // with ExitCode. With device_lost_survive on (DeviceLostRule) the session continues instead: nothing is drawn, presented
    // or uploaded, and network, world updates, audio and input keep running until the user closes the window. Recreating
    // the device (B1/B2) would resume drawing through OnDeviceRecreated.
    internal static unsafe partial class GpuDeviceLost
    {
        /// <summary>Process exit code after a lost GPU device (tools/fps-test/run-fps-test.ps1 recognises it).</summary>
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

        // CUO_DEVICE_LOST_NOEXIT=1: keep running after the loss and log frames and private bytes (to study SDL's leak)
        private static readonly bool _noExit = Environment.GetEnvironmentVariable("CUO_DEVICE_LOST_NOEXIT") == "1";
        private static bool _shuttingDown;
        private static long _lostFrames, _lostStart, _nextDiag;

        // CUO_SIMULATE_DEVICE_LOST=<seconds>: that long after the first present, put Vulkan's device-lost error text into
        // SDL_GetError, as a failed submit does. Tests this handler without a real driver reset (which needs admin).
        private static readonly double _simulateAfter = double.TryParse(Environment.GetEnvironmentVariable("CUO_SIMULATE_DEVICE_LOST"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 0;
        private static long _simulateAt;

        public static bool IsLost { get; private set; }

        /// <summary>device_lost_survive: the device is lost and the session continues without drawing.</summary>
        public static bool Surviving { get; private set; }

        private static long _surviveStart, _nextStatus;
        private static int _uploadEpochAtLoss;
        private static long _bufferUploadsAtLoss;
        private static long _drawsWhileSurviving;
        private static bool? _titleConnected;

        [LibraryImport("SDL3")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte* SDL_GetError();

        /// <summary>SDL's error texts for a lost device: Vulkan VK_ERROR_DEVICE_LOST, D3D12 DXGI_ERROR_DEVICE_REMOVED/HUNG/RESET.</summary>
        public static bool IsDeviceLostText(ReadOnlySpan<byte> text) =>
            text.IndexOf("DEVICE_LOST"u8) >= 0 ||
            text.IndexOf("DEVICE_REMOVED"u8) >= 0 ||
            text.IndexOf("DEVICE_HUNG"u8) >= 0 ||
            text.IndexOf("DEVICE_RESET"u8) >= 0;

        /// <summary>Call after every present: FNA3D drops a failed submit silently, but SDL leaves the reason in SDL_GetError.
        /// Exits the process if the device is lost.</summary>
        public static void AfterPresent()
        {
            if (_worldSetupError != null && !IsLost)
            {
                Shutdown($"The GPU renderer you selected could not start.\n\nReason: {_worldSetupError}\n\nTo recover, set the renderer to Automatic in Options (Video), or set \"world_renderer\" to \"auto\" in settings.json. ClassicUO will close.", WorldSetupExitCode,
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

            if (Surviving)
            {
                return;
            }

            if (_noExit)
            {
                LogLeak();

                return;
            }

            Shutdown();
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
                SDL.SDL_SetError("vkQueueSubmit VK_ERROR_DEVICE_LOST (simulated)");
            }
        }

        private static void LogLeak()
        {
            long now = Stopwatch.GetTimestamp();

            if (_lostFrames++ == 0)
            {
                _lostStart = now;
            }

            if (now >= _nextDiag)
            {
                _nextDiag = now + Stopwatch.Frequency / 4;
                using var p = Process.GetCurrentProcess();
                Log.Warn($"[device-lost] {_lostFrames} frames in {(now - _lostStart) * 1000 / Stopwatch.Frequency} ms since the loss; private bytes {p.PrivateMemorySize64 >> 20} MiB");
            }
        }

        /// <summary>Marks the device lost and logs why; the process exits at the end of the frame, or with device_lost_survive
        /// the session continues without drawing.</summary>
        public static void Report(string where, string sdlError)
        {
            if (IsLost)
            {
                return;
            }

            IsLost = true;

            if (DeviceLostRule.OnLoss(Settings.GlobalSettings?.DeviceLostSurvive ?? false, _noExit) == DeviceLostAction.Survive)
            {
                Log.Error($"GPU device lost ({where}): {sdlError}. The graphics driver reset; device_lost_survive: ClassicUO stops drawing and stays connected. Close the window to log out.");
                EnterSurvive();

                return;
            }

            Log.Error($"GPU device lost ({where}): {sdlError}. The graphics driver reset; ClassicUO stops drawing and exits with code 0x{ExitCode:X}.");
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
        /// B1/B2 hook (not called yet): a recreated device and rebuilt GPU resources resume drawing. Clears the survive state
        /// and the upload gate; the caller restores the window title (GameController.SetWindowTitle) and draws the next frame.
        /// </summary>
        internal static void OnDeviceRecreated()
        {
            if (!Surviving)
            {
                return;
            }

            Log.Info($"[device-lost] device recreated after {(Stopwatch.GetTimestamp() - _surviveStart) / Stopwatch.Frequency} s: drawing resumes");
            Surviving = false;
            IsLost = false;
            ClassicUO.Renderer.GpuSuspend.Exit();
            _titleConnected = null;
        }

        /// <summary>Tests only: back to a live device (the state is process-wide).</summary>
        internal static void ResetForTests()
        {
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
        /// connected (the title is set only when that changes), and a status line is logged every
        /// <see cref="DeviceLostRule.StatusIntervalMs"/>. Returns the title to show when it changed, else null.
        /// </summary>
        internal static string SurviveUpdate(bool connected)
        {
            string title = null;

            if (_titleConnected != connected)
            {
                bool first = _titleConnected == null;
                _titleConnected = connected;
                title = DeviceLostRule.Title(connected);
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
        /// Window close while surviving (GameController.OnExiting, after the scene logged out): saves what UnloadContent saves
        /// and exits with code 0, without UnloadContent's texture disposal and the device dispose, which may wait on the lost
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

        /// <summary>FNALoggerEXT.LogError hook. FNA throws from the native callback after this returns, which NativeAOT turns
        /// into a fail-fast, so for a lost device this exits instead of returning.</summary>
        public static void OnFnaError(string message)
        {
            Log.Error($"FNA: {message}");

            if (_shuttingDown)
            {
                return;
            }

            bool surviveSwitch = Surviving || (Settings.GlobalSettings?.DeviceLostSurvive ?? false);

            if (DeviceLostRule.OnFnaError(surviveSwitch, _noExit) == DeviceLostAction.KeepDrawing)
            {
                return;
            }

            if (IsLost || IsDeviceLostText(Encoding.UTF8.GetBytes(message)))
            {
                if (surviveSwitch)
                {
                    // FNA throws from its native callback after this returns (fail-fast), so this loss can't be survived
                    Log.Error("[device-lost] FNA3D failed on the lost device; FNA throws after its error callback, so ClassicUO saves and exits instead of surviving.");
                }

                if (!IsLost)
                {
                    IsLost = true;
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

            if (!CUOEnviroment.NoMessageBox && !DevBench.Enabled && !HasBenchEnvironment())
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
