// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.Managers;

namespace MUOC.Game.GameObjects
{
    internal sealed class LightningEffect : GameEffect
    {
        public LightningEffect(World world, EffectManager manager, uint src, ushort x, ushort y, sbyte z, ushort hue)
            : base(world, manager, 0x4E20, hue, 400, 0)
        {
            Setup(src, x, y, z);
        }

        /// <summary>A pooled effect set up as the constructor would (effect_pool).</summary>
        internal void Reuse(uint src, ushort x, ushort y, sbyte z, ushort hue)
        {
            ResetForReuse();
            InitBase(0x4E20, hue, 400, 0);
            Setup(src, x, y, z);
        }

        private void Setup(uint src, ushort x, ushort y, sbyte z)
        {
            IsEnabled = true;

            Entity source = World.Get(src);

            if (SerialHelper.IsValid(src) && source != null)
            {
                SetSource(source);
            }
            else
            {
                SetSource(x, y, z);
            }
        }

        public override void Update()
        {
            EffectSystem.StepLightning(this);
        }
    }
}