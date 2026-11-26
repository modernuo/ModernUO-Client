namespace Uo.Render;

/// <summary>Independent land visibility; never participates in the object depth key.</summary>
public static class LandSurface
{
    public const float Empty = -32768f;
    // 1/256 tile sum = 0.021484375 Z units. Covers float cancellation at map edges,
    // shared-triangle interpolation and D24 surface selection, without an ordering bias.
    public const float Epsilon = 1f / 256f;

    public static string InactiveReason(bool requested, bool geo, int samples, bool format) =>
        !requested ? "disabled" : geo ? "depth_model" : samples > 1 ? "MSAA" : !format ? "target format" : null;

    public static float AnchorQ(double worldAnchorY, double z, double cameraY = 0) =>
        (float)((worldAnchorY - cameraY + 22 + 4 * z) / 22);

    public static bool Visible(bool active, float surfaceQ, float anchorQ) =>
        !active || surfaceQ == Empty || surfaceQ <= anchorQ + Epsilon;

    public static bool IsLand(in SpriteInstance instance) => (instance.Flags & SpriteInstance.FlagZTest) != 0 &&
        ((instance.Flags & SpriteInstance.FlagStretch) != 0 || (instance.Corners >> 16 & SpriteInstance.ZLand) != 0);

    // The dynamic allocation is reserved before chunks; larger global indices can be baked scenery.
    public static bool IsDynamic(uint index, uint first, int count) => unchecked(index - first) < (uint)count;
}
