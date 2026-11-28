// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Assets;

namespace ClassicUO.Replay;

public static class ReplayFixtureBuilder
{
    public static ReplayFixtureSpec Describe(ReplayCaseId id, bool reverseInsertion = false)
    {
        ReplayAdmission.Require(id != null && id.Suite == "r01" && id.EffectList is "opaque" or "transparent", "R01 fixture identity");
        bool known = id.Scene is "same-tile" or "adjacent" or "x-wrap" or "ranks" or "behind" or "ahead" or
            "spectral" or "faded" or "effects-off" or "transparent-effect" or "shadow-clamp-low" or
            "shadow-clamp-high" or "cot-opaque" or "cot-hole" or "cot-faded-ring" or "strict-meshed" or "baked-alpha";
        ReplayAdmission.Require(known && id.Anchor == id.Key && id.Bracket == "" && id.Repeat == 1 &&
            id.X == 0 && id.Y == 0 && id.ZoomBits == 0x3f800000, "noncanonical R01 fixture identity");

        int count = id.Scene == "ranks" ? 7 : 2;
        var bodies = new ReplayFixtureBody[count];
        for (int i = 0; i < count; i++)
        {
            int dx = i == 1 && id.Scene is "adjacent" or "x-wrap" ? 1 : 0;
            sbyte z = i == 1 ? id.Scene == "behind" ? (sbyte)-1 : id.Scene == "ahead" ? (sbyte)1 : (sbyte)0 : (sbyte)0;
            bool spectral = i == 1 && id.Scene == "spectral";
            bool faded = i == 1 && id.Scene is "faded" or "baked-alpha";
            var material = spectral ? ReplayFixtureMaterial.Spectral : faded || id.Scene == "baked-alpha" ? ReplayFixtureMaterial.Alpha : ReplayFixtureMaterial.Opaque;
            var route = id.Scene == "strict-meshed" ? ReplayFixtureRoute.StrictMesh :
                id.Scene == "baked-alpha" ? ReplayFixtureRoute.BakedAlpha : spectral || faded ? ReplayFixtureRoute.Dynamic : ReplayFixtureRoute.Normal;
            int x = id.Scene == "adjacent" ? 94 : 95;
            bodies[i] = new(i, x + dx, 192 - x - dx, z, z, spectral ? (ushort)0x4001 : (ushort)(i + 2),
                faded ? (byte)178 : (byte)255, material, route, 0);
        }
        if (reverseInsertion) Array.Reverse(bodies);
        // Only the wrap witness moves the effect away from the tested body keys. Other layouts retain
        // the live fixture's coincident effect, with Z resolved from body 0's actual pack-derived priority.
        bool wrap = id.Scene == "x-wrap";
        ReplayFixtureEffect[] effects = id.Scene == "effects-off" ? Array.Empty<ReplayFixtureEffect>() :
            new[] { new ReplayFixtureEffect(0, wrap ? 93 : bodies[reverseInsertion ? count - 1 : 0].X,
                wrap ? 95 : bodies[reverseInsertion ? count - 1 : 0].Y, -2,
                id.EffectList == "transparent" ? (byte)178 : (byte)255, 0, wrap ? -1 : 0, 3) };
        ReplayFixtureEndpoint[] endpoints = id.Scene is "shadow-clamp-low" or "shadow-clamp-high" ?
            new[] { new ReplayFixtureEndpoint(id.Key + "/gpu-endpoint", id.Scene == "shadow-clamp-low" ? 1 : 0, true) } :
            Array.Empty<ReplayFixtureEndpoint>();
        return new ReplayFixtureSpec(id, bodies, effects, endpoints);
    }

    public static void ValidateArt(ReplayFixtureSpec spec, in ReplayFixtureArt art)
    {
        ReplayAdmission.Require(spec != null, "missing fixture declaration");
        ReplayAdmission.Require(art.Width > 0 && art.PixelHeight > 0 && art.TrimX >= 0 && art.TrimY >= 0 &&
            (long)art.TrimX + art.Width <= art.OriginalWidth && (long)art.TrimY + art.PixelHeight <= art.OriginalHeight,
            "missing/invalid trimmed pack art");
        ReplayAdmission.Require(art.SeasonGraphic.HasValue && art.Graphic == art.SeasonGraphic.Value && art.SeasonVisible,
            "fixture winter resolution missing, changed or invisible");
        ReplayAdmission.Require((art.Flags & TileFlag.Internal) == 0, "internal pack art");
        bool foliage = (art.Flags & TileFlag.Foliage) != 0;
        ReplayAdmission.Require(!foliage || (art.Flags & TileFlag.MultiMovable) != 0, "winter-ineligible foliage");
        bool translucent = (art.Flags & TileFlag.Translucent) != 0;
        if (spec.Case.Scene == "baked-alpha")
            ReplayAdmission.Require(translucent, "baked-alpha requires translucent pack art");
        else
            ReplayAdmission.Require(!translucent, "opaque control requires opaque pack art");
        if (spec.Case.Scene is "strict-meshed" or "baked-alpha")
            ReplayAdmission.Require((art.Flags & (TileFlag.Internal | TileFlag.Animation | TileFlag.Foliage)) == 0 &&
                !art.Tree && !art.Rock, "pack art is not strict mesh eligible");
        if (spec.CotEnabled)
            ReplayAdmission.Require(!foliage && !art.Tree && art.Height > 5, "ineligible CoT control");
        if (spec.Endpoints.Count != 0)
            ReplayAdmission.Require(foliage || art.Tree || art.Rock, "shadow control lacks shadow-eligible art");
        if (spec.RequiresTrimmedOverlap)
            ReplayAdmission.Require(art.Width > 44, "trimmed art cannot cover the X95/96 anchor separation");
    }

