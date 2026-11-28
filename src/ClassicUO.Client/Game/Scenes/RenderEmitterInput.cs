// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Data;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

/// <summary>Light-only adapter before shared extraction. Pose selection remains in its own consumer.</summary>
internal static class RenderEmitterInput
{
    internal static bool EquipmentLight(ushort graphic, bool canonical)
    {
        var facts = StaticRenderFacts.For(graphic, graphic);
        return facts.Has(StaticVisualFields.LightEnabled) ? facts.LightEnabled : canonical;
    }

    internal static void Gather(Item item, out ItemSpriteInput input)
    {
        ItemSpriteInput.Gather(item, out input);
        input.TileLight = LightEmitters.EnabledFor(item, input.TileLight);
    }

    internal static bool Gather(GameEffect effect, out EffectSpriteInput input)
    {
        bool result = EffectSpriteInput.Gather(effect, out input);
        if (result)
        {
            input.TileLight = LightEmitters.EnabledFor(effect, input.TileLight);
            if (input.TileLight && input.Kind == ClassicUO.Ecs.EffectState.KIND_DRAG)
                input.Source = effect.SourceObject;
        }
        return result;
    }
}
