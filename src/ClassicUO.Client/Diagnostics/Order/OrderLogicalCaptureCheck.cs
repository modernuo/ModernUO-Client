#if CUO_DEVTOOLS
// Observes actual Legacy sprite calls and resident item records; CUO_ORDER_CHECK=1.
// Lifetime: LONG-LIVED; IReadOnlySpriteCapture preserves the existing draw path.
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal static partial class OrderLogicalFrameCheck
{
    internal static bool IsOpaque(Vector3 hue) => hue.Z == 1 && (int)hue.Y != ShaderHueTranslator.SHADER_SPECTRAL;

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void LegacyUnsupported()
    {
        if (OrderInvariantCheck.On) LegacyUnsupportedCold();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LegacyUnsupportedCold()
    {
        if (_active && _state.Gpu == null) Miss(OrderMissing.Unsupported);
    }
    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void EnterLegacy(UltimaBatcher2D batcher, GameObject obj)
    {
        if (OrderInvariantCheck.On) EnterLegacyCold(batcher, obj);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EnterLegacyCold(UltimaBatcher2D batcher, GameObject obj)
    {
        if (!_active || _state.Gpu != null) return;
        var capture = _state.Capture;
        if (ReferenceEquals(batcher.Capture, capture)) { capture.Nesting++; return; }
        if (capture.Object != null) { Miss(OrderMissing.Capture); return; }
        // A consuming capture owns a different submission path. Do not change its batching choice.
        if (batcher.Capture != null && batcher.Capture is not IReadOnlySpriteCapture) { Miss(OrderMissing.Capture); return; }
        capture.Batcher = batcher;
        capture.Previous = batcher.Capture; capture.Object = obj; capture.Layer = 0; capture.Nesting = 1;
        batcher.Capture = capture;
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ExitLegacy(UltimaBatcher2D batcher)
    {
        if (OrderInvariantCheck.On) ExitLegacyCold(batcher);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ExitLegacyCold(UltimaBatcher2D batcher)
    {
        if (!_active || batcher == null || !ReferenceEquals(batcher.Capture, _state.Capture)) return;
        if (--_state.Capture.Nesting != 0) return;
        RestoreCapture();
    }

    private static void RestoreCapture()
    {
        var capture = _state.Capture;
        if (capture.Batcher != null && ReferenceEquals(capture.Batcher.Capture, capture))
            capture.Batcher.Capture = capture.Previous;
        if (capture.Object is GameEffect) ResetEffect();
        capture.Batcher = null; capture.Previous = null; capture.Object = null; capture.Nesting = 0;
    }

    private static int Rank(GameObject obj)
    {
        if (obj is Mobile or GameEffect) return 7;
        if (obj is not Static and not Land) return 6;
        int rank = 0;
        for (var prior = (obj as TileListObject)?.TPrevious; prior != null && prior.PriorityZ == obj.PriorityZ; prior = prior.TPrevious)
        {
            if (++_state.Visits > OrderLogicalObjects.ObjectBudget) { Miss(OrderMissing.RankBudget); return -1; }
            if (prior is Land || prior is Static st && st.AllowedToDraw && !GameScene.BakeOmits(Client.Game.UO.FileManager.TileData.StaticData, st.Graphic)) rank++;
        }
        return rank;
    }

    private static void LegacyPart(GameObject obj, Rectangle bounds, float depth, int layer, bool comparable = true, bool baked = false, bool opaque = true)
    {
        int rank = Rank(obj);
        comparable &= rank >= 0;
        uint key = GpuDepthKey.FromD((int)MathF.Round(depth * 100f) - 50, obj.X, Math.Max(0, rank));
        if (obj is GameEffect)
        {
            key = _state.EffectGpuKey;
            comparable &= _state.EffectValid;
            if (!comparable) Miss(OrderMissing.Effect);
        }
        Add(obj, bounds, depth, key, layer, comparable, baked: baked, opaque: opaque);
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void LegacyResident(LegacyItemCache cache, int index, int offX, int offY)
    {
        if (OrderInvariantCheck.On) LegacyResidentCold(cache, index, offX, offY);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LegacyResidentCold(LegacyItemCache cache, int index, int offX, int offY)
    {
        if (!_active || _state.Gpu != null) return;
        ref readonly var entry = ref cache.Entries[index];
        for (int i = 0; i < entry.Count; i++)
        {
            if (_state.Scene.PartCount >= OrderLogicalScene.MaxParts) { Truncated(entry.Item); break; }
            ref readonly var p = ref cache.Instances[entry.First + i];
            LegacyPart(entry.Item, new((int)p.DestinationX - offX, (int)p.DestinationY - offY,
                (int)p.DestinationW, (int)p.DestinationH), p.Depth, i, opaque: p.HueAlpha == 1 && p.HueMode != ShaderHueTranslator.SHADER_SPECTRAL);
        }
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GpuCachedItems(GpuItemCache cache, int start, int end, int offX, int offY, bool probe, int source = -1)
    {
        if (OrderInvariantCheck.On) GpuCachedItemsCold(cache, start, end, offX, offY, probe, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GpuCachedItemsCold(GpuItemCache cache, int start, int end, int offX, int offY, bool probe, int source = -1)
    {
        if (!_active || _state.Gpu == null || probe) return;
        for (int i = start; i < end; i++)
        {
            if (_state.Scene.PartCount >= OrderLogicalScene.MaxParts) { Truncated(cache.Entries[i].Item); break; }
            ref readonly var e = ref cache.Entries[i];
            GpuObject(e.Item, cache.Instances.AsSpan(e.InstStart, e.InstCount), offX, offY, false,
                source < 0 ? -1 : source + e.InstStart - cache.Entries[start].InstStart);
        }
    }

    private sealed class LegacyCapture : IReadOnlySpriteCapture
    {
        internal UltimaBatcher2D Batcher;
        internal ISpriteCapture Previous;
        internal GameObject Object;
        internal int Layer, Nesting;
        public bool Draw(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
        {
            if (_active && Object != null && mode != SpriteCaptureMode.Shadow && hue.Z > 0)
            {
                bool effect = Object is GameEffect && _state.EffectValid;
                if (scaled && !effect) Miss(OrderMissing.Scaled);
                LegacyPart(Object, effect ? _state.EffectBounds : new((int)position.X, (int)position.Y, source.Width, source.Height),
                    depth, Layer++, effect || !scaled, opaque: IsOpaque(hue));
            }
            return Previous?.Draw(texture, position, source, hue, flip, scaled, depth, mode) ?? false;
        }

        public bool DrawRotated(GfxTexture texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth)
        {
            // The axis-aligned enclosure is conservative; exact effect key decisions stay in OrderInvariantCheck.
            float c = MathF.Cos(rotation), s = MathF.Sin(rotation);
            float ax = source.Width * c, ay = source.Width * s, bx = -source.Height * s, by = source.Height * c;
            int left = (int)MathF.Floor(position.X + Math.Min(0, ax) + Math.Min(0, bx));
            int top = (int)MathF.Floor(position.Y + Math.Min(0, ay) + Math.Min(0, by));
            if (_active && Object != null)
                LegacyPart(Object, Object is GameEffect && _state.EffectValid ? _state.EffectBounds
                    : new(left, top, (int)MathF.Ceiling(Math.Abs(ax) + Math.Abs(bx)),
                        (int)MathF.Ceiling(Math.Abs(ay) + Math.Abs(by))), depth, Layer++, Object is GameEffect && _state.EffectValid, opaque: IsOpaque(hue));
            return Previous?.DrawRotated(texture, position, source, hue, rotation, depth) ?? false;
        }

        public bool DrawSitted(GfxTexture texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth)
        {
            if (_active && Object != null)
                LegacyPart(Object, new((int)position.X - (flip ? 8 : 0), (int)position.Y,
                    source.Width + 8, (int)MathF.Ceiling(source.Height * Math.Max(mod.X, Math.Max(mod.Y, mod.Z)))), depth, Layer++, opaque: IsOpaque(hue));
            return Previous?.DrawSitted(texture, position, source, mod, hue, flip, depth) ?? false;
        }
    }
}
#endif
