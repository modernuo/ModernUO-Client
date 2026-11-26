using System;

namespace ClassicUO.Renderer
{
    public static class LandClipVertex
    {
#if CUO_DEVTOOLS
        public static bool Check;
        public static System.Action<bool> Checked;
#endif
        // Negative values distinguish world anchors from unmarked overlays/UI (TexCoord.z=0).
        // World tile sums are nonnegative; moving anchors can extend one tile beyond them.
        public static void Apply(ref UltimaBatcher2D.PositionNormalTextureColor4 v, float q0, float q1, float q2, float q3)
        {
#if CUO_DEVTOOLS
            var before = Check ? v : default;
#endif
            v.TextureCoordinate0.Z = -q0 - 2;
            v.TextureCoordinate1.Z = -q1 - 2;
            v.TextureCoordinate2.Z = -q2 - 2;
            v.TextureCoordinate3.Z = -q3 - 2;
#if CUO_DEVTOOLS
            if (Check)
            {
                var after = v;
                after.TextureCoordinate0.Z = before.TextureCoordinate0.Z;
                after.TextureCoordinate1.Z = before.TextureCoordinate1.Z;
                after.TextureCoordinate2.Z = before.TextureCoordinate2.Z;
                after.TextureCoordinate3.Z = before.TextureCoordinate3.Z;
                Checked?.Invoke(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in before, 1))
                    .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in after, 1))));
            }
#endif
        }
    }
}
