// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Uo.Replay;

namespace ClassicUO.Replay;

public enum ReplayPlaybackMode : byte { Exact, Parity }
public enum ReplayPixelPolicy : byte { Exact8, Round1 }
// Undeclared feature rewrites conservatively change world/traversal input.
public readonly record struct ReplayFeatureRewrite(ulong Sequence, ulong Mask, bool Enabled, bool ChangesInput = true);
public readonly record struct ReplayMapBlock(byte Facet, uint X, uint Y) : IComparable<ReplayMapBlock>
{
    public int CompareTo(ReplayMapBlock other)
    {
        int c = Facet.CompareTo(other.Facet);
        if (c == 0) c = Y.CompareTo(other.Y);
        return c == 0 ? X.CompareTo(other.X) : c;
    }
}
// Dimensions are in eight-tile CPU map blocks, inclusive origin/exclusive end.
public readonly record struct ReplayMapRegion(byte Facet, uint X, uint Y, uint Width, uint Height);
public sealed record ReplayCaseId(string Suite, string Scene, string EffectList, string Anchor, string Bracket,
    int Repeat, int X, int Y, uint ZoomBits)
{
    public string Key => Suite == "r01" ? $"r01/{Scene}/{EffectList}" : $"{Anchor}/{Bracket}";
    public ReplayPixelPolicy PixelPolicy => Suite == "r01" ? ReplayPixelPolicy.Exact8 : ReplayPixelPolicy.Round1;
    public ReplayPixelPolicy WitnessPolicy => ReplayPixelPolicy.Exact8;
}

public sealed record ReplaySceneSource(ReplayCaseId Case, SnapshotSelector Selector, string SourceReferenceSet,
    IReadOnlyList<ReplayTimelineEntry> Timeline);
