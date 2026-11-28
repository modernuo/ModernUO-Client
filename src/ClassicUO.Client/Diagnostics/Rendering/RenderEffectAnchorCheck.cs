#if CUO_DEVTOOLS
// TEMPORARY: render_metadata / CUO_RENDER_EFFECT_ANCHOR_CHECK=1.
// Retire with the legacy effect-placement and seated-landmark fallbacks after acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderEffectAnchorCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_EFFECT_ANCHOR_CHECK") == "1";
    private static long _checks, _mismatches, _nextReport;

    // Independent scalar reference: do not call the production geometry or resolver here.
    internal static bool MatchesEffect(RenderPoint actual, RenderPoint anchor, int width, int height,
        float angle, StaticVisualFacts facts, float contactWeight)
    {
        double ox = facts.Has(StaticVisualFields.EffectOrigin) ? facts.EffectOrigin.X : width / 2;
        double oy = facts.Has(StaticVisualFields.EffectOrigin) ? facts.EffectOrigin.Y : (short)(height - 44) + 22;
        double px = facts.Has(StaticVisualFields.EffectPivot) ? facts.EffectPivot.X + .5 : 0;
        double py = facts.Has(StaticVisualFields.EffectPivot) ? facts.EffectPivot.Y + .5 : 0;
        double sin = Math.Sin(angle), cos = Math.Cos(angle);
        double x = -ox + px - cos * px + sin * py;
        double y = -oy + py - sin * px - cos * py;
        if (facts.Has(StaticVisualFields.ContactAlignment))
        {
            double t = Math.Clamp(contactWeight, 0, 1);
            x -= t * (x + cos * (facts.ContactAlignment.X + .5) - sin * (facts.ContactAlignment.Y + .5) - .5);
            y -= t * (y + sin * (facts.ContactAlignment.X + .5) + cos * (facts.ContactAlignment.Y + .5) - .5);
        }
        // Float and double trig can choose opposite sides of a half-pixel tie.
        return Math.Abs(actual.X - anchor.X - x) <= .501 && Math.Abs(actual.Y - anchor.Y - y) <= .501;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Effect(bool enabled, ushort original, ushort drawn, RenderPoint actual, RenderPoint anchor,
        int width, int height, float angle, StaticVisualFacts facts, float contactWeight, bool authored)
    {
        if (!On) return;
        bool match = authored ? MatchesEffect(actual, anchor, width, height, angle, facts, contactWeight) :
            actual.X == anchor.X - 22 - (short)((width >> 1) - 22) && actual.Y == anchor.Y - 22 - (short)(height - 44);
        Report(enabled, original, drawn, match, "effect origin/pivot/contact", actual, anchor);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Seat(bool enabled, ushort body, int y, int height, RenderProfile profile, Vector3 actual)
    {
        if (!On || profile == null || profile.Landmarks.Length != 3 || height <= 0) return;
        var p = profile.Landmarks;
        bool match = Math.Abs(actual.X - p[0].Y / (float)height) < .00001f &&
            Math.Abs(actual.Y - p[1].Y / (float)height) < .00001f && Math.Abs(actual.Z - p[2].Y / (float)height) < .00001f;
        Report(enabled, body, body, match, "seated landmarks");
    }

    private static void Report(bool enabled, ushort original, ushort drawn, bool match, string field, RenderPoint actual = default, RenderPoint anchor = default)
    {
        _checks++;
        if (!match && ++_mismatches <= 32)
            Log.Warn($"[render-effect-anchor-check] metadata={enabled} original={original:X4} drawn={drawn:X4} field={field} actual={actual} referenceAnchor={anchor} mismatch={_mismatches}");
        if (Environment.TickCount64 >= _nextReport)
        {
            _nextReport = Environment.TickCount64 + 10000;
            Log.Info($"[render-effect-anchor-check] metadata={enabled} checks={_checks} mismatches={_mismatches}");
        }
    }
}
#endif
