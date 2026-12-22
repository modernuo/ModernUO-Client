// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using MUOC.Game.Managers;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    internal sealed class MovingEffect : GameEffect
    {
        public MovingEffect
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
            bool fixedDir,
            int duration,
            byte speed
        ) : base(world, manager, graphic, hue, 0, speed)
        {
            Setup(src, trg, xSource, ySource, zSource, xTarget, yTarget, zTarget, fixedDir, speed);
        }

        /// <summary>A pooled effect set up as the constructor would (effect_pool).</summary>
        internal void Reuse(uint src, uint trg, ushort xSource, ushort ySource, sbyte zSource, ushort xTarget, ushort yTarget,
            sbyte zTarget, ushort graphic, ushort hue, bool fixedDir, byte speed)
        {
            ResetForReuse();
            InitBase(graphic, hue, 0, speed);
            Setup(src, trg, xSource, ySource, zSource, xTarget, yTarget, zTarget, fixedDir, speed);
        }

        public override void ResetForReuse()
        {
            base.ResetForReuse();
            FixedDir = false;
        }

        private void Setup(uint src, uint trg, ushort xSource, ushort ySource, sbyte zSource, ushort xTarget, ushort yTarget,
            sbyte zTarget, bool fixedDir, byte speed)
        {
            FixedDir = fixedDir;

            // we override interval time with speed
            var d = Constants.ITEM_EFFECT_ANIMATION_DELAY * 2;

            IntervalInMs = (uint)(d + (speed * d));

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

        public bool FixedDir;

        /// <summary>Moving effects want a +22 to the X: the state's offset when the effect registers.</summary>
        internal const float START_OFFSET_X = 22;


        public override void Update()
        {
            if (!EffectSystem.StepMoving(this))
            {
                // destroyed by its source before it moved: the legacy update still ran UpdateOffset on the destroyed object,
                // whose state is gone, so it runs here on the object's position and target coordinates as before
                UpdateOffset();
            }
        }


        // the legacy path on a destroyed effect: Destroy dropped the source and target objects, so the effect's own position
        // and target coordinates are the path's ends (it may still arrive and explode). Destroy zeroed the legacy object's
        // offset, so the path starts at the tile; its offset and angle writes went to the destroyed object and are not kept
        // (T9 S7: the offset and angle live in the state, which Destroy deleted).
        internal void UpdateOffset()
        {
            int playerX = World.Player.X;
            int playerY = World.Player.Y;
            int playerZ = World.Player.Z;

            (int sX, int sY, int sZ) = ObjectSource();
            int offsetSourceX = sX - playerX;
            int offsetSourceY = sY - playerY;
            int offsetSourceZ = sZ - playerZ;

            (int tX, int tY, int tZ) = ObjectTarget();
            int offsetTargetX = tX - playerX;
            int offsetTargetY = tY - playerY;
            int offsetTargetZ = tZ - playerZ;

            Vector2 source = new Vector2((offsetSourceX - offsetSourceY) * 22, (offsetSourceX + offsetSourceY) * 22 - offsetSourceZ * 4);

            Vector2 target = new Vector2((offsetTargetX - offsetTargetY) * 22, (offsetTargetX + offsetTargetY) * 22 - offsetTargetZ * 4);

            var distance = (target - source).Length();

            if (distance <= 22)
            {
                RemoveMe();

                return;
            }

            int newOffsetX = (int) (source.X / 22f);
            int newOffsetY = (int) (source.Y / 22f);

            TileOffsetOnMonitorToXY(ref newOffsetX, ref newOffsetY, out int newCoordX, out int newCoordY);

            int newX = playerX + newCoordX;
            int newY = playerY + newCoordY;

            if (newX == tX && newY == tY)
            {
                RemoveMe();

                return;
            }


            IsPositionChanged = true;

            if (newX != sX || newY != sY)
            {
                // TODO: Z is wrong. We have to calculate an average
                SetSource((ushort) newX, (ushort) newY, (sbyte)sZ);
            }
        }


        private void RemoveMe()
        {
            CreateExplosionEffect();

            Destroy();
        }

        internal static void TileOffsetOnMonitorToXY(ref int ofsX, ref int ofsY, out int x, out int y)
        {
            y = 0;

            if (ofsX == 0)
            {
                x = y = ofsY >> 1;
            }
            else if (ofsY == 0)
            {
                x = ofsX >> 1;
                y = -x;
            }
            else
            {
                int absX = Math.Abs(ofsX);
                int absY = Math.Abs(ofsY);
                x = ofsX;

                if (ofsY > ofsX)
                {
                    if (ofsX < 0 && ofsY < 0)
                    {
                        y = absX - absY;
                    }
                    else if (ofsX > 0 && ofsY > 0)
                    {
                        y = absY - absX;
                    }
                }
                else if (ofsX > ofsY)
                {
                    if (ofsX < 0 && ofsY < 0)
                    {
                        y = -(absY - absX);
                    }
                    else if (ofsX > 0 && ofsY > 0)
                    {
                        y = -(absX - absY);
                    }
                }

                if (y == 0 && ofsY != ofsX)
                {
                    if (ofsY < 0)
                    {
                        y = -(absX + absY);
                    }
                    else
                    {
                        y = absX + absY;
                    }
                }

                y /= 2;
                x += y;
            }
        }
    }
}