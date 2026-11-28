#if CUO_DEVTOOLS
// Checks static intent against the old answer at each resolution; render_metadata / CUO_STATIC_METADATA_CHECK=1.
// TEMPORARY: retire with the fallback after the switch's default-on proving period.
using System;
using System.Diagnostics;
using ClassicUO.Utility.Logging;
using Uo.Pack;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderStaticMetadataCheck
{
    internal readonly record struct LightSample(byte Shape, ushort Color, bool IsHue, int X, int Y);
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_STATIC_METADATA_CHECK") == "1";
    private static long _uses, _mismatches;

    internal static bool Different(in StaticVisualFacts legacy, in StaticVisualFacts actual)
    {
        // Filter policies are compared at their consumers as effective answers, independently of their encoding.
        var fields = legacy.Fields & ~(StaticVisualFields.Classification | StaticVisualFields.Tree);
        var expected = default(StaticVisualFacts).Overlay(legacy with { Fields = fields, ClearFields = 0 });
        var observed = default(StaticVisualFacts).Overlay(actual with { Fields = fields, ClearFields = 0 });
        return expected != observed;
    }

    internal static bool FilterDifferent(bool expected, bool actual, int expectedIndex = -1, int actualIndex = -1) =>
        expected != actual || expected && expectedIndex != actualIndex;

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveFilter(bool enabled, ushort original, ushort drawn, string field, bool actual, int index = -1)
    {
        if (!On) return;
        int expectedIndex = -1;
        bool expected = field switch
        {
            "tree" => StaticFilters.LegacyIsTree(drawn, out expectedIndex),
            "vegetation" => StaticFilters.LegacyIsVegetation(drawn),
            "cave" => StaticFilters.LegacyIsCave(drawn),
            _ => StaticFilters.LegacyIsRock(drawn)
        };
        _uses++;
        if (FilterDifferent(expected, actual, expectedIndex, index) && ++_mismatches <= 20)
            Log.Warn($"[static-metadata-check] switch={enabled} original=0x{original:X4} drawn=0x{drawn:X4} field={field} old={expected}/{expectedIndex} actual={actual}/{index}");
        Summary(enabled);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(bool enabled, ushort original, ushort drawn, RenderContext context,
        in StaticVisualFacts legacy, in StaticVisualFacts actual)
    {
        if (!On || (legacy.Fields & ~(StaticVisualFields.Classification | StaticVisualFields.Tree)) == 0) return;
        _uses++;
        if (Different(legacy, actual) && ++_mismatches <= 20)
            Log.Warn($"[static-metadata-check] switch={enabled} original=0x{original:X4} drawn=0x{drawn:X4} context={context} old={legacy} actual={actual}");
        if (_uses % 10000 == 0)
            Log.Trace($"[static-metadata-check] switch={enabled} uses={_uses} mismatches={_mismatches}");
    }

    internal static bool EmitterMismatch(in StaticVisualFacts f, bool colored, int width, int height,
        in LightSample canonical, in LightSample actual)
    {
        var expected = canonical;
        if (f.Has(StaticVisualFields.LightShape)) expected = expected with { Shape = f.LightShape };
        if (colored && f.Has(StaticVisualFields.LightColor)) expected = expected with { Color = f.LightColor.Value, IsHue = f.LightColor.IsHue };
        if (width >= 0 && f.Has(StaticVisualFields.LightPoint)) expected = expected with
        {
            X = canonical.X - (width >> 1) + f.LightPoint.X,
            Y = canonical.Y + 22 - height + f.LightPoint.Y
        };
        return expected != actual;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveEmitter(GameObject source, bool colored, in LightSample canonical, in LightSample actual, bool authoredPoint = false)
    {
        if (!On) return;
        var f = StaticRenderFacts.For(source);
        ushort drawn = StaticRenderFacts.Drawn(source);
        bool size = Client.Game.UO.FileManager.Arts.TrySize(StaticRenderFacts.DrawnFrame(source) + 0x4000, out int w, out int h);
        bool wrong = EmitterMismatch(f, colored, size && !authoredPoint ? w : -1, h, canonical, actual);
        _uses++;
        if ((wrong || canonical != actual) && ++_mismatches <= 20)
            Log.Warn($"[static-metadata-check] switch={RenderFactResolver.Current.Enabled} original=0x{StaticRenderFacts.Original(source):X4} drawn=0x{drawn:X4} emitter wrong={wrong} old={canonical} actual={actual}");
        Summary(RenderFactResolver.Current.Enabled);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveScalar(bool enabled, ushort original, string field, long canonical, long actual)
    {
        if (!On) return;
        _uses++;
        if (canonical != actual && ++_mismatches <= 20)
            Log.Warn($"[static-metadata-check] switch={enabled} original=0x{original:X4} field={field} old={canonical} actual={actual}");
        Summary(enabled);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveEmitterEnabled(GameObject source, bool canonical, bool actual)
    {
        if (!On) return;
        ObserveScalar(RenderFactResolver.Current.Enabled, StaticRenderFacts.Original(source), "light-enabled", canonical ? 1 : 0, actual ? 1 : 0);
    }

    private static void Summary(bool enabled)
    {
        if (_uses % 10000 == 0)
            Log.Trace($"[static-metadata-check] switch={enabled} uses={_uses} mismatches={_mismatches}");
    }
}
#endif
