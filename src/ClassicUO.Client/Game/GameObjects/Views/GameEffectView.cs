using ClassicUO.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Assets;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.GameObjects
{
    partial class GameEffect
    {
        /// <summary>The blend state GameEffectView.Draw set around its draw for <paramref name="blend"/>; null = none set
        /// (Normal, ScreenRed). The Legacy effect sink sets it (T7b part 3; T9 S8a deleted the view's Draw).</summary>
        internal static GfxBlend? BlendStateOf(GraphicEffectBlendMode blend) => blend switch
        {
            GraphicEffectBlendMode.Multiply => GfxBlend.Multiply,
            GraphicEffectBlendMode.Screen or GraphicEffectBlendMode.ScreenMore => GfxBlend.Screen,
            GraphicEffectBlendMode.ScreenLess => GfxBlend.ScreenLess,
            GraphicEffectBlendMode.NormalHalfTransparent => GfxBlend.HalfTransparent,
            GraphicEffectBlendMode.ShadowBlue => GfxBlend.ShadowBlue,
            _ => null
        };

        public override bool CheckMouseSelection()
        {
            return false;
        }

    }
}