public sealed record ReplaySceneVariant(ReplaySceneSource Source, SnapshotSelector Selector, ReplayVariantPolicy Policy)
{
    public string ReferenceKey
    {
        get
        {
            var fields = new List<string> { "reference-v1", Source.SourceReferenceSet, Source.Case.Key, Policy.ReferenceKey };
            foreach (var s in new[] { Source.Selector, Selector })
            {
                fields.Add(s.RecordingSha256);
                fields.Add(FormattableString.Invariant($"{s.Epoch}:{s.FrameId}:{s.LastSequence}:{(byte)s.Tier}:{(byte)s.FreezePolicy}"));
                fields.Add(s.CameraVariant); fields.Add(s.FeatureArm);
            }
            var encoded = new StringBuilder();
            foreach (string part in fields) encoded.Append(part.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(':').Append(part);
            return Convert.ToHexStringLower(SHA256.HashData(ReplayAdmission.StrictUtf8.GetBytes(encoded.ToString())));
        }
    }
}

/// <summary>Setup-time contract. Footprint is the segment-wide union of all views/tiers, never renderer demand.
/// Exact sources replay SemanticPublication entries from the verified timeline; normalized sources publish this
/// footprint at activation, in the returned order, preserving each pack block's original entry ordinals.</summary>
public sealed class ReplaySceneManifest
{
    public const ushort Schema = 1;
    private readonly ReplayHeader _header;
    private readonly ReplayMapBlock[] _footprint;
    public string RecordingSha256 { get; }
    public ReplayHeader Header => ReplayAdmission.CopyHeader(_header);
    public ReplaySceneManifest(ReplayHeader header, string recordingSha256, IReadOnlyList<ReplayMapBlock> footprint)
    {
        ReplayAdmission.RequireHash(recordingSha256);
        ReplayAdmission.ValidateInventories(header);
        ReplayAdmission.Require(footprint != null && footprint.Count > 0 && footprint.Count <= 1048576, "map footprint size");
        _header = ReplayAdmission.CopyHeader(header);
        RecordingSha256 = recordingSha256;
        _footprint = footprint.ToArray();
        for (int i = 0; i < _footprint.Length; i++)
        {
            var b = _footprint[i];
            var f = header.Facets.SingleOrDefault(f => f.Id == b.Facet);
            ReplayAdmission.Require(f != null && b.X < f.Width / 8 && b.Y < f.Height / 8 &&
                (i == 0 || _footprint[i-1].CompareTo(b) < 0), "invalid/duplicate/unsorted map footprint");
        }
    }
    public IReadOnlyList<ReplayMapBlock> PublicationFootprint(ReplayRenderer renderer)
    {
        ReplayAdmission.Require(Enum.IsDefined(renderer), "renderer");
        return Array.AsReadOnly(_footprint);
    }
    public void RequireCovered(ReplayMapBlock block) => ReplayAdmission.Require(Array.BinarySearch(_footprint,block) >= 0, "out-of-footprint world read/publication");
    public static ReplayMapBlock[] UnionFootprint(IEnumerable<ReplayMapRegion> allCameraTierRegions)
    {
        var blocks = new SortedSet<ReplayMapBlock>();
        foreach (var r in allCameraTierRegions)
        {
            ReplayAdmission.Require(r.Width > 0 && r.Height > 0 && (ulong)r.X + r.Width <= 8192 &&
                (ulong)r.Y + r.Height <= 8192 && (ulong)r.Width * r.Height <= 1048576, "map region bounds");
            for (uint y = r.Y; y < r.Y + r.Height; y++)
                for (uint x = r.X; x < r.X + r.Width; x++)
                {
                    blocks.Add(new(r.Facet,x,y));
                    ReplayAdmission.Require(blocks.Count <= 1048576, "map union overflow");
                }
        }
        ReplayAdmission.Require(blocks.Count > 0, "empty map union");
        return blocks.ToArray();
    }
    public static ReplayCaseId[] M1Cases()
    {
        var result = new List<ReplayCaseId>(124);
        string[] names = { "same-tile", "adjacent", "x-wrap", "ranks", "behind", "ahead", "spectral", "faded",
            "effects-off", "transparent-effect", "shadow-clamp-low", "shadow-clamp-high", "cot-opaque", "cot-hole",
            "cot-faded-ring", "strict-meshed", "baked-alpha" };
        foreach (string name in names)
            foreach (string list in new[] { "opaque", "transparent" })
                result.Add(new("r01", name,list,$"r01/{name}/{list}","",1,0,0,0x3f800000));
        foreach (string scene in new[] { "britain", "bank", "large", "mixed" })
            foreach (string zoom in new[] { "0.5", "1", "2.5" })
                for (int repeat = 1; repeat <= (scene == "mixed" ? 1 : 3); repeat++)
                    foreach (string bracket in new[] { "OFF1", "ON", "OFF2" })
                    {
                        int x = scene == "britain" ? 1495 : scene == "large" ? 5156 : 4462;
                        int y = scene == "britain" ? 1629 : scene == "large" ? 2150 : 1169;
                        uint bits = zoom == "0.5" ? 0x3f000000u : zoom == "1" ? 0x3f800000u : 0x40200000u;
                        result.Add(new("g2",scene,"off",$"g2/{scene}/z{zoom}/r{repeat}",bracket,repeat,x,y,bits));
                    }
        return result.ToArray();
    }
    public static void ValidateM1Cases(IEnumerable<ReplayCaseId> cases)
    {
        var expected = M1Cases().ToDictionary(c => c.Key,StringComparer.Ordinal);
        foreach (var c in cases)
            ReplayAdmission.Require(c != null && expected.Remove(c.Key,out var e) && e == c, "missing/duplicate/foreign case identity");
        ReplayAdmission.Require(expected.Count == 0, "missing required cases");
    }
    public static IReadOnlyList<ReplaySceneVariant> ExpandTiers(ReplaySceneSource source, ReplayVariantPolicy policy)
    {
        ReplayAdmission.ValidateSelector(source.Selector);
        ReplayAdmission.RequireUnicode(policy.Name); ReplayAdmission.RequireUnicode(policy.CameraVariant);
        ReplayAdmission.Require(policy.Mode == ReplayPlaybackMode.Parity && !string.IsNullOrWhiteSpace(source.SourceReferenceSet), "variant source/reference policy");
        foreach (var feature in policy.FeatureEvents)
            ReplayAdmission.Require(source.Timeline.Count(e => e.Sequence == feature.Sequence && e.Kind == ReplayEventKind.ClientAction) == 1,
                "feature rewrite missing from source action timeline");
        var result = new ReplaySceneVariant[3];
        for (int i = 0; i < 3; i++)
        {
            var p = policy with { Tier = (ReplayTier)i, CommonFeatures = Array.AsReadOnly(policy.CommonFeatures.ToArray()),
                FeatureEvents = Array.AsReadOnly(policy.FeatureEvents.ToArray()),
                PhaseB = source.Case.Suite == "g2" ? source.Case.Bracket == "ON" : policy.PhaseB };
            result[i] = new(source with { Timeline = Array.AsReadOnly(source.Timeline.ToArray()) },
                source.Selector with { Tier = (ReplayTier)i, CameraVariant = p.CameraVariant, FreezePolicy = p.FreezePolicy }, p);
        }
        return Array.AsReadOnly(result);
    }
    public void ValidateSources(IReadOnlyList<ReplaySceneSource> sources, bool requireFullM1,
        ReplayHeader runtimeIdentity, Func<ReplaySceneSource, Stream> openSource)
    {
        ValidateSourceDeclarations(sources, requireFullM1);
        ReplayAdmission.Require(openSource != null, "missing recording source");
        foreach (var source in sources)
        {
            using var stream = openSource(source);
            ReplayAdmission.ValidateSource(stream, source.Selector, runtimeIdentity, source.Timeline, 1, 1, this);
        }
    }
    internal void ValidateSourceDeclarations(IReadOnlyList<ReplaySceneSource> sources, bool requireFullM1)
    {
        ReplayAdmission.Require(sources != null && sources.Count > 0, "missing scene sources");
        if (requireFullM1) ValidateM1Cases(sources.Select(s => s.Case));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var expected = M1Cases().ToDictionary(c => c.Key, StringComparer.Ordinal);
        foreach (var source in sources)
        {
            ReplayAdmission.Require(source != null && expected.TryGetValue(source.Case.Key, out var id) && id == source.Case && keys.Add(source.Case.Key), "foreign/duplicate scene source");
            ReplayAdmission.ValidateSelector(source.Selector);
            ReplayAdmission.RequireUnicode(source.SourceReferenceSet);
            ReplayAdmission.Require(source.Selector.RecordingSha256 == RecordingSha256 && !string.IsNullOrWhiteSpace(source.SourceReferenceSet) &&
                source.Timeline != null && source.Timeline.Count > 0, "source recording/reference/timeline");
            ReplayAdmission.ValidateTimeline(source.Timeline, source.Timeline);
        }
        foreach (var group in sources.Where(s => s.Case.Suite == "g2").GroupBy(s => s.Case.Anchor))
        {
            var anchor = group.First();
            ReplayAdmission.Require(group.Count() == 3, "incomplete G2 bracket");
            foreach (var source in group)
                ReplayAdmission.Require(source.Selector == anchor.Selector && source.Timeline.SequenceEqual(anchor.Timeline) &&
                    source.SourceReferenceSet == anchor.SourceReferenceSet, "G2 bracket changed shared input anchor");
        }
    }
}

/// <summary>Immutable named transformation. Exact verification returns original payloads. A parity caller must
/// log/hash the returned event stream with ReplayTimelineEntry.Observe; it is a separate reference lineage.</summary>
public sealed record ReplayVariantPolicy(string Name, ReplayPlaybackMode Mode, ReplayTier Tier, ReplayRenderer Renderer,
    string CameraVariant, ReplayFreezePolicy FreezePolicy, ReplayGeometry Geometry, bool? PhaseB)
{
    // All values bind reference identity; the audited classification controls shared input identity.
    public IReadOnlyList<ReplaySetting> CommonFeatures { get; init; } = Array.Empty<ReplaySetting>();
    public IReadOnlyList<ReplayFeatureRewrite> FeatureEvents { get; init; } = Array.Empty<ReplayFeatureRewrite>();
    public string PairPolicyKey => PolicyHash("ARM");
    public string ReferenceKey => PolicyHash(Renderer.ToString());
    internal string InputKey => PolicyHash("INPUT", inputOnly: true);
    private string PolicyHash(string renderer, bool inputOnly = false)
    {
        var values = inputOnly
            ? new List<string> { "variant-input-v1", Mode.ToString(), Tier.ToString(), CameraVariant,
                ((byte)FreezePolicy).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Geometry == null ? "source" : FormattableString.Invariant($"{Geometry.CameraX},{Geometry.CameraY},{Geometry.CameraZ},{Geometry.Width},{Geometry.Height},{Geometry.ZoomBits:x8},{Geometry.DpiBits:x8}") }
            : new List<string> { "variant-v2",Name,Mode.ToString(),Tier.ToString(),renderer,CameraVariant,
            ((byte)FreezePolicy).ToString(System.Globalization.CultureInfo.InvariantCulture),PhaseB?.ToString() ?? "source",
            Geometry == null ? "source" : FormattableString.Invariant($"{Geometry.CameraX},{Geometry.CameraY},{Geometry.CameraZ},{Geometry.Width},{Geometry.Height},{Geometry.ZoomBits:x8},{Geometry.DpiBits:x8}"),
            "shadow-source-v1:Legacy=false,Gpu=true" };
        foreach (var s in CommonFeatures.Where(s => !inputOnly || ReplaySettingClassifications.Classify(s.Key) == ReplaySettingImpact.InputChanging).OrderBy(s=>s.Key,StringComparer.Ordinal))
            values.Add($"{s.Key.Length}:{s.Key}:{(byte)s.Type}:{s.Schema}:{s.Value.Length}:{s.Value}");
        foreach (var f in FeatureEvents.Where(f => !inputOnly || f.ChangesInput).OrderBy(f => f.Sequence))
            values.Add(FormattableString.Invariant($"feature-event:{f.Sequence}:{f.Mask}:{f.Enabled}:{f.ChangesInput}"));
        return Convert.ToHexStringLower(SHA256.HashData(ReplayAdmission.StrictUtf8.GetBytes(string.Join("\n",values))));
    }
    public ReplayEvent Transform(in ReplayEvent e, Span<byte> scratch, IReadOnlyList<ReplaySetting> settings = null)
    {
        if (Mode == ReplayPlaybackMode.Exact) return e;
        ReplayAdmission.Require(Mode == ReplayPlaybackMode.Parity, "playback mode");
        for (int i = 0; i < FeatureEvents.Count; i++)
            if (FeatureEvents[i].Sequence == e.Sequence) ReplayAdmission.Require(e.Kind == ReplayEventKind.ClientAction, "feature rewrite targets a non-action event");
        if (e.Kind == ReplayEventKind.ClientAction)
        {
            var a = e.ClientAction;
            ReadOnlySpan<byte> extension = e.ClientActionData;
            for (int i = 0; i < FeatureEvents.Count; i++)
            {
                var feature = FeatureEvents[i];
                if (feature.Sequence != e.Sequence) continue;
                ReplayAdmission.Require(a.Kind == ReplayActionKind.Feature && unchecked((ulong)a.A) == feature.Mask, "feature rewrite conflicts with source action");
                a = a with { B = feature.Enabled ? 1 : 0 };
            }
            switch (a.Kind)
            {
                case ReplayActionKind.Renderer: a = a with { A = (long)Renderer }; break;
                case ReplayActionKind.Tier: a = a with { A = (long)Tier }; break;
                case ReplayActionKind.Camera when Geometry != null:
                    a = a with { Subject = 0, A = Geometry.CameraX, B = Geometry.CameraY, C = Geometry.CameraZ }; break;
                case ReplayActionKind.Zoom when Geometry != null: a = a with { A = Geometry.ZoomBits }; break;
                case ReplayActionKind.Window when Geometry != null:
                    a = a with { Subject = Geometry.DpiBits, A = Geometry.Width, B = Geometry.Height, C = Geometry.Width, D = Geometry.Height };
                    Span<byte> viewport = scratch.Slice(56,16);
                    viewport.Clear();
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(viewport[8..],Geometry.Width);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(viewport[12..],Geometry.Height);
                    extension = viewport; break;
                case ReplayActionKind.Setting:
                    ReplayAdmission.Require(settings != null && a.Subject < settings.Count, "setting rewrite needs pinned header inventory");
                    var s = settings[(int)a.Subject];
                    if (s.Key == "world_renderer" || s.Key == "world_renderer_resolved")
                    {
                        a = a with { A = 0 }; extension = Renderer == ReplayRenderer.Gpu ? "gpu"u8 : "legacy"u8;
                    }
                    else
                    {
                        bool? enabled = null;
                        if (s.Key == "gpu_shadow_source_parity") enabled = Renderer == ReplayRenderer.Gpu;
                        else if (s.Key == "legacy_chunk_items" && PhaseB.HasValue) enabled = PhaseB.Value;
                        else
                        {
                            foreach (var row in ClassicUO.Configuration.GraphicsTiers.Rows)
                                if (row.Key == s.Key) enabled = row.ValueAt((ClassicUO.Configuration.QualityTier)Tier);
                            for (int i = 0; i < CommonFeatures.Count; i++)
                            {
                                var feature = CommonFeatures[i];
                                if (feature.Key != s.Key) continue;
                                ReplayAdmission.Require(feature.Type == ReplayValueType.Boolean, "unsupported transformed setting type");
                                enabled = feature.Value == "true";
                            }
                        }
                        if (enabled.HasValue)
                        {
                            ReplayAdmission.Require(s.Type == ReplayValueType.Boolean, "unsupported transformed setting type");
                            a = a with { A = enabled.Value ? 1 : 0 };
                        }
                    }
                    break;
            }
            int n = ReplayPayloads.ClientAction(scratch,a,extension);
            return new(e.Kind,e.Sequence,e.TimeUs,e.FrameId,e.Phase,scratch[..n],e.Schema,e.Optional);
        }
        if (e.Kind == ReplayEventKind.VisualControl && e.VisualControl.Kind is ReplayVisualKind.FreezeMobiles or ReplayVisualKind.FreezeStatics or ReplayVisualKind.FreezeEffects)
        {
            var v = e.VisualControl;
            var flag = v.Kind == ReplayVisualKind.FreezeMobiles ? ReplayFreezePolicy.Mobiles : v.Kind == ReplayVisualKind.FreezeStatics ? ReplayFreezePolicy.Statics : ReplayFreezePolicy.Effects;
            int n = ReplayPayloads.VisualControl(scratch,v.Kind,v.Serial,v.Generation,v.Flags,(FreezePolicy & flag) != 0 ? 1UL : 0UL,v.B);
            return new(e.Kind,e.Sequence,e.TimeUs,e.FrameId,e.Phase,scratch[..n],e.Schema,e.Optional);
        }
        return e;
    }
}
#endif
