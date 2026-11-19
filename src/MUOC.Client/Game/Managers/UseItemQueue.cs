// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.GameObjects;
using MUOC.Utility.Collections;

namespace MUOC.Game.Managers
{
    internal sealed class UseItemQueue
    {
        private readonly Deque<uint> _actions = new Deque<uint>();
        private long _timer;
        private readonly World _world;


        public UseItemQueue(World world)
        {
            _timer = Time.Ticks + 1000;
            _world = world;
        }

        /// <summary>event_loop_idle_wait: a queued use runs in the first Update with Time.Ticks past <see cref="Timer"/>.</summary>
        public bool HasQueued => _actions.Count != 0;

        public long Timer => _timer;

        public void Update()
        {
            if (_timer < Time.Ticks)
            {
                _timer = Time.Ticks + 1000;

                if (_actions.Count == 0)
                {
                    return;
                }

                uint serial = _actions.RemoveFromFront();

                if (_world.Get(serial) != null)
                {
                    if (SerialHelper.IsMobile(serial))
                    {
                        serial |= 0x8000_0000;
                    }

                    GameActions.DoubleClick(_world,serial);
                }
            }
        }

        public void Add(uint serial)
        {
            foreach (uint s in _actions)
            {
                if (serial == s)
                {
                    return;
                }
            }

            _actions.AddToBack(serial);
        }

        public void Clear()
        {
            _actions.Clear();
        }

        public void ClearCorpses()
        {
            for (int i = 0; i < _actions.Count; i++)
            {
                Entity entity = _world.Get(_actions[i]);

                if (entity == null)
                {
                    continue;
                }

                if (entity is Item it && it.IsCorpse)
                {
                    _actions.RemoveAt(i--);
                }
            }
        }
    }
}