// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Host
{
    /// <summary>What a host calls, in this order: Initialize, Load, then per turn Update, and unless that suppressed the picture
    /// BeginFrame, Draw and EndFrame; at the end Exiting and Unload. Game thread.</summary>
    internal interface IHostedGame
    {
        /// <summary>The window is there: makes the device and takes the input.</summary>
        void Initialize();

        /// <summary>Everything else that is needed for the first Update. If it fails, <see cref="Unload"/> is still called; after a
        /// failure in <see cref="Initialize"/> it is not.</summary>
        void Load();

        void Update(in FrameTime time);

        /// <summary>False: no picture this time, so neither <see cref="Draw"/> nor <see cref="EndFrame"/>.</summary>
        bool BeginFrame();
        void Draw(in FrameTime time);

        /// <summary>Presents.</summary>
        void EndFrame();

        /// <summary>The wait for the next event or deadline, at the end of a turn: after <see cref="EndFrame"/>, or after an Update
        /// that suppressed the picture. Not after a refused <see cref="BeginFrame"/>. Does nothing in the legacy loop.</summary>
        void Wait();

        /// <summary>The window got or lost the focus; <see cref="IGameHost.IsActive"/> already says so.</summary>
        void ActiveChanged(bool active);

        /// <summary>The loop has ended; window and device are still there.</summary>
        void Exiting();

        /// <summary>Saves the settings and ends the drawing, while the window is still there.</summary>
        void Unload();
    }
}
