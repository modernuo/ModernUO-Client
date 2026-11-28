using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using Uo.Pack;

namespace MUOC.Game.Scenes;

internal static class StaticLightAdapter
{
    internal static bool Apply(GameObject source, bool colored, ref byte shape, ref ushort color, ref bool isHue, ref int x, ref int y,
        bool authoredPoint = false)
    {
#if MUOC_DEVTOOLS
        var canonical = new global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.LightSample(shape, color, isHue, x, y);
#endif
        var f = StaticRenderFacts.For(source);
        if (f.Has(StaticVisualFields.LightEnabled) && !f.LightEnabled) return false;
        if (f.Has(StaticVisualFields.LightShape)) shape = f.LightShape;
        if (colored && f.Has(StaticVisualFields.LightColor))
        {
            color = f.LightColor.Value;
            isHue = f.LightColor.IsHue;
        }
        if (!authoredPoint && f.Has(StaticVisualFields.LightPoint) && source is not Mobile &&
            Client.Game.UO.FileManager.Arts.TrySize(StaticRenderFacts.DrawnFrame(source) + 0x4000, out int w, out int h))
            StaticRenderFacts.LightPoint(f, x - 22, y - 22, w, h, x, y, out x, out y);
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveEmitter(source, colored, canonical, new(shape, color, isHue, x, y), authoredPoint);
#endif
        return true;
    }
}
