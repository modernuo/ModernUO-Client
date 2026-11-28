#if CUO_DEVTOOLS
// Checks amount/stack visual selection; render_metadata / CUO_RENDER_ITEM_VARIANT_CHECK=1.
// TEMPORARY: retire with the legacy item selection after the switch's proving period.
using System;
using System.Diagnostics;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderItemVariantCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_ITEM_VARIANT_CHECK") == "1";
    private static long _checks, _mismatches, _summaryAt;

    internal static bool Different(in RenderFactResolver resolver, ushort original, ushort amount, bool multi,
        ushort multiGraphic, bool stackable, in ResolvedItemVisual actual)
    {
        bool coin = original == 0x0EEA || original == 0x0EED || original == 0x0EF0;
        ushort expected = original;
        if (coin && amount >= 6) expected += 2;
        else if (coin && amount >= 2) expected++;
        else if (!coin && multi) expected = multiGraphic;
        bool stack = !multi && !coin && original != 0x2006 && stackable && amount >= 2;
        var offset = new StaticPixelPoint(-5, -5);
        if (resolver.Enabled && !multi && original != 0x2006)
        {
            // Linear reference: independent of the production binary searches and variant selector.
            foreach (var row in resolver.Metadata.Items)
            {
                if (row.Graphic != original) continue;
                if (row.Facts.HasAmountVariants)
                {
                    expected = original;
                    foreach (var variant in row.Facts.AmountVariants.Entries)
                        if (variant.Minimum <= amount) expected = variant.Graphic;
                    stack = false;
                }
                if (row.Facts.HasStackOffset) offset = row.Facts.StackOffset;
                break;
            }
        }
        return actual.Graphic != expected || actual.Stack != stack || actual.StackOffset != offset;
    }

    internal static bool DifferentField(in RenderFactResolver resolver, ushort original, ushort drawn,
        bool present, in FieldReplacement actual)
    {
        bool worldIntent = false;
        if (resolver.Enabled)
            foreach (var row in resolver.Metadata.Statics.Rows)
                if (row.Context == RenderContext.World && (row.Graphic == original || row.Graphic == drawn) &&
                    ((row.Facts.Fields | row.Facts.ClearFields) & (StaticVisualFields.Field | StaticVisualFields.FieldReplacement)) != 0)
                    worldIntent = true;
        ushort legacyGraphic = worldIntent ? drawn : original;
        FieldVisualClass canonical = StaticFilters.LegacyIsFireField(legacyGraphic) ? FieldVisualClass.Fire :
            StaticFilters.LegacyIsParalyzeField(legacyGraphic) ? FieldVisualClass.Paralyze :
            StaticFilters.LegacyIsEnergyField(legacyGraphic) ? FieldVisualClass.Energy :
            StaticFilters.LegacyIsPoisonField(legacyGraphic) ? FieldVisualClass.Poison :
            StaticFilters.LegacyIsWallOfStone(legacyGraphic) ? FieldVisualClass.Stone : FieldVisualClass.None;
        var kind = canonical;
        var item = default(ItemVisualFacts);
        if (resolver.Enabled)
        {
            foreach (var row in resolver.Metadata.Items)
                if (row.Graphic == original) { item = row.Facts; break; }
            for (int pass = 0; pass < (original == drawn ? 1 : 2); pass++)
                foreach (var row in resolver.Metadata.Statics.Rows)
                {
                    if (row.Context != RenderContext.World || row.Graphic != (pass == 0 ? original : drawn)) continue;
                    if ((row.Facts.ClearFields & StaticVisualFields.Field) != 0) kind = canonical;
                    else if (row.Facts.Has(StaticVisualFields.Field)) kind = row.Facts.Field;
                }
        }
        if (item.HasField) kind = item.Field;
        ushort hue = kind switch
        {
            FieldVisualClass.Fire => 32, FieldVisualClass.Paralyze => 88, FieldVisualClass.Energy => 112,
            FieldVisualClass.Poison => 68, FieldVisualClass.Stone => 906, _ => 0
        };
        var fallback = new FieldReplacement(0x1826, hue);
        var expected = fallback;
        bool explicitReplacement = false;
        if (resolver.Enabled)
            for (int pass = 0; pass < (original == drawn ? 1 : 2); pass++)
                foreach (var row in resolver.Metadata.Statics.Rows)
                {
                    if (row.Context != RenderContext.World || row.Graphic != (pass == 0 ? original : drawn)) continue;
                    if ((row.Facts.ClearFields & StaticVisualFields.FieldReplacement) != 0)
                    { expected = fallback; explicitReplacement = false; }
                    else if (row.Facts.Has(StaticVisualFields.FieldReplacement))
                    { expected = row.Facts.FieldReplacement; explicitReplacement = true; }
                }
        if (item.HasFieldReplacement) { expected = item.FieldReplacement; explicitReplacement = true; }
        bool expectedPresent = kind != FieldVisualClass.None || explicitReplacement;
        return present != expectedPresent || present && actual != expected;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveField(in RenderFactResolver resolver, ushort original, ushort drawn,
        bool present, in FieldReplacement actual)
    {
        if (!On) return;
        _checks++;
        if (DifferentField(resolver, original, drawn, present, actual) && ++_mismatches <= 16)
            Log.Warn($"[render-item-variant] field switch={resolver.Enabled} original=0x{original:X4} drawn=0x{drawn:X4} present={present} replacement={actual}");
        Summary(resolver.Enabled);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(in RenderFactResolver resolver, ushort original, ushort amount, bool multi,
        ushort multiGraphic, bool stackable, in ResolvedItemVisual actual)
    {
        if (!On) return;
        _checks++;
        if (Different(resolver, original, amount, multi, multiGraphic, stackable, actual) && ++_mismatches <= 16)
            Log.Warn($"[render-item-variant] switch={resolver.Enabled} original=0x{original:X4} amount={amount} multi={multi} drawn=0x{actual.Graphic:X4} stack={actual.Stack} offset={actual.StackOffset}");
        Summary(resolver.Enabled);
    }

    private static void Summary(bool enabled)
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _summaryAt < Stopwatch.Frequency * 5) return;
        _summaryAt = now;
        Log.Warn($"[render-item-variant] switch={enabled} checks={_checks} mismatches={_mismatches}");
    }
}
#endif
