// SPDX-License-Identifier: BSD-2-Clause

using static SDL3.SDL;

namespace ClassicUO
{
    public enum DeviceLostAction
    {
        /// <summary>Save what a normal exit saves and exit with GpuDeviceLost.ExitCode (0xDEAD).</summary>
        Exit,

        /// <summary>CUO_DEVICE_LOST_NOEXIT=1 (switch off): keep drawing on the dead device and log the leak.</summary>
        KeepDrawing,

        /// <summary>device_lost_survive: stop every GPU submission, keep the session (network, world, audio, input) running.</summary>
        Survive
    }

    /// <summary>
    /// device_lost_survive: the decisions GpuDeviceLost and GameController take after a lost GPU device, without SDL or FNA so
    /// they can be tested. Survive is step B0 of the recovery design (program-1201 gpu-device-recovery-design.md): the
    /// session stays logged in with nothing drawn; a later device recreation (B1/B2) resumes drawing through
    /// GpuDeviceLost.OnDeviceRecreated. Not an ECS path, so no CUO_*_CHECK checker: with the switch off the client exits as
    /// before.
    /// </summary>
    internal static class DeviceLostRule
    {
        /// <summary>Loop sleep (legacy loop) between Updates while surviving: about 60 Updates a second, packets still drained
        /// each Update.</summary>
        public const int SurviveSleepMs = 16;

        /// <summary>Status log interval while surviving.</summary>
        public const int StatusIntervalMs = 30_000;

        public const string ConnectedTitle = "Graphics device lost: still connected, close the window to log out";

        public const string DisconnectedTitle = "Graphics device lost: disconnected, close the window to exit";

        /// <summary>A lost device was detected (present, GPU world submit, copy retirement, art recovery, tie order).</summary>
        public static DeviceLostAction OnLoss(bool surviveSwitch, bool noExit)
            => surviveSwitch ? DeviceLostAction.Survive : noExit ? DeviceLostAction.KeepDrawing : DeviceLostAction.Exit;

        /// <summary>
        /// FNA3D logged an error (FNALoggerEXT.LogError) that names a lost device, or any error once the device is lost. FNA
        /// throws from the native callback after the hook returns, which ends the process (NativeAOT fail-fast), so surviving is
        /// not possible here: the client saves and exits. CUO_DEVICE_LOST_NOEXIT keeps its old behaviour (the hook returns).
        /// </summary>
        public static DeviceLostAction OnFnaError(bool surviveSwitch, bool noExit)
            => noExit && !surviveSwitch ? DeviceLostAction.KeepDrawing : DeviceLostAction.Exit;

        /// <summary>Window title while surviving (the only thing the user can still see).</summary>
        public static string Title(bool connected) => connected ? ConnectedTitle : DisconnectedTitle;

        /// <summary>
        /// Event filter: window events FNA turns into a back-buffer reset (a user resize) or a device reset (the window moving
        /// to another display) are dropped while surviving; both would call into the lost device and may hang.
        /// </summary>
        public static bool DropsEvent(bool surviving, uint type)
            => surviving && (type == (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED || type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED);

        /// <summary>
        /// A server disconnect with reconnect on: while surviving the client stays disconnected (the title says so) instead of
        /// logging in again invisibly and building a new scene on the lost device.
        /// </summary>
        public static bool AutoReconnects(bool reconnectSetting, bool surviving) => reconnectSetting && !surviving;

        /// <summary>
        /// The server finished a login (0x55): while surviving no GameScene is built on the lost device; the client
        /// disconnects instead and the title says so. Off: as before.
        /// </summary>
        public static bool StartsGameScene(bool surviving) => !surviving;

        /// <summary>Legacy loop sleep on a frame that skips draw.</summary>
        public static int IdleSleepMs(bool surviving, bool inactiveOrMinimized, bool throttle)
            => surviving ? SurviveSleepMs : inactiveOrMinimized && throttle ? 12 : 1;

        /// <summary>Window close while surviving: save and exit without the GPU teardown (UnloadContent's UO.Unload and the
        /// device dispose may wait on the lost device). Exit code 0, a normal logout.</summary>
        public static bool SkipsGpuTeardown(bool surviving) => surviving;
    }
}
