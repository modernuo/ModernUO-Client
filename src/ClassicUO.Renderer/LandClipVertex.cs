using System;

namespace ClassicUO.Renderer
{
    public static class LandClipVertex
    {

        // Negative values distinguish world anchors from unmarked overlays/UI (TexCoord.z=0).
        // World tile sums are nonnegative; moving anchors can extend one tile beyond them.
        public static void Apply(ref UltimaBatcher2D.PositionNormalTextureColor4 v, float q0, float q1, float q2, float q3)
        {
#if CUO_DEVTOOLS
            Diagnostics.Rendering.LandVertexCheck.Before(in v);
#endif
            v.TextureCoordinate0.Z = -q0 - 2;
            v.TextureCoordinate1.Z = -q1 - 2;
            v.TextureCoordinate2.Z = -q2 - 2;
            v.TextureCoordinate3.Z = -q3 - 2;
#if CUO_DEVTOOLS
            Diagnostics.Rendering.LandVertexCheck.After(in v);
#endif
        }
    }
}
