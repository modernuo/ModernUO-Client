#if MUOC_DEVTOOLS
// TEMPORARY: retire with render_metadata's roof/CoT fallback after visual acceptance.
using System;
using System.Diagnostics;
using MUOC.DevTools;
using MUOC.Game.GameObjects;
using Uo.Pack;
using MUOC.Game.Data;

namespace MUOC.Rendering.Diagnostics;

internal static class RenderRoofMetadataCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("MUOC_RENDER_ROOF_CHECK") == "1";
    private static long _checks, _mismatches, _last;

    // Oracle input is replayed from admitted rows, never from the observed classification or queue.
    // Keep field selection independent of ResolveStatic/Overlay and the production roof adapter.
    internal static bool ReferenceRoof(GameObject source, bool canonical)
    {
        var facts = ReferenceFacts(source);
        return (facts.Fields & StaticVisualFields.RoofRole) != 0 ? facts.RoofRole == StaticRoofRole.RoofComponent : canonical;
    }

    internal static StaticVisualFacts ReferenceFacts(GameObject source)
    {
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || source is not (Static or Multi)) return default;
        ushort original = StaticRenderFacts.Original(source), drawn = StaticRenderFacts.Drawn(source);
        StaticVisualFacts result = default;
        foreach (var row in resolver.Metadata.Statics.Rows)
            if (row.Graphic == original && row.Context == RenderContext.World) Apply(row.Facts, ref result);
        if (drawn != original)
            foreach (var row in resolver.Metadata.Statics.Rows)
                if (row.Graphic == drawn && row.Context == RenderContext.World) Apply(row.Facts, ref result);
        var patches = source.World.Map?.RenderPlacementPatches;
        if (patches != null && patches.TryGetKey(source, out var key))
            foreach (var row in patches.Rows)
                if (row.Key == key && row.Context == RenderContext.World) Apply(row.Facts, ref result);
        return result;
    }

    private static void Apply(in StaticVisualFacts row, ref StaticVisualFacts result)
    {
        const StaticVisualFields mask = StaticVisualFields.RoofRole | StaticVisualFields.Cot | StaticVisualFields.CotExtent;
        var affected = (row.Fields | row.ClearFields) & mask;
        result = new()
        {
            Fields = (result.Fields & ~affected) | (row.Fields & mask),
            ClearFields = (result.ClearFields & ~affected) | (row.ClearFields & mask),
            RoofRole = (affected & StaticVisualFields.RoofRole) != 0 ? row.RoofRole : result.RoofRole,
            Cot = (affected & StaticVisualFields.Cot) != 0 ? row.Cot : result.Cot,
            CotExtent = (affected & StaticVisualFields.CotExtent) != 0 ? row.CotExtent : result.CotExtent
        };
    }

    internal static bool ReferenceRequiresView(GameObject source)
    {
        var facts = ReferenceFacts(source);
        return (facts.Fields | facts.ClearFields) != 0;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void ResetCreation(Static source) => source.CotCreationCapabilityForCheck = false;

    [Conditional("MUOC_DEVTOOLS")]
    internal static void CaptureCreation(GameObject source)
    {
        // Recompute from the creation tile, independently of the production capability cache.
        // Reused statics pass here again; ordinary season updates do not.
        bool capable = ReferenceCapability(source.Graphic);
        if (source is Static s) s.CotCreationCapabilityForCheck = capable;
        else if (source is Multi m) m.CotCreationCapabilityForCheck = capable;
    }

    private static bool ReferenceCapability(ushort graphic)
    {
        var data = MUOC.Client.Game.UO.FileManager.TileData.StaticData[graphic];
        return data.Height > 5 || data.Height == 0 || data.IsRoof || data.IsWall
            || data.IsSurface && (data.IsBackground || data.Height == 5);
    }

    private static bool ReferenceCurrentCapability(GameObject source)
    {
        if (source is Multi) return false; // not swapped
        // the alternate season art: the row's graphic is what the object is drawn with
        if (source.World.SeasonArt.Alternate && source is Static)
            foreach (var row in MUOC.Client.Game.UO.FileManager.Pack.RenderMetadata.Seasons.Rows)
                if (row.Kind == GraphicKind.Static && row.Graphic == StaticRenderFacts.Original(source) && row.Season == (byte)source.World.Season
                    && row.Facts.HasAlternateReplacement && row.Facts.AlternateReplacement == source.Graphic) return true;
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || !(MUOC.Client.Game.UO.FileManager.Pack?.RenderSeasonsPresent ?? false)) return false;
        ushort original = StaticRenderFacts.Original(source);
        foreach (var row in resolver.Metadata.Seasons.Rows)
            if (row.Kind == GraphicKind.Static && row.Graphic == original && row.Season == (byte)source.World.Season)
                return (row.Facts.Fields & SeasonVisualFields.Replacement) != 0;
        return false;
    }

    internal static bool ReferenceTransparent(GameObject source, int player)
    {
        var facts = ReferenceFacts(source);
        // Canonical-only histories retain the frozen creation-time capability cache.
        if (((facts.Fields | facts.ClearFields) & (StaticVisualFields.Cot | StaticVisualFields.CotExtent)) == 0)
            return source.TransparentTest(player);
        var data = MUOC.Client.Game.UO.FileManager.TileData.StaticData[source.Graphic];
        bool capable = ReferenceCurrentCapability(source) ? ReferenceCapability(source.Graphic) : source switch
        {
            Static s => s.CotCreationCapabilityForCheck,
            Multi m => m.CotCreationCapabilityForCheck,
            _ => false
        };
        int lower = source.Z, upper = lower + data.Height;
        if ((facts.Fields & StaticVisualFields.CotExtent) != 0)
        {
            lower = source.Z + facts.CotExtent.MinZ;
            upper = source.Z + facts.CotExtent.MaxZ;
        }
        return facts.Cot != CotOverride.Exempt && player < upper && (player >= lower || capable);
    }

    internal static bool RoofMatches(in StaticVisualFacts facts, bool fallback, bool actual)
        => actual == (!facts.Has(StaticVisualFields.RoofRole) ? fallback : (byte)facts.RoofRole == 1);

    internal static bool CotMatches(in StaticVisualFacts facts, int z, int player, int height, bool capable, bool actual)
    {
        int lower = z, upper = z + height;
        if ((facts.Fields & StaticVisualFields.CotExtent) != 0)
        {
            lower = z + facts.CotExtent.MinZ;
            upper = z + facts.CotExtent.MaxZ;
        }
        bool expected = facts.Cot != CotOverride.Exempt;
        if (player >= upper || player < lower && !capable) expected = false;
        return expected == actual;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void ObserveRoof(GameObject source, in StaticVisualFacts facts, bool fallback, bool actual)
    {
        if (On) Record(source, facts, ReferenceRoof(source, fallback) == actual, "roof");
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void ObserveCot(GameObject source, in StaticVisualFacts facts, int player, int height, bool capable, bool actual)
    {
        if (On) Record(source, facts, CotMatches(ReferenceFacts(source), source.Z, player, height, capable, actual), "cot");
    }

    private static void Record(GameObject source, in StaticVisualFacts facts, bool matches, string kind)
    {
        _checks++;
        if (!matches && ++_mismatches <= 16)
            Diag.Report("roof-metadata", $"kind={kind} graphic={source.Graphic} at={source.X},{source.Y},{source.Z} fields={facts.Fields} role={facts.RoofRole} extent={facts.CotExtent}");
        long now = Stopwatch.GetTimestamp();
        if (now - _last >= Stopwatch.Frequency * 5)
        {
            _last = now;
            Diag.Report("roof-metadata", $"enabled={MUOC.Configuration.Settings.GlobalSettings?.RenderMetadata ?? false} checks={_checks} mismatches={_mismatches}");
        }
    }
}
#endif
