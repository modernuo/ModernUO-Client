// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MUOC.Configuration;
using MUOC.Ecs;
using MUOC.Game.Data;
using MUOC.Game.Scenes;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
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
