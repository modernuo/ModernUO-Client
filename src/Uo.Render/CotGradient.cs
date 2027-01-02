using System;

namespace Uo.Render;

/// <summary>The host-side Gradient contract. The fragment curve and baked eligibility live in sprite.hlsl too.</summary>
public static class CotGradient
{
    public static bool Active(bool enabled, bool circle, int type) => enabled && circle && type == 1;

    public static bool Eligible(int z, int height, bool capable, int playerZ5)
        => z > playerZ5 - height && (z <= playerZ5 || capable);

    /// <summary>What is left of a floor inside the circle (both types): it stays faintly visible.</summary>
    public const float FloorAlpha = 102f / 255f;

    /// <summary>Floors up to this far above the player's z + 5 stay faint; higher ones would cover the player and vanish.</summary>
    public const int FloorAbove = 10;

    /// <summary>The floor the player stands on lies less than this far below the player's z + 5.</summary>
    public const int FloorBelow = 10;

    /// <summary>Tiledata of a floor: a flat walkable surface of the background (boards, pavers, rugs); not tables, stairs or roofs.</summary>
    public static bool IsFloor(ulong flags, int height)
        => height <= 1 && (flags & (TileFlags.Background | TileFlags.Surface | TileFlags.Roof | TileFlags.Wall | Impassable)) == (TileFlags.Background | TileFlags.Surface);

    const ulong Impassable = 0x40;

    public static bool FaintFloor(int z, int playerZ5) => z <= playerZ5 + FloorAbove;
    public static bool StandingFloor(int z, int playerZ5) => z > playerZ5 - FloorBelow && z <= playerZ5;

    public static bool BakedEligible(in SpriteInstance inst, int playerZ5, int maxZ, bool hideRoofs, bool gradient, bool standingFloor = false)
    {
        if ((inst.Flags & (SpriteInstance.FlagZTest | SpriteInstance.FlagStretch | SpriteInstance.FlagLit)) != SpriteInstance.FlagZTest)
            return false;
        uint bits = inst.Corners >> 16 & 0xFF;
        int z = (sbyte)inst.Corners;
        if ((bits & SpriteInstance.ZLand) != 0) return false;
        if (gradient ? z >= maxZ || hideRoofs && (bits & SpriteInstance.ZRoof) != 0 : (bits & SpriteInstance.ZNoCot) != 0)
            return false;
        return Eligible(z, (int)(inst.Corners >> 8 & 0xFF), (bits & SpriteInstance.ZCotCapable) != 0, playerZ5)
            || standingFloor && (inst.Corners >> 16 & SpriteInstance.ZFloor) != 0 && StandingFloor(z, playerZ5);
    }

    public static byte Alpha(float x, float y, float cx, float cy, float radius, bool gradient)
    {
        if (!gradient || radius <= 0) return 255;
        float dx = x - cx, dy = y - cy;
        float distSq = dx * dx + dy * dy;
        if (distSq >= radius * radius) return 255;
        float r = (float)Math.Sqrt(distSq / (radius * radius));
        return (byte)(r * r * r * 255f);
    }

    public static int BaseAlpha(int alpha, bool eligible) => eligible ? 255 : alpha;
    public static int DynamicAlpha(int alpha, bool eligible, bool customTransparent, bool preview)
    {
        int value = customTransparent ? 192 : BaseAlpha(alpha, eligible);
        return preview ? (value + 1) / 2 : value;
    }

    public static int PassMask(in SpriteInstance inst, bool gradientEligible)
        => Translucent(inst, gradientEligible) ? 2 : gradientEligible ? 3 : 1;

    public static bool Translucent(in SpriteInstance inst, bool gradientEligible)
        => BaseAlpha(inst.Alpha, gradientEligible && (inst.Flags & SpriteInstance.FlagZTest) != 0) < 255
        || inst.Mode is HueMode.Spectral or HueMode.Shadow || inst.Blend != InstanceBlend.Normal;
}
