#if CUO_DEVTOOLS
// Conservatively recognizes named mobile strip/cap evidence for CUO_ORDER_CHECK.
// Lifetime: LONG-LIVED; an enabled setting by itself never suppresses a split.
using System;
using System.Text;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;

namespace ClassicUO.OrderDiagnostics;

internal static partial class OrderLogicalFrameCheck
{
    private static string Equipment(OrderObjectInfo info)
    {
        if (!_state.World.Mobiles.TryGetValue(info.Serial, out var mobile)) return "[]";
        var text = new StringBuilder(256);
        text.Append('[');
        for (int layer = 1; layer <= 25; layer++)
        {
            var item = mobile.FindItemByLayer((Layer)layer);
            if (item != null) text.Append($"{layer}:0x{item.Serial:X8}/0x{item.Graphic:X4},");
        }
        return text.Append(']').ToString();
    }

    private static OrderPart Proof(GameObject obj, OrderPart part)
    {
        if (obj is not Mobile mobile) return part;
        var cache = mobile.FrameCache;
        if (cache == null) return part with { StandardMobileStrip = false };
        float anchor = mobile.CalculateDepthZ() + 1;
        float add = part.CpuDepth - anchor;
        bool standard = Math.Abs(add - MobileStripOrder.NearAdd) < .004f
            || add >= -.004f && Math.Abs(add / 2 - MathF.Round(add / 2)) < .002f;
        part = part with { StandardMobileStrip = standard };
        if (standard && cache.Strip && MobileStripOrder.On && HasNearStrip(mobile))
            part = part with { Allowance = OrderAllowance.MobileStrip };
        var scan = cache.Wall;
        if (!MobileWallOrder.On || scan?.Active != true) return part;
        int primary = (int)MathF.Round(part.CpuDepth * 100) - 50;
        for (int i = 0; i < scan.Count; i++)
        {
            ref readonly var w = ref scan.Walls[i];
            // The cap/raise is one primary step from this exact scenery source. Clamped
            // minima and ambiguous authored depths remain flags instead of broad exemptions.
            if (w.ShadowOnly || primary != w.D + (w.Floor ? 1 : -1)) continue;
            return part with { Allowance = OrderAllowance.MobileWall,
                RuleTarget = new OrderObjectInfo(0, w.Graphic, w.X, w.Y, w.Z) };
        }
        return part;
    }

    private static bool HasNearStrip(Mobile mobile)
    {
        if (_state.NearStrips.TryGetValue(mobile, out bool found)) return found;
        var cache = mobile.FrameCache;
        bool gpu = _state.Gpu != null;
        bool wall = cache.Wall?.Active == true && cache.Wall.Count != 0;
        int count = wall ? 0 : gpu ? cache.EmitValid && !cache.EmitPoseAuthored ? cache.Count : 0
            : cache.LegacyValid && !cache.LegacyPoseAuthored ? cache.LegacyCount : 0;
        for (int i = 0; i < count; i++)
        {
            if (++_state.Visits > OrderLogicalObjects.ObjectBudget) { Miss(OrderMissing.RecipeBudget); break; }
            byte kind = gpu ? cache.Entries[i].Kind : cache.LegacyEntries[i].Kind;
            float add = gpu ? cache.Entries[i].Add : cache.LegacyEntries[i].Add;
            if (kind == 1 && Math.Abs(add - MobileStripOrder.NearAdd) < .004f) { found = true; break; }
        }
        _state.NearStrips[mobile] = found;
        return found;
    }

    private static string RuleName(OrderAllowance rule) => rule switch
    {
        OrderAllowance.MobileWall => "mobile_wall_order",
        OrderAllowance.MobileStrip => "mobile_strip_order",
        OrderAllowance.MobileWall | OrderAllowance.MobileStrip => "mobile_wall_order+mobile_strip_order",
        OrderAllowance.LandClip => "land_clip",
        OrderAllowance.Effect => "effect_order",
        _ => "uniform_logical_order"
    };
}
#endif
