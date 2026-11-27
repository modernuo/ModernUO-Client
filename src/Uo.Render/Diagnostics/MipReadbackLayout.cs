#if MUOC_DEVTOOLS
using Uo.Pack;

namespace Uo.Render.Diagnostics;

public readonly record struct MipReadbackRegion(int Page, int Layer, int Mip, int Dimension, int Offset, int Bytes);

public static class MipReadbackLayout
{
    public static IEnumerable<MipReadbackRegion> Build(int[] logicalOf, int size, int mips, PixelFormat format)
    {
        if (size < 1 || mips < 1 || mips > 32) throw new ArgumentOutOfRangeException(nameof(mips));
        for (int layer = 0; layer < logicalOf.Length; layer++)
        {
            if (logicalOf[layer] < 0) continue;
            int offset = 0;
            for (int mip = 0; mip < mips; mip++)
            {
                int bytes = PageFormats.MipBytes(size, mip, format);
                yield return new(logicalOf[layer], layer, mip, Math.Max(1, size >> mip), offset, bytes);
                offset = checked(offset + bytes);
            }
        }
    }
}
#endif
