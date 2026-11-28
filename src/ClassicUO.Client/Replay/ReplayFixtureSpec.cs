// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System.Collections.Generic;
using ClassicUO.Assets;
using Uo.Replay;

namespace ClassicUO.Replay;

public enum ReplayFixtureMaterial : byte { Opaque, Spectral, Alpha }
public enum ReplayFixtureRoute : byte { Normal, Dynamic, StrictMesh, BakedAlpha }
// Effective colour operation, not the graphics API's blend-enable bit (Legacy enables AlphaBlend even for opaque sprites).
public enum ReplayFixtureBlend : byte { Opaque, Premultiplied }

// Ordinal is stable identity; list order is placement history, including reversed construction controls.
public readonly record struct ReplayFixtureBody(int Ordinal, int X, int Y, sbyte Z, short PriorityOffset,
    ushort Hue, byte Alpha, ReplayFixtureMaterial Material, ReplayFixtureRoute Route, byte Frame)
{
    public bool RequiresGpuReplacement => Route == ReplayFixtureRoute.Dynamic;
}
// With PriorityAnchorOrdinal >= 0, Z is relative to that body's pack-derived PriorityZ. Otherwise it is relative to fixture origin Z.
public readonly record struct ReplayFixtureEffect(int Ordinal, int X, int Y, sbyte Z, byte Alpha, byte Frame,
    int PriorityAnchorOrdinal, byte Blend);
public readonly record struct ReplayFixtureEndpoint(string EvidenceId, float WindowDepth, bool GpuOnly);

/// <summary>Authored declarations only. These do not bootstrap a world, select pack art, or certify a draw.</summary>
public sealed class ReplayFixtureSpec
{
    public const ushort Schema = 1;
    public ReplayCaseId Case { get; }
    public IReadOnlyList<ReplayFixtureBody> Bodies { get; }
    public IReadOnlyList<ReplayFixtureEffect> Effects { get; }
    public IReadOnlyList<ReplayFixtureEndpoint> Endpoints { get; }
    public ReplayFreezePolicy Freeze => ReplayFreezePolicy.All;
    public byte Season => 3; // Winter; authored shadow art must remain eligible without seasonal substitution.
    public bool Shadows => true;
    public bool StaticShadows => true;
    public bool BakeTranslucentAlpha => true;
    public bool CotEnabled => Case.Scene.StartsWith("cot-", System.StringComparison.Ordinal);
    public int CotType => 0;
    public int CotRadius => Case.Scene == "cot-opaque" ? 8 : Case.Scene == "cot-hole" ? 400 : 80;
    public int PairedDepthOffset => 0;
    public bool RequiresTrimmedOverlap => Case.Scene is "adjacent" or "x-wrap";
    public bool RequiresUnpromotedKeys => Case.Scene == "x-wrap";

    internal ReplayFixtureSpec(ReplayCaseId id, ReplayFixtureBody[] bodies, ReplayFixtureEffect[] effects,
        ReplayFixtureEndpoint[] endpoints)
    {
        Case = id;
        Bodies = System.Array.AsReadOnly(bodies);
        Effects = System.Array.AsReadOnly(effects);
        Endpoints = System.Array.AsReadOnly(endpoints);
    }
}

/// <summary>Pack facts supplied by authoring/validation, never discovered by a live fallback search.
/// Width/Height and offsets describe trimmed art. SeasonGraphic is the actual resolved winter graphic.</summary>
public readonly record struct ReplayFixtureArt(ushort Graphic, TileFlag Flags, byte Height, bool Tree, bool Rock,
    int Width, int PixelHeight, int TrimX, int TrimY, int OriginalWidth, int OriginalHeight)
{
    public ushort? SeasonGraphic { get; init; }
    public bool SeasonVisible { get; init; }
}

// Adapters must derive these from actual material selection and device observations (T6/T7/T8).
public readonly record struct ReplayFixtureMaterialSample(ReplayFixtureMaterial Material, ReplayFixtureBlend Blend,
    bool DepthWrite, bool Mesh, bool GpuReplacement = false);
public readonly record struct ReplayFixtureEndpointSample(float BodyTestDepth, float ClearDepth,
    float StoredDepth, float ShadowTestDepth, bool BodyWrote, bool ShadowPassed, byte Alpha,
    bool DepthWrite, int SharedCoveredPixels);
#endif
