#if CUO_DEVTOOLS
// TEMPORARY: render_metadata / CUO_RENDER_SHADOW_FACTS_CHECK=1.
// Retire with the classic caster fallback after default-on visual acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderShadowFactsCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_SHADOW_FACTS_CHECK") == "1";
    private static long _checks, _mismatches, _nextReport;
    internal static long Checks => _checks;
    internal static long Mismatches => _mismatches;

    internal static bool MatchesCaster(StaticShadowCaster policy, bool canonical, bool actual) =>
        actual == (policy == StaticShadowCaster.Never ? false : policy == StaticShadowCaster.ClassicSilhouette || canonical);

    internal static bool MatchesPose(in AnimFrameEntry frame, RenderPoint anchor, bool flip, in PoseVisualFacts facts, RenderPoint actual)
    {
        int x, y;
        var field = (facts.Fields & PoseVisualFields.ShadowOrigin) != 0 ? PoseVisualFields.ShadowOrigin : PoseVisualFields.Ground;
        if ((facts.Fields & field) != 0)
        {
            var p = field == PoseVisualFields.ShadowOrigin ? facts.ShadowOrigin : facts.Ground;
            x = (facts.Mirrored & field) != 0 ? frame.Sprite.OrigW - 1 - p.X : p.X;
            y = p.Y;
        }
        else
        {
            x = flip ? frame.Sprite.OrigW - frame.CenterX : frame.CenterX;
            y = frame.Sprite.OrigH + frame.CenterY;
        }
        return actual.X == anchor.X - x && actual.Y == anchor.Y - y;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Pose(bool enabled, ushort body, in AnimFrameEntry frame, RenderPoint anchor, bool flip,
        in PoseVisualFacts facts, bool caster, RenderPoint actual)
    {
        if (!On) return;
        Report(enabled, body, body, MatchesCaster(facts.ShadowCaster, true, caster) && MatchesPose(in frame, anchor, flip, in facts, actual), actual);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void StaticCaster(bool enabled, ushort original, ushort drawn, in StaticVisualFacts facts, bool canonical, bool actual)
    {
        if (!On) return;
        Report(enabled, original, drawn, MatchesCaster(facts.ShadowCaster, canonical, actual), default);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void StaticOrigin(ushort graphic, RenderPoint tile, int width, int height, in StaticVisualFacts facts, RenderPoint actual)
    {
        if (!On) return;
        int x = tile.X + 22 - (facts.Has(StaticVisualFields.ShadowOrigin) ? facts.ShadowOrigin.X : width / 2);
        int y = tile.Y + 44 - (facts.Has(StaticVisualFields.ShadowOrigin) ? facts.ShadowOrigin.Y : height);
        Report(Settings.GlobalSettings.RenderMetadata, graphic, graphic, actual.X == x && actual.Y == y, actual);
    }

    private static void Report(bool enabled, ushort original, ushort drawn, bool match, RenderPoint actual)
    {
        _checks++;
        if (!match && ++_mismatches <= 32)
            Log.Warn($"[render-shadow-facts-check] metadata={enabled} original={original:X4} drawn={drawn:X4} actual={actual} mismatch={_mismatches}");
        if (Environment.TickCount64 >= _nextReport)
        {
            _nextReport = Environment.TickCount64 + 10000;
            Log.Info($"[render-shadow-facts-check] metadata={enabled} checks={_checks} mismatches={_mismatches}");
        }
    }
}
#endif
