// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics;

namespace ClassicUO.Host
{
    /// <summary>Owns the window, the events and the loop, and calls an <see cref="IHostedGame"/>. Game thread.</summary>
    internal interface IGameHost : IDisposable
    {
        HostWindow Window { get; }

        /// <summary>The backend on this window.</summary>
        GfxHost Graphics { get; }

        /// <summary>The window and the loop are ours (own_window), not those of FNA's game.</summary>
        bool OwnsWindow { get; }

        /// <summary>The high pixel density was asked for, and the window has it.</summary>
        bool HighDpi { get; }

        /// <summary>The window has the focus.</summary>
        bool IsActive { get; }

        /// <summary>The system's cursor over the window.</summary>
        bool IsMouseVisible { get; set; }

        /// <summary>Until <see cref="Exit"/> or until the window is closed.</summary>
        void Run();

        /// <summary>One turn of <see cref="Run"/>. Our host never waits in it.</summary>
        /// <returns>Whether the caller should call <see cref="IHostedGame.Wait"/> now. Never with FNA's game, which waits itself.</returns>
        bool RunFrame();

        /// <summary>From Update, after a loss: <see cref="GfxHost.Recreate"/> on a new window, which then takes the place of the old one.
        /// After a failure all is as before. Only if <see cref="GfxHost.CanRecreate"/>.</summary>
        bool RecreateGraphics(bool otherDriver, Action made, Func<GfxHost, string> more, out string reason) => throw new NotSupportedException();

        /// <summary>The end was asked for, and only this turn is finished.</summary>
        bool IsClosing => false;

        /// <summary>From Update: no picture this turn.</summary>
        void SuppressDraw();

        /// <summary>From Update, once: gives the sound its next buffers.</summary>
        void ServeSound();

        /// <summary>The window gets text from the keyboard as events.</summary>
        void StartTextInput();

        /// <summary>Ends the loop after this turn, which draws no more. Also from the event filter, so inside the event pump.</summary>
        void Exit();
    }
}
