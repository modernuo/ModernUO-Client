// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Ecs;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.Assets;
using MUOC.Renderer;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    internal class DragEffect : GameEffect
    {
        public DragEffect
        (
            World world,
            EffectManager manager,
            uint src,
            uint trg,
            ushort xSource,
            ushort ySource,
            sbyte zSource,
            ushort xTarget,
            ushort yTarget,
            sbyte zTarget,
            ushort graphic,
            ushort hue,
            int duration,
            byte speed
        )
            : base(world, manager, graphic, hue, duration, speed)
        {
            Setup(src, trg, xSource, ySource, zSource, xTarget, yTarget, zTarget);
        }

        /// <summary>A pooled effect set up as the constructor would (effect_pool).</summary>
        internal void Reuse(uint src, uint trg, ushort xSource, ushort ySource, sbyte zSource, ushort xTarget, ushort yTarget,
            sbyte zTarget, ushort graphic, ushort hue, int duration, byte speed)
        {
            ResetForReuse();
            InitBase(graphic, hue, duration, speed);
            Setup(src, trg, xSource, ySource, zSource, xTarget, yTarget, zTarget);
        }

        private void Setup(uint src, uint trg, ushort xSource, ushort ySource, sbyte zSource, ushort xTarget, ushort yTarget,
            sbyte zTarget)
        {
            Entity source = World.Get(src);

            if (SerialHelper.IsValid(src) && source != null)
            {
                SetSource(source);
            }
            else
            {
                SetSource(xSource, ySource, zSource);
            }


            Entity target = World.Get(trg);

            if (SerialHelper.IsValid(trg) && target != null)
            {
                SetTarget(target);
            }
            else
            {
                SetTarget(xTarget, yTarget, zTarget);
            }
        }

        public override void Update()
        {
            EffectSystem.StepDrag(this);
        }
    }
}