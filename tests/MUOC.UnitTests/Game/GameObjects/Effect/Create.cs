// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using MUOC.Game;
using System;
using Xunit;

namespace MUOC.UnitTests.Game.GameObjects.Effect
{
    public class Create
    {
        [Theory]
        [InlineData((int)MUOC.Game.Data.GraphicEffectType.FixedXYZ, typeof(MUOC.Game.GameObjects.FixedEffect))]
        [InlineData((int)MUOC.Game.Data.GraphicEffectType.FixedFrom, typeof(MUOC.Game.GameObjects.FixedEffect))]
        [InlineData((int)MUOC.Game.Data.GraphicEffectType.DragEffect, typeof(MUOC.Game.GameObjects.DragEffect))]
        [InlineData((int)MUOC.Game.Data.GraphicEffectType.Moving, typeof(MUOC.Game.GameObjects.MovingEffect))]
        [InlineData((int)MUOC.Game.Data.GraphicEffectType.Lightning, typeof(MUOC.Game.GameObjects.LightningEffect))]
        public void Create_Returns_Effect_Instance(int graphicEffectType, Type type)
        {
            var world = new World();
            var em = new MUOC.Game.Managers.EffectManager(world);

            em.CreateEffect((MUOC.Game.Data.GraphicEffectType) graphicEffectType, 0, 0, 1, 0,0, 0 , 0,0 ,0,0 ,0, 0, false, false, false, MUOC.Game.Data.GraphicEffectBlendMode.Normal);
            
            Assert.IsType(type, em.Items);

            em.Clear();
            world.Clear();
        }
    }
}
