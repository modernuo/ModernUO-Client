// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics;

namespace ClassicUO.Loop
{
    /// <summary>What the present mode in force (vsync_mailbox) means for the fps cap and the Options menu.</summary>
    internal static class PresentModeRule
    {
        /// <summary>
        /// The Options menu's suffix to the VSync checkbox: players don't know the word "mailbox" (it stays in logs and
        /// diagnostics), so mailbox reads "VSync (True Triple Buffering)", to show that vsync on costs no raw performance; the
        /// normal vsync fallback and vsync off read plain "VSync".
        /// </summary>
        /// <summary>
        /// The fps cap's frame interval (ms) under the present mode: mailbox discards frames the display never shows, so a cap
        /// above the refresh rate only spends CPU and GPU; it is held to the display rate (owner, 2026-11-19). 0 (no cap) and
        /// normal vsync/immediate keep the interval.
        /// </summary>
        public static double CapInterval(double intervalMs, PresentModeKind mode, double displayHz)
            => mode == PresentModeKind.Mailbox && intervalMs > 0 && displayHz > 0 ? Math.Max(intervalMs, 1000.0 / displayHz) : intervalMs;

        public static string OptionsSuffix(PresentModeKind mode) => mode == PresentModeKind.Mailbox ? "(True Triple Buffering)" : string.Empty;
    }
}
