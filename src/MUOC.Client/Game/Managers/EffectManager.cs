// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Utility;
using MUOC.Utility.Logging;

namespace MUOC.Game.Managers
{
    // Not a LinkedObject: the list links live on GameEffect, so world objects carry no list fields (owner item 5, 2026-11-07).
    internal sealed class EffectManager
    {
        private readonly World _world;

        /// <summary>The oldest effect; newer ones follow through <see cref="GameEffect.Next"/>.</summary>
        public GameEffect Items;

        // the newest effect, so an add is O(1) instead of a walk of the whole list (bursts were O(n²))
        private GameEffect _last;

        /// <summary>The newest effect; older ones precede it through <see cref="GameEffect.Previous"/>.</summary>
        public GameEffect Last => _last;

        public bool IsEmpty => Items == null;

        public EffectManager(World world)
        {
            _world = world;
        }

        // effect_pool: created on first use, so a world with the switch off carries none
        private EffectPool _pool;

        internal EffectPool PoolIfCreated => _pool;

        /// <summary><see cref="GameEffect.Destroy"/>: the effect is unlinked and unregistered; with effect_pool on it waits in the pool.</summary>
        internal void Retire(GameEffect effect)
        {
            if (EffectPool.Enabled)
            {
                (_pool ??= new EffectPool()).Retire(effect, Time.Ticks);
            }
        }

        private T Rent<T>(int kind) where T : GameEffect => EffectPool.Enabled && _pool != null ? (T)_pool.Take(kind, Time.Ticks) : null;

        internal FixedEffect NewFixed(ushort graphic, ushort hue, int duration, byte speed)
        {
            FixedEffect e = Rent<FixedEffect>(EffectPool.Fixed);

            if (e == null)
            {
                return new FixedEffect(_world, this, graphic, hue, duration, speed);
            }

            e.Reuse(graphic, hue, duration, speed);

            return e;
        }

        private FixedEffect NewFixed(bool bySerial, uint source, ushort x, ushort y, sbyte z, ushort graphic, ushort hue, int duration)
        {
            FixedEffect e = Rent<FixedEffect>(EffectPool.Fixed);

            if (e == null)
            {
                return bySerial
                    ? new FixedEffect(_world, this, source, x, y, z, graphic, hue, duration, 0)
                    : new FixedEffect(_world, this, x, y, z, graphic, hue, duration, 0);
            }

            e.Reuse(bySerial, source, x, y, z, graphic, hue, duration, 0);

            return e;
        }

        // the motion step: the player's position for this pass (MovingEffect's path is relative to it), resolved at the
        // first moving step of the pass
        private bool _playerResolved;
        private int _playerX, _playerY, _playerZ;

        /// <summary>The player's position from its mirror record (the object's without one), once per pass.</summary>
        internal (int x, int y, int z) MotionPlayer()
        {
            if (!_playerResolved)
            {
                (_playerX, _playerY, _playerZ) = EffectSystem.PlayerPosition(_world);
                _playerResolved = true;
            }

            return (_playerX, _playerY, _playerZ);
        }

        public void Update()
        {
#if MUOC_DEVTOOLS
            if (AnimFreeze.Effects) return;
#endif
            _playerResolved = false;
            bool track = Loop.VisualDue.Tracking;

            for (GameEffect f = Items; f != null;)
            {
                GameEffect next = f.Next;

                f.Update();

                if (!f.IsDestroyed && f.Distance > _world.ClientViewRange)
                {
                    f.Destroy();
                }
                else if (track && !f.IsDestroyed)
                {
                    EffectSystem.NoteVisualDue(f);
                }

                f = next;
            }

            if (_world.EffectsCheckOn)
            {
                EffectSystem.Check(_world, this);
            }
        }

        /// <summary>Appends <paramref name="effect"/> to the list; it gets its entity first (T8).</summary>
        public void Add(GameEffect effect)
        {
            EffectSystem.Register(effect);
            PushToBack(effect);
        }


