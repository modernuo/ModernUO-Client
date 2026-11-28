// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal static class StaticLightAdapter
{
    internal static bool Apply(GameObject source, bool colored, ref byte shape, ref ushort color, ref bool isHue, ref int x, ref int y,
        bool authoredPoint = false)
    {
#if CUO_DEVTOOLS
        var canonical = new global::ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.LightSample(shape, color, isHue, x, y);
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
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveEmitter(source, colored, canonical, new(shape, color, isHue, x, y), authoredPoint);
#endif
        return true;
    }
}
