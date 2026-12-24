// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Host
{
    /// <summary>The clock of a frame.</summary>
    /// <param name="Total">Since the start: the sum of all <paramref name="Elapsed"/>, so a stall that was cut short is not in it.</param>
    /// <param name="Elapsed">Since the last update.</param>
    public readonly record struct FrameTime(TimeSpan Total, TimeSpan Elapsed);
}
