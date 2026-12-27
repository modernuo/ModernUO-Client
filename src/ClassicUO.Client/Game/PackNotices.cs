// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Game
{
    /// <summary>What the checks of the pack have to tell the player. Main thread only.</summary>
    internal static class PackNotices
    {
        /// <summary>The warning of the check at start (pack_signature=warn), null when there is none.</summary>
        public static string StartLine;
    }
}
