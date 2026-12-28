// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics.Fna;
using static SDL3.SDL;

namespace ClassicUO
{
    /// <summary>
    /// The decisions GpuDeviceLost and GameController take after a lost GPU device, without SDL or FNA so they can be tested.
    /// Surviving is step B0 of the recovery design (program-1201 gpu-device-recovery-design.md): every GPU submission stops
    /// and the session (network, world, audio, input) stays logged in with nothing drawn; with device_recreate a new device
    /// (DeviceRecreateRule) resumes drawing through GpuDeviceLost.OnDeviceRecreated. A loss FNA3D reports from a call that returns cleanly
    /// (ClassicUO.Graphics.Fna.FnaErrorHook) is survived too; any other FNA3D error on the lost device still saves and exits
    /// with GpuDeviceLost.ExitCode (0xDEAD): FNA throws from its error callback.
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

        /// <summary>Window title while surviving (the only thing the user can still see).</summary>
        public static string Title(bool connected, DeviceRetry retry = DeviceRetry.None)
        {
            string state = connected ? "still connected" : "disconnected";

            return retry switch
            {
                DeviceRetry.Later => $"Graphics device lost: {state}, trying again every {DeviceRecreateRule.Pause.TotalSeconds:0} seconds. If the picture does not come back, restart the client",
                DeviceRetry.GivenUp => $"Graphics device lost too often: {state}, restart the client",
                _ => connected ? ConnectedTitle : DisconnectedTitle
            };
        }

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
        /// disconnects instead and the title says so.
        /// </summary>
        public static bool StartsGameScene(bool surviving) => !surviving;

        /// <summary>Legacy loop sleep on a frame that skips draw.</summary>
        public static int IdleSleepMs(bool surviving, bool inactiveOrMinimized, bool throttle)
            => surviving ? SurviveSleepMs : inactiveOrMinimized && throttle ? 12 : 1;

        /// <summary>Window close while surviving: save and exit without the GPU teardown (Unload's UO.Unload and the
        /// device dispose may wait on the lost device). Exit code 0, a normal logout.</summary>
        public static bool SkipsGpuTeardown(bool surviving) => surviving;

        /// <summary>
        /// An automated run (dev builds only) ends on a lost device with GpuDeviceLost.ExitCode instead of surviving; only
        /// interactive play survives. The harnesses detect a loss by that exit code, and a surviving client would measure or
        /// shoot frames that draw nothing, or hang to the harness timeout (bench2-000186: a -ecsdriver scene). A bench run
        /// (DevBench plan, go, spots, ui, pick or relog; CUO_FRAMESTATS alone is normal play) is named first, then a -ecsdriver
        /// script, then a CUO_NET_REPLAY replay.
        /// </summary>
        public static AutomatedRunEnd EndsAutomatedRun(bool surviving, bool benchAutomation, bool sessionDriver, bool netReplay)
        {
            if (!surviving)
            {
                return AutomatedRunEnd.None;
            }

            return benchAutomation ? AutomatedRunEnd.Bench
                : sessionDriver ? AutomatedRunEnd.SessionDriver
                : netReplay ? AutomatedRunEnd.NetReplay
                : AutomatedRunEnd.None;
        }
    }

    /// <summary>The automated run a lost device ends (DeviceLostRule.EndsAutomatedRun); None: the session survives.</summary>
    internal enum AutomatedRunEnd
    {
        None,
        Bench,
        SessionDriver,
        NetReplay
    }
}