        public void CreateEffect
        (
            GraphicEffectType type,
            uint source,
            uint target,
            ushort graphic,
            ushort hue,
            ushort srcX,
            ushort srcY,
            sbyte srcZ,
            ushort targetX,
            ushort targetY,
            sbyte targetZ,
            byte speed,
            int duration,
            bool fixedDir,
            bool doesExplode,
            bool hasparticles,
            GraphicEffectBlendMode blendmode
        )
        {
            if (hasparticles)
            {
                Log.Warn("Unhandled particles in an effects packet.");
            }

            GameEffect effect;

            if (hue != 0)
            {
                hue++;
            }

            duration *= Constants.ITEM_EFFECT_ANIMATION_DELAY;

            switch (type)
            {
                case GraphicEffectType.Moving:
                    if (graphic <= 0)
                    {
                        return;
                    }

                    // TODO: speed == 0 means run at standard frameInterval got from anim.mul?
                    if (speed == 0)
                    {
                        speed++;
                    }

                    MovingEffect moving = Rent<MovingEffect>(EffectPool.Moving);

                    if (moving == null)
                    {
                        moving = new MovingEffect(_world, this, source, target, srcX, srcY, srcZ, targetX, targetY, targetZ, graphic, hue, fixedDir, duration, speed);
                    }
                    else
                    {
                        moving.Reuse(source, target, srcX, srcY, srcZ, targetX, targetY, targetZ, graphic, hue, fixedDir, speed);
                    }

                    moving.Blend = blendmode;
                    moving.CanCreateExplosionEffect = doesExplode;
                    effect = moving;

                    break;

                case GraphicEffectType.DragEffect:

                    if (graphic <= 0)
                    {
                        return;
                    }

                    if (speed == 0)
                    {
                        speed++;
                    }

                    DragEffect drag = Rent<DragEffect>(EffectPool.Drag);

                    if (drag == null)
                    {
                        drag = new DragEffect(_world, this, source, target, srcX, srcY, srcZ, targetX, targetY, targetZ, graphic, hue, duration, speed);
                    }
                    else
                    {
                        drag.Reuse(source, target, srcX, srcY, srcZ, targetX, targetY, targetZ, graphic, hue, duration, speed);
                    }

                    drag.Blend = blendmode;
                    drag.CanCreateExplosionEffect = doesExplode;
                    effect = drag;

                    break;

                case GraphicEffectType.Lightning:
                    LightningEffect lightning = Rent<LightningEffect>(EffectPool.Lightning);

                    if (lightning == null)
                    {
                        lightning = new LightningEffect(_world, this, source, srcX, srcY, srcZ, hue);
                    }
                    else
                    {
                        lightning.Reuse(source, srcX, srcY, srcZ, hue);
                    }

                    effect = lightning;

                    break;

                case GraphicEffectType.FixedXYZ:

                    if (graphic <= 0)
                    {
                        return;
                    }

                    FixedEffect fixedXyz = NewFixed(false, 0, srcX, srcY, srcZ, graphic, hue, duration);
                    fixedXyz.Blend = blendmode;
                    effect = fixedXyz;

                    break;

                case GraphicEffectType.FixedFrom:

                    if (graphic <= 0)
                    {
                        return;
                    }

                    FixedEffect fixedFrom = NewFixed(true, source, srcX, srcY, srcZ, graphic, hue, duration);
                    fixedFrom.Blend = blendmode;
                    effect = fixedFrom;

                    break;

                case GraphicEffectType.ScreenFade:
                    Log.Warn("Unhandled 'Screen Fade' effect.");

                    return;

                default:
                    Log.Warn("Unhandled effect.");

                    return;
            }


            Add(effect);
        }

        public void Clear()
        {
            GameEffect first = Items;

            while (first != null)
            {
                GameEffect n = first.Next;

                first.Destroy();

                first = n;
            }

            Items = null;
            _last = null;
        }

        private void PushToBack(GameEffect item)
        {
            if (item == null)
            {
                return;
            }

            Remove(item);

            if (Items == null)
            {
                Items = item;
            }
            else
            {
                _last.Next = item;
                item.Previous = _last;
            }

            _last = item;
        }

        /// <summary>Unlinks <paramref name="item"/> (GameEffect.Destroy); an effect that is not linked is left as it is.</summary>
        public void Remove(GameEffect item)
        {
            if (item == null)
            {
                return;
            }

            if (item == _last)
            {
                _last = item.Previous;
            }

            if (item == Items)
            {
                Items = Items.Next;

                if (Items != null)
                {
                    Items.Previous = null;
                }
            }
            else
            {
                if (item.Previous != null)
                {
                    item.Previous.Next = item.Next;
                }

                if (item.Next != null)
                {
                    item.Next.Previous = item.Previous;
                }
            }

            item.Next = null;
            item.Previous = null;
        }
    }
}