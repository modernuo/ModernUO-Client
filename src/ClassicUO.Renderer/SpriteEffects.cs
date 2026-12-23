// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Renderer
{
    /// <summary>The corners a sprite takes its texture from, swapped. The batcher uses the bits as an index.</summary>
    [Flags]
    public enum SpriteEffects : byte
    {
        None = 0,
        FlipHorizontally = 1,
        FlipVertically = 2
    }
}
