#if CUO_DEVTOOLS
// Checks visual capability selection against legacy classification; render_metadata / CUO_RENDER_CAPABILITY_CHECK.
// TEMPORARY: retire with the fallback after the migration's default-on proving period.
using System;
using System.Diagnostics;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderCapabilityCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_CAPABILITY_CHECK") == "1";
    private static long _checks, _mismatches, _next;

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(bool enabled, ushort body, in PoseVisualFacts facts, int kind, int actual)
    {
        if (!On) return;
        int expected = Reference(body, kind);
        bool authored = enabled && (facts.Fields & (kind == 3 ? PoseVisualFields.GhostTarget : PoseVisualFields.VisualBodyKind)) != 0;
        Record(enabled, body, kind, actual, expected, authored);
    }

    internal static int Reference(ushort body, int kind) => kind switch
    {
        0 => body is >= 400 and <= 403 or >= 183 and <= 186 or >= 605 and <= 608 or 666 or 667 or 694 or 695 or 987 or 991 or 994 or 744 or 745 or 1253 ? 1 : 0,
        1 => body is 666 or 667 or 694 or 695 ? 1 : 0,
        2 => 0,
        _ => body switch { 402 => 400, 403 => 401, 694 => 667, 695 => 666, _ => body }
    };

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveWeapon(bool enabled, ushort body, bool authored, WeaponActionClass actual)
    {
        if (!On) return;
        int expected = 0;
        if (body is 0x263 or 0x264 or 0x265 or 0x266 or 0x267 or 0x268 or 0x269 or 0x26D or 0x270 or 0x272 or 0x274 or 0x27A or 0x27C or 0x27F or 0x281 or 0x286 or 0x288 or 0x289 or 0x28B) expected |= 1;
        if (body < 0x240 || body > 0x3E1 || body is >= 0x240 and <= 0x246 or 0x3E0 or 0x3E1) expected |= 2;
        Record(enabled, body, 4, (int)actual, expected, enabled && authored);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveDirection(in ClassicUO.Ecs.EquipmentSlots equipment, byte facing, ReadOnlySpan<byte> actual)
    {
        if (!On) return;
        Span<byte> full = stackalloc byte[25];
        ((ReadOnlySpan<byte>)equipment.DirectionLayers).Slice(0, equipment.DirectionCount).CopyTo(full);
        int count = ClassicUO.Game.Data.LayerRuleEval.Rules.ApplyDirection(LayerRuleSet.World, full, equipment.DirectionCount, facing,
            equipment.DirectionKey, new LayerSubject(equipment.DirectionGroup, equipment.DirectionFlags, equipment.DirectionBody));
        int index = 0;
        for (int i = 0; i < count; i++)
            for (int slot = 0; slot < equipment.Count; slot++)
                if (equipment.Slots[slot].Layer == full[i])
                {
                    Record(true, equipment.DirectionBody, 5, index < actual.Length ? actual[index++] : -1, slot, false);
                    break;
                }
        if (index != actual.Length) Record(true, equipment.DirectionBody, 5, actual.Length, index, false);
    }

    private static void Record(bool enabled, ushort body, int kind, int actual, int expected, bool authored)
    {
        _checks++;
        if (actual != expected && ++_mismatches <= 16)
            Log.Warn($"[render-capability-check] body={body:X4} kind={kind} actual={actual} legacy={expected} authored={authored} render_metadata={enabled}");
        long now = Environment.TickCount64;
        if (now < _next) return;
        _next = now + 5000;
        Log.Info($"[render-capability-check] render_metadata={enabled} checks={_checks} mismatches={_mismatches}");
    }
}
#endif
