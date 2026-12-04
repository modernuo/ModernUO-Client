#if CUO_DEVTOOLS
// Compares independent source depths with actual GPU submission/tie IDs; CUO_ORDER_CHECK=1.
// Lifetime: LONG-LIVED; snapshots are read-only and capped, never manufacture an opposite-renderer answer.
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal static partial class OrderLogicalFrameCheck
{
    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ReadyGpu(int captured, bool presentable)
    {
        if (OrderInvariantCheck.On) ReadyGpuCold(captured, presentable);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadyGpuCold(int captured, bool presentable)
    {
        if (!_active) return;
        _state.Captured = captured; _state.Presentable = presentable;
    }

    private static void Submitted(WorldRenderer world, bool submitted)
    {
        if (_active && ReferenceEquals(world, _state.Gpu)) End(submitted && _state.Presentable, _state.Captured);
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GpuWithoutReceipt()
    {
        if (OrderInvariantCheck.On) GpuWithoutReceiptCold();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GpuWithoutReceiptCold()
    {
        if (_active && _state.Gpu != null) End(false);
    }
    internal static float CpuDepth(GameObject obj, int index, int count, float depth)
    {
        if (!float.IsFinite(depth)) depth = obj.CalculateDepthZ();
        if (obj is Mobile mobile)
        {
            var cache = mobile.FrameCache;
            if (cache == null || cache.Count != count || (uint)index >= (uint)cache.Count) return float.NaN;
            ref readonly var recipe = ref cache.Entries[index];
            return MobileSpriteExtract.DepthOf(depth, recipe.Kind, recipe.Add);
        }
        if (obj is Item item) return item.IsCorpse ? float.NaN : depth + .5f;
        if (obj is Multi multi) return depth + .5f - ((multi.State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0 ? .01f : 0);
        return obj is Static or Land ? depth + .5f : float.NaN;
    }

    private static void UpdateSubmission(int captured)
    {
        var s = _state;
        if (s.Explicit)
        {
            foreach (ref readonly var p in s.Scene.Parts)
                if (OrderLogicalScene.SubmissionId(p, captured, s.Gpu.DynamicDrawn, s.Gpu.OrderCheckDynamicFirst, out uint id))
                    s.SubmittedOrders.TryAdd(id, default);
            int visits = 0;
            foreach (ref readonly var draw in s.Gpu.OrderCheckTies)
            {
                if (++visits > OrderLogicalScene.PartBudget) { Miss(OrderMissing.TieBudget); break; }
                if (s.SubmittedOrders.ContainsKey(draw.Instance)) s.SubmittedOrders[draw.Instance] = draw;
            }
        }
        Miss(OrderMissing.Submission, s.Scene.ApplyGpuSubmission(captured, s.Gpu.DynamicDrawn, s.Gpu.OrderCheckDynamicFirst,
            s.Gpu.Instances, s.SubmittedOrders, s.Explicit));
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void EffectReference(bool gpu, Rectangle bounds, EffectOrderResult actual, EffectOrderResult opposite, bool lightning)
    {
        if (OrderInvariantCheck.On) EffectReferenceCold(gpu, bounds, actual, opposite, lightning);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EffectReferenceCold(bool gpu, Rectangle bounds, EffectOrderResult actual, EffectOrderResult opposite, bool lightning)
    {
        if (!_active) return;
        _state.EffectValid = !lightning;
        if (lightning) { Miss(OrderMissing.Effect); return; }
        var cpu = gpu ? opposite : actual;
        var device = gpu ? actual : opposite;
        _state.EffectCpuDepth = cpu.Depth;
        _state.EffectGpuKey = device.Ordered ? device.Key : GpuDepthKey.Promote(device.Key);
        _state.EffectBounds = bounds;
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GpuEffect(GameEffect effect, ReadOnlySpan<SpriteInstance> instances, int source, bool probe)
    {
        if (OrderInvariantCheck.On) GpuEffectCold(effect, instances, source, probe);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GpuEffectCold(GameEffect effect, ReadOnlySpan<SpriteInstance> instances, int source, bool probe)
    {
        if (!_active || _state.Gpu == null || probe) return;
        if (instances.IsEmpty || !_state.EffectValid) { Miss(OrderMissing.Effect); return; }
        for (int i = 0; i < instances.Length && i < OrderLogicalScene.MaxParts; i++)
        {
            ref readonly var p = ref instances[i];
            if (p.Alpha == 0) continue;
            uint key = p.HasEffectOrderedDepth ? p.Depth : GpuDepthKey.Promote(p.Depth);
            Add(effect, _state.EffectBounds, _state.EffectCpuDepth, key, i,
                _state.EffectValid, source + i);
        }
        _state.EffectValid = false;
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GpuUnsupported(bool probe = false)
    {
        if (OrderInvariantCheck.On) GpuUnsupportedCold(probe);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GpuUnsupportedCold(bool probe = false)
    {
        if (_active && !probe) Miss(OrderMissing.Unsupported);
    }
}
#endif
