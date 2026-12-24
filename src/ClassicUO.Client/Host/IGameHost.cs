// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Host
{
    /// <summary>Owns the window, the events and the loop, and calls an <see cref="IHostedGame"/>. Game thread.</summary>
    internal interface IGameHost : IDisposable
    {
        HostWindow Window { get; }

        /// <summary>The window has the focus.</summary>
        bool IsActive { get; }

        /// <summary>The system's cursor over the window.</summary>
        bool IsMouseVisible { get; set; }

        /// <summary>Until <see cref="Exit"/> or until the window is closed.</summary>
        void Run();

        /// <summary>One turn of <see cref="Run"/>.</summary>
        void RunFrame();

        /// <summary>From Update: no picture this turn.</summary>
        void SuppressDraw();

        /// <summary>From Update, once: gives the sound its next buffers.</summary>
        void ServeSound();

        /// <summary>Ends the loop after this turn, which draws no more.</summary>
        void Exit();
    }
}
