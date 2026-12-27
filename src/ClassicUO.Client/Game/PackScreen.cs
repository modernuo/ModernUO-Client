// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.UI.Gumps.Login;
using ClassicUO.Utility.Logging;
using SDL3;
using System;
using System.Threading;
using Uo.Pack;

namespace ClassicUO.Game
{
    /// <summary>Where the result of <see cref="PackFilesWatch"/> meets the running client: the main thread and the screens.</summary>
    internal static class PackScreen
    {
        private const ushort WarningHue = 0x0021;

        // held: SDL calls it later, from the main thread's event pump
        private static readonly SDL.SDL_MainThreadCallback Callback = RunPending;
        private static Action _pending;

        /// <summary>Queued by SDL for the main thread, so nothing looks for the result each frame. One action at a time.</summary>
        public static void Post(Action action)
        {
            _pending = action;

            if (!SDL.SDL_RunOnMainThread(Callback, IntPtr.Zero, false))
            {
                Log.Warn($"[pack] the result of the file check did not reach the client: {SDL.SDL_GetError()}");
            }
        }

        private static void RunPending(IntPtr userData)
        {
            try
            {
                Interlocked.Exchange(ref _pending, null)?.Invoke();
            }
            catch (Exception e)
            {
                // nothing may leave a callback that native code made
                Log.Error($"[pack] {e}");
            }
        }

        public static void Arrived(PackSignatureMode mode, PackFileReport report)
        {
            World world = Client.Game.UO.World;

            PackNotices.Arrived
            (
                mode,
                report,
                Client.Game.Scene is GameScene,
                text => GameActions.Print(world, text, WarningHue),
                text =>
                {
                    if (Client.Game.Scene is LoginScene)
                    {
                        UIManager.Add(new MessageBoxGump(world, 400, 200, text, null, true) { X = 120, Y = 100 });
                    }
                }
            );

            UIManager.GetGump<LoginGump>()?.ShowPackLine();
            Client.Game.NoteChange();
        }
    }
}
