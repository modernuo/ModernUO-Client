// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace Uo.Render;

/// <summary>The host-side Gradient contract. The fragment curve and baked eligibility live in sprite.hlsl too.</summary>
public static class CotGradient
{
    public static bool Active(bool enabled, bool gpu, bool circle, int type) => enabled && gpu && circle && type == 1;

    public static bool Eligible(int z, int height, bool capable, int playerZ5)
        => z > playerZ5 - height && (z <= playerZ5 || capable);

    public static bool BakedEligible(in SpriteInstance inst, int playerZ5, int maxZ, bool hideRoofs, bool gradient)
    {
        if ((inst.Flags & (SpriteInstance.FlagZTest | SpriteInstance.FlagStretch | SpriteInstance.FlagLit)) != SpriteInstance.FlagZTest)
            return false;
        uint bits = inst.Corners >> 16 & 0xFF;
        int z = (sbyte)inst.Corners;
        if ((bits & SpriteInstance.ZLand) != 0) return false;
        if (gradient ? z >= maxZ || hideRoofs && (bits & SpriteInstance.ZRoof) != 0 : (bits & SpriteInstance.ZNoCot) != 0)
            return false;
        return Eligible(z, (int)(inst.Corners >> 8 & 0xFF), (bits & SpriteInstance.ZCotCapable) != 0, playerZ5);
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
