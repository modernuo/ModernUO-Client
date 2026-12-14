// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game
{
    /// <summary>
    /// effect_pool: reuses the <see cref="GameEffect"/> objects a world drops (destroyed by their duration, arrival, range or a
    /// clear) for the effect packets that follow (<see cref="Managers.EffectManager.CreateEffect"/>). Every effect packet used
    /// to allocate an effect, 20 to 50 a second in a PvP fight.
    ///
    /// Lifetime rules, as <see cref="ItemPool"/>'s: <see cref="GameEffect.Destroy"/> retires an effect (already unlinked from
    /// the manager's list, its tile and its mirror entity) into a per-kind FIFO, where it stays for at least
    /// <see cref="QuarantineMs"/> before <see cref="Take"/> hands it out, so per-frame holders (render lists, the frame's draw
    /// submissions) have dropped it. A taken effect is reset to the constructor's state (<see cref="GameEffect.ResetForReuse"/>,
    /// every instance field; a reflection unit test fails when one is left out) and bumps <see cref="GameObject.Incarnation"/>.
    ///
    /// Each kind keeps at most <see cref="MaxPerKind"/> effects (the rest are left to the collector): four kinds at about 400 B
    /// per effect is about 0.4 MB when all are full. The pool is per
    /// <see cref="Managers.EffectManager"/>, so a new world starts empty.
    /// </summary>
    internal sealed class EffectPool
    {
        public const int MaxPerKind = 256;
        public const uint QuarantineMs = 2000;

        public const int Moving = 0, Drag = 1, Lightning = 2, Fixed = 3, Kinds = 4;

        private struct Entry
        {
            public GameEffect Effect;
            public uint Tick;
        }

        private readonly Queue<Entry>[] _queues = new Queue<Entry>[Kinds];

        /// <summary>Session counts (the tests): retired, handed out again, left out (kind full).</summary>
        public long Retired, Reused, Overflow;

#if CUO_DEVTOOLS
        // CUO_EFFECT_POOL=1|0 overrides the setting in developer builds
        private static readonly bool? _env = Environment.GetEnvironmentVariable("CUO_EFFECT_POOL") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#else
        private static readonly bool? _env = null;
#endif

        /// <summary>Tests: the switch (null: the setting).</summary>
        [ThreadStatic] internal static bool? OverrideForTests;

        public static bool Enabled => OverrideForTests ?? _env ?? Settings.GlobalSettings?.EffectPool == true;

        public int Count(int kind) => _queues[kind]?.Count ?? 0;

        /// <summary>The kind's queue index, -1 for a subclass the pool does not know (never retired).</summary>
        public static int KindOf(GameEffect effect) => effect switch
        {
            MovingEffect => Moving,
            DragEffect => Drag,
            LightningEffect => Lightning,
            FixedEffect => Fixed,
            _ => -1
        };

        /// <summary>A destroyed effect goes into its kind's quarantine (a full kind leaves it to the collector).</summary>
        public void Retire(GameEffect effect, uint now)
        {
            if (effect.InEffectPool || !effect.IsDestroyed)
            {
                return;
            }

            int kind = KindOf(effect);

            if (kind < 0)
            {
                return;
            }

            Queue<Entry> q = _queues[kind] ??= new Queue<Entry>(MaxPerKind);

            if (q.Count >= MaxPerKind)
            {
                Overflow++;

                return;
            }

            effect.InEffectPool = true;
            q.Enqueue(new Entry { Effect = effect, Tick = now });
            Retired++;
        }

        /// <summary>The oldest retired effect of <paramref name="kind"/> past its quarantine (not yet reset: the kind's Reuse
        /// does that), or null: allocate one.</summary>
        public GameEffect Take(int kind, uint now)
        {
            Queue<Entry> q = _queues[kind];

            if (q == null || q.Count == 0 || now - q.Peek().Tick < QuarantineMs)
            {
                return null;
            }

            GameEffect effect = q.Dequeue().Effect;
            effect.InEffectPool = false;
            Reused++;

            return effect;
        }
    }
}