    public static void ValidateMaterial(in ReplayFixtureBody body, in ReplayFixtureMaterialSample legacy, in ReplayFixtureMaterialSample gpu)
    {
        bool spectral = (body.Hue & 0x4000) != 0;
        ReplayAdmission.Require(spectral == (body.Material == ReplayFixtureMaterial.Spectral), "hue/material mismatch");
        ReplayAdmission.Require(legacy.Material == body.Material && gpu.Material == body.Material, "renderer material path mismatch");
        bool translucent = body.Material != ReplayFixtureMaterial.Opaque;
        ReplayAdmission.Require(body.Material is ReplayFixtureMaterial.Opaque or ReplayFixtureMaterial.Alpha or ReplayFixtureMaterial.Spectral,
            "unknown material");
        var blend = translucent ? ReplayFixtureBlend.Premultiplied : ReplayFixtureBlend.Opaque;
        // Legacy non-effect statics write depth even with fractional alpha. GPU alpha/spectral does not.
        // Preserve both raw observations for the separate write-history diagnostic; do not normalize them.
        ReplayAdmission.Require(legacy.Blend == blend && gpu.Blend == blend && legacy.DepthWrite &&
            gpu.DepthWrite != translucent, "unsupported per-arm material blend/depth state");
        if (body.Route is ReplayFixtureRoute.StrictMesh or ReplayFixtureRoute.BakedAlpha)
            ReplayAdmission.Require(legacy.Mesh && gpu.Mesh, "required mesh/bake route missing");
        if (body.Route == ReplayFixtureRoute.Dynamic)
            ReplayAdmission.Require(!legacy.Mesh && !gpu.Mesh, "dynamic control used a mesh path");
        if (body.RequiresGpuReplacement)
            ReplayAdmission.Require(gpu.GpuReplacement, "dynamic body did not replace its baked source");
    }

    /// <summary>Masks must already be rasterized after trim/zoom into the same scored pixel rectangle.
    /// All four body masks must share a scored coordinate; independent per-arm overlaps are insufficient.</summary>
    public static void ValidateOverlap(ReadOnlySpan<byte> legacyA, ReadOnlySpan<byte> legacyB,
        ReadOnlySpan<byte> gpuA, ReadOnlySpan<byte> gpuB)
    {
        ReplayAdmission.Require(!legacyA.IsEmpty && legacyA.Length == legacyB.Length && legacyA.Length == gpuA.Length &&
            legacyA.Length == gpuB.Length, "coverage mask shape");
        for (int i = 0; i < legacyA.Length; i++)
            if (legacyA[i] != 0 && legacyB[i] != 0 && gpuA[i] != 0 && gpuB[i] != 0) return;
        ReplayAdmission.Require(false, "no shared covered pixel at scored zoom");
    }

    // Effective is the shader's testDepth, derived from the actual pass/mode/flags/routing state (T7/T8),
    // not merely the unchanged SpriteInstance.Depth copied to the submission buffer.
    public static void ValidateUnpromotedKey(uint original, uint submitted, uint effective) =>
        ReplayAdmission.Require(original == submitted && original == effective && (effective & 127) != 127,
            "late-body promotion masks X wrap");

    public static void ValidatePairedDepth(float legacy, float gpu) =>
        ReplayAdmission.Require(float.IsFinite(legacy) && float.IsFinite(gpu) && legacy > 0 && legacy < 1 &&
            gpu > 0 && gpu < 1, "paired clamp frame outside common projection range");

    public static void ValidateEndpoint(float endpoint, in ReplayFixtureEndpointSample sample)
    {
        ReplayAdmission.Require(endpoint is 0 or 1 && sample.BodyTestDepth == endpoint && sample.ClearDepth == 1 &&
            sample.StoredDepth == endpoint && sample.ShadowTestDepth == endpoint, "endpoint stored/test depths");
        ReplayAdmission.Require(sample.Alpha == 255 && sample.DepthWrite && sample.SharedCoveredPixels > 0,
            "endpoint requires opaque depth control and shared coverage");
        ReplayAdmission.Require(sample.BodyWrote == (endpoint == 0) && !sample.ShadowPassed, "endpoint strict depth invariant");
    }
}
#endif
