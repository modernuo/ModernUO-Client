// SPDX-License-Identifier: BSD-2-Clause
namespace ClassicUO.Assets;

public static class AnimationPhase
{
    /// <summary>Rotates an already selected canonical ordinal; owns no clock and never changes cadence.</summary>
    public static unsafe sbyte SelectOffset(in AnimDataFrame animation, int canonicalFrame, uint seed, sbyte fallback)
    {
        int count = animation.FrameCount;
        if (count is 0 or > 64 || (uint)canonicalFrame >= (uint)count) return fallback;
        int selected = (canonicalFrame + (int)(seed % (uint)count)) % count;
        fixed (sbyte* frames = animation.FrameData) return frames[selected];
    }
}
