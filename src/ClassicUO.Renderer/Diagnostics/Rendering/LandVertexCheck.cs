#if CUO_DEVTOOLS
// Checks that land visibility metadata changes only UV.z; CUO_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Renderer.Diagnostics.Rendering;

internal static class LandVertexCheck
{
    static readonly string Control = Environment.GetEnvironmentVariable("CUO_LAND_CLIP_CHECK");
    static readonly bool On = Control == "every" || int.TryParse(Control, out int n) && n > 0;
    static UltimaBatcher2D.PositionNormalTextureColor4 _before;
    static long _ordinal, _mismatches;

    [Conditional("CUO_DEVTOOLS")]
    internal static void Before(in UltimaBatcher2D.PositionNormalTextureColor4 value)
    {
        if (On) _before = value;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void After(in UltimaBatcher2D.PositionNormalTextureColor4 value)
    {
        if (!On) return;
        _ordinal++;
        int different = FirstDifference(_before, value);
        if (different >= 0 && ++_mismatches <= 20)
            Log.Warn($"[land-clip-check] path=Legacy/UV ordinal={_ordinal} byte={different} actual={Byte(value, different)} expected={Byte(_before, different)}");
    }

    internal static int FirstDifference(UltimaBatcher2D.PositionNormalTextureColor4 before, UltimaBatcher2D.PositionNormalTextureColor4 after)
    {
        after.TextureCoordinate0.Z = before.TextureCoordinate0.Z;
        after.TextureCoordinate1.Z = before.TextureCoordinate1.Z;
        after.TextureCoordinate2.Z = before.TextureCoordinate2.Z;
        after.TextureCoordinate3.Z = before.TextureCoordinate3.Z;
        var expected = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in before, 1));
        var actual = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in after, 1));
        for (int i = 0; i < expected.Length; i++) if (expected[i] != actual[i]) return i;
        return -1;
    }

    static byte Byte(UltimaBatcher2D.PositionNormalTextureColor4 value, int offset) =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in value, 1))[offset];
}
#endif
