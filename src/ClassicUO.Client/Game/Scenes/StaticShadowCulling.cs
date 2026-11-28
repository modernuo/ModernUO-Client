using System;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal static class StaticShadowCulling
{
    private static RenderMetadata _owner;
    private static ArtLoader _arts;
    private static int _margin;

    // Immutable sparse input; pay the art inventory scan only once when authored shadow geometry exists.
    // This deliberately overestimates replacement/season/animated frames, without another per-placement index.
    internal static int Margin(in RenderFactResolver resolver, ArtLoader arts)
    {
        if (!resolver.Enabled || arts == null) return 0;
        if (ReferenceEquals(_owner, resolver.Metadata) && ReferenceEquals(_arts, arts)) return _margin;
        int pivot = 0; bool present = false;
        foreach (var row in resolver.Metadata.Statics.Rows)
            if (row.Context == RenderContext.World && (row.Facts.Has(StaticVisualFields.ShadowOrigin) ||
                row.Facts.ShadowCaster == StaticShadowCaster.ClassicSilhouette))
            {
                present = true;
                pivot = Math.Max(pivot, Math.Max(Math.Abs((int)row.Facts.ShadowOrigin.X), Math.Abs((int)row.Facts.ShadowOrigin.Y)));
            }
        int width = 0, height = 0;
        if (present)
            for (int g = 0; g <= ushort.MaxValue; g++)
                if (arts.TrySize(g + 0x4000, out int w, out int h))
                { width = Math.Max(width, w); height = Math.Max(height, h); }
        _owner = resolver.Metadata; _arts = arts;
        return _margin = present ? checked(pivot + width + height + 66) : 0;
    }

    internal static bool ReachesView(Static st, int ax, int ay, float left, float top, float right, float bottom)
    {
        var facts = StaticRenderFacts.For(st);
        if ((!facts.Has(StaticVisualFields.ShadowOrigin) && facts.ShadowCaster != StaticShadowCaster.ClassicSilhouette) ||
            facts.ShadowCaster == StaticShadowCaster.Never) return false;
        if (!Client.Game.UO.FileManager.Arts.TrySize(StaticRenderFacts.DrawnFrame(st) + 0x4000, out int w, out int h)) return false;
        var bounds = RenderProfileGeometry.StaticShadowBounds(new RenderPoint(ax, ay), w, h, in facts);
        return bounds.Left <= right && bounds.Right >= left && bounds.Top <= bottom && bounds.Bottom >= top;
    }
}
