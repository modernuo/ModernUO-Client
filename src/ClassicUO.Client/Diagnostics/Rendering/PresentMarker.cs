#if CUO_DEVTOOLS
// CUO_PRESENT_MARKER=1 draws the frame number, the game time and the pacing in force as black and white cells in the window's
// top left corner. research/vblank-probe reads them from the desktop image at each refresh, which tells which frame a refresh
// really showed. Lifetime: retire with the mailbox pacing work (vsync_mailbox, present_rate_multiple).
using System;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.DevTools.Diagnostics.Rendering;

internal static class PresentMarker
{
    internal const int Cell = 4, Bits = 48;
    internal static readonly bool On = Environment.GetEnvironmentVariable("CUO_PRESENT_MARKER") == "1";

    // sync 8 | frame 16 | game ms 16 | mode 2, multiple 3, locked 1, moving 1, parity 1
    internal static ulong Encode(uint frame, uint ticks, int mode, int multiple, bool locked, bool moving)
    {
        ulong v = 0xB2UL << 40 | (ulong)(frame & 0xFFFF) << 24 | (ulong)(ticks & 0xFFFF) << 8 | (ulong)(mode & 3) << 6 | (ulong)(multiple & 7) << 3
            | (locked ? 4UL : 0) | (moving ? 2UL : 0);

        return v | (ulong)(System.Numerics.BitOperations.PopCount(v) & 1);
    }

    internal static void Draw(UltimaBatcher2D batcher, uint frame, uint ticks, int mode, int multiple, bool locked, bool moving)
    {
        ulong v = Encode(frame, ticks, mode, multiple, locked, moving);
        batcher.Begin();

        for (int i = 0; i < Bits; i++)
        {
            batcher.Draw(SolidColorTextureCache.GetTexture((v >> (Bits - 1 - i) & 1) != 0 ? Color.White : Color.Black),
                new Rectangle(i * Cell, 0, Cell, Cell), Vector3.UnitZ, 0f);
        }

        batcher.End();
    }
}
#endif
