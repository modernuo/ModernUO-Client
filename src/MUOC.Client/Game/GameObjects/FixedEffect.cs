// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.Managers;
using MUOC.Utility;

namespace MUOC.Game.GameObjects
{
    internal sealed class FixedEffect : GameEffect
    {
        public FixedEffect(World world, EffectManager manager, ushort graphic, ushort hue, int duration, byte speed)
            : base(world, manager, graphic, hue, duration, speed)
        {

        }

        public FixedEffect
        (
            World world,
            EffectManager manager,
            ushort sourceX,
            ushort sourceY,
            sbyte sourceZ,
            ushort graphic,
            ushort hue,
            int duration,
            byte speed
        ) : this(world, manager, graphic, hue, duration, speed)
        {
            SetSource(sourceX, sourceY, sourceZ);
        }

        /// <summary>A pooled effect set up as the constructor would (effect_pool); a source serial of 0 with
        /// <paramref name="bySerial"/> false is the ground-point form.</summary>
        internal void Reuse(bool bySerial, uint sourceSerial, ushort sourceX, ushort sourceY, sbyte sourceZ, ushort graphic,
            ushort hue, int duration, byte speed)
        {
            ResetForReuse();
            InitBase(graphic, hue, duration, speed);

            if (bySerial)
            {
                SetSourceBySerial(sourceSerial, sourceX, sourceY, sourceZ);
            }
            else
            {
                SetSource(sourceX, sourceY, sourceZ);
            }
        }

        /// <summary>The Reuse form for the explosion's constructor (no source yet; the caller sets it).</summary>
        internal void Reuse(ushort graphic, ushort hue, int duration, byte speed)
        {
            ResetForReuse();
            InitBase(graphic, hue, duration, speed);
        }

        public FixedEffect
        (
            World world,
            EffectManager manager,
            uint sourceSerial,
            ushort sourceX,
            ushort sourceY,
            sbyte sourceZ,
            ushort graphic,
            ushort hue,
            int duration,
            byte speed
        ) : this(world, manager, graphic, hue, duration, speed)
        {
            SetSourceBySerial(sourceSerial, sourceX, sourceY, sourceZ);
        }

        private void SetSourceBySerial(uint sourceSerial, ushort sourceX, ushort sourceY, sbyte sourceZ)
        {
            Entity source = World.Get(sourceSerial);

            if (source != null && SerialHelper.IsValid(sourceSerial))
            {
                SetSource(source);
            }
            else
            {
                SetSource(sourceX, sourceY, sourceZ);
            }
        }

        public override void Update()
        {
            EffectSystem.StepFixed(this);
        }
    }
}