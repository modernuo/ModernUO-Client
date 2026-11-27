// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using Uo.Render;

namespace ClassicUO.Game;

internal static class GpuShadowSource
{
    internal static bool On => Settings.GlobalSettings?.GpuShadowSourceParity == true;

    internal static void Apply(ref SpriteInstance instance, int x, int y, int width, int height, int trimX, int trimY)
    {
        bool enabled = On;
#if CUO_DEVTOOLS
        ClassicUO.Rendering.Diagnostics.GpuShadowSourceCheck.Observe(in instance, x, y, width, height, trimX, trimY, enabled);
#endif
        if (enabled) instance = Create(in instance, x, y, width, height, trimX, trimY);
    }

    internal static SpriteInstance Create(in SpriteInstance old, int x, int y, int width, int height, int trimX, int trimY)
    {
        // gpu_shadow_source_parity: retain the full Legacy source quad, including odd half-pixels.
        // Its half-texel inset cannot be reconstructed from the cropped rectangle alone.
        if (width < 1 || width > 4095 || height < 1 || height > 4095 || trimX < 0 || trimY < 0 ||
            old.Width < 1 || old.Height < 1 || trimX + old.Width > width || trimY + old.Height > height)
            return old;

        var next = old;
        next.X = x;
        next.Y = y;
        next.Whf = SpriteInstance.PackWhf(width, height, old.Flags);
        // Shadows ignore hue. These three upper words hold four u12 crop values;
        // the lower words retain the page, palette and mode/alpha. Nonzero crop width tags the new layout.
        next.PageHue = (old.PageHue & 0xFFFFu) | (uint)old.Width << 16 | ((uint)old.Height & 15u) << 28;
        next.Corners = (old.Corners & 0xFFFFu) | ((uint)old.Height >> 4) << 16 | ((uint)trimX & 255u) << 24;
        next.Light = (old.Light & 0xFFFFu) | ((uint)trimX >> 8) << 16 | (uint)trimY << 20;
        return next;
    }
}
