// SPDX-License-Identifier: BSD-2-Clause
using Uo.Pack;
using ClassicUO.Game.GameObjects;
using ClassicUO.Configuration;

namespace ClassicUO.Game.Data;

internal readonly record struct ResolvedItemVisual(ushort Graphic, bool Stack, StaticPixelPoint StackOffset);

/// <summary>Visual selection from original item identity; protocol amount, corpse and multi meaning stay canonical.</summary>
internal static class ItemVisualRules
{
    internal static bool LegacyCoin(ushort graphic) => graphic is 0x0EEA or 0x0EED or 0x0EF0;

    internal static bool NeedsAmount(in RenderFactResolver resolver, ushort graphic) =>
        resolver.Enabled && resolver.Metadata.ResolveItem(graphic).HasAmountVariants;

    internal static bool HasStackOffset(in RenderFactResolver resolver, ushort graphic) =>
        resolver.Enabled && resolver.Metadata.ResolveItem(graphic).HasStackOffset;

    internal static bool HasFieldAppearance(in RenderFactResolver resolver, ushort original, ushort drawn)
    {
        if (!resolver.Enabled) return false;
        var item = resolver.Metadata.ResolveItem(original);
        if (item.HasField || item.HasFieldReplacement) return true;
        var facts = resolver.Metadata.ResolveStatic(original, drawn, default);
        return ((facts.Fields | facts.ClearFields) & (StaticVisualFields.Field | StaticVisualFields.FieldReplacement)) != 0;
    }

    internal static bool HasPresentation(Item item)
    {
        var resolver = RenderFactResolver.Current;
        if (!resolver.Enabled || item.IsMulti || item.IsCorpse) return false;
        ushort original = item.Graphic;
        var facts = resolver.Metadata.ResolveItem(original);
        return (facts.Fields & (ItemVisualFields.AmountVariants | ItemVisualFields.StackOffset | ItemVisualFields.Field | ItemVisualFields.FieldReplacement)) != 0 ||
            HasFieldAppearance(resolver, original, item.WorldDisplayedGraphicOf(original));
    }

    internal static ushort DrawnBase(Item item, bool animated)
    {
        var resolver = RenderFactResolver.Current;
        ushort original = item.Graphic, drawn = item.WorldDisplayedGraphicOf(original);
        if (item.OnGround && ProfileManager.CurrentProfile?.FieldsType == 2 &&
            (animated || !item.IsMulti && HasFieldAppearance(resolver, original, drawn)) &&
            StaticFilters.FieldAppearance(item.IsMulti ? resolver.WithEnabled(false) : resolver, original, drawn, out var replacement))
            drawn = replacement.Graphic;
        return drawn;
    }

    internal static bool Animated(Item item, bool canonical)
    {
        if (canonical || !HasPresentation(item)) return canonical;
        ushort graphic = DrawnBase(item, canonical);
        return Client.Game.UO.FileManager.TileData.StaticData[graphic].IsAnimated;
    }

    internal static ResolvedItemVisual Resolve(in RenderFactResolver resolver, ushort original, ushort amount,
        bool multi, ushort multiGraphic, bool stackable)
    {
        bool coin = LegacyCoin(original);
        ushort graphic = coin ? (ushort)(original + (amount > 5 ? 2 : amount > 1 ? 1 : 0)) : multi ? multiGraphic : original;
        bool stack = !multi && !coin && original != 0x2006 && amount > 1 && stackable;
        var offset = new StaticPixelPoint(-5, -5);
        if (resolver.Enabled && !multi && original != 0x2006)
        {
            var facts = resolver.Metadata.ResolveItem(original);
            if (facts.HasAmountVariants)
            {
                graphic = facts.AmountVariants.Select(original, amount);
                stack = false;
            }
            if (facts.HasStackOffset) offset = facts.StackOffset;
        }
        var result = new ResolvedItemVisual(graphic, stack, offset);
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderItemVariantCheck.Observe(resolver, original, amount, multi, multiGraphic, stackable, result);
#endif
        return result;
    }
}
