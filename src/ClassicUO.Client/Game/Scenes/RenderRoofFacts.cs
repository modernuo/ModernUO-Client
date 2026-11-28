// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

/// <summary>Visual semantics only; tile height, player cutoffs and fade state remain engine inputs.</summary>
internal static class RenderRoofFacts
{
    internal static StaticVisualFacts For(GameObject source)
    {
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || source is not (Static or Multi)) return default;
        ushort original = StaticRenderFacts.Original(source), drawn = StaticRenderFacts.Drawn(source);
        var patches = source.World.Map?.RenderPlacementPatches;
        return patches != null && patches.TryGetKey(source, out var key)
            ? patches.Metadata.ResolveStatic(original, drawn, key)
            : resolver.Metadata.ResolveStatic(original, drawn, default);
    }

    internal static bool IsRoof(GameObject source, bool canonical)
    {
        var facts = For(source);
        bool result = facts.Has(StaticVisualFields.RoofRole) ? facts.RoofRole == StaticRoofRole.RoofComponent : canonical;
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ObserveRoof(source, facts, canonical, result);
#endif
        return result;
    }

    internal static bool IsCutoffCover(GameObject source, in StaticTiles data)
    {
        var facts = For(source);
        return facts.Has(StaticVisualFields.RoofRole) ? facts.RoofRole == StaticRoofRole.CutoffCover
            : ((ulong)data.Flags & 0x20004) == 0 && (!data.IsRoof || data.IsSurface);
    }

    internal static bool CotAllowed(GameObject source, bool canonical)
        => For(source).Cot switch { CotOverride.Eligible => true, CotOverride.Exempt => false, _ => canonical };

    internal static bool Transparent(GameObject source, int playerZ5, int height, bool capable)
    {
        var facts = For(source);
        int bottom = source.Z, top = bottom + height;
        if (facts.Has(StaticVisualFields.CotExtent))
        {
            bottom += facts.CotExtent.MinZ;
            top = source.Z + facts.CotExtent.MaxZ;
        }
        bool result = facts.Cot != CotOverride.Exempt && top > playerZ5 && (bottom <= playerZ5 || capable);
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ObserveCot(source, facts, playerZ5, height, capable, result);
#endif
        return result;
    }

    // Independent intervals/placement intent cannot be encoded in the baked z/height pair.
    // Reuse the shared CPU view in both renderers for these sparse render_metadata exceptions.
    internal static bool RequiresView(GameObject source)
    {
        var facts = For(source);
        return ((facts.Fields | facts.ClearFields) & (StaticVisualFields.RoofRole | StaticVisualFields.CotExtent | StaticVisualFields.Cot)) != 0;
    }

    internal static bool Connected(RenderGroupIndex index, GameObject anchor, GameObject candidate)
    {
        if (!RenderGroupFactResolver.Enabled(index) || anchor == null) return true;
        bool a = RenderGroupFactResolver.TryResolve(index, anchor, out var first),
            b = RenderGroupFactResolver.TryResolve(index, candidate, out var second);
        a &= first.Facts.Role == RenderGroupRole.Roof;
        b &= second.Facts.Role == RenderGroupRole.Roof;
        if (!a && !b) return true;
        return a && b && first.Group == second.Group;
    }
}
