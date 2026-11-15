// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using MUOC.Game.GameObjects;

namespace MUOC.Game.Managers
{
    internal sealed class HouseManager
    {
        private readonly Dictionary<uint, House> _houses = new Dictionary<uint, House>();
        private readonly World _world;

        public HouseManager(World world)
        {
            _world = world;
        }

        // The concrete collection, so foreach uses its struct enumerator: through IReadOnlyCollection it boxed one per
        // walk, and the world map walks the houses every frame.
        public Dictionary<uint, House>.ValueCollection Houses => _houses.Values;

        public void Add(uint serial, House revision)
        {
            _houses[serial] = revision;
        }

        public bool TryGetHouse(uint serial, out House house)
        {
            return _houses.TryGetValue(serial, out house);
        }

        public bool TryToRemove(Item multi, int distance)
        {
            uint serial = multi.Serial;

            if (!IsHouseInRange(multi, distance))
            {
                if (_houses.TryGetValue(serial, out House house))
                {
                    house.ClearComponents();
                    _houses.Remove(serial);
                }


                return true;
            }

            return false;
        }

        public bool IsHouseInRange(Item multi, int distance)
        {
            if (TryGetHouse(multi.Serial, out _))
            {
                int currX = _world.RangeSize.X;
                int currY = _world.RangeSize.Y;

                //if (World.Player.IsMoving)
                //{
                //    Mobile.Step step = World.Player.Steps.Back();

                //    currX = step.X;
                //    currY = step.Y;
                //}
                //else
                //{
                //    currX = World.Player.X;
                //    currY = World.Player.Y;
                //}

                // T9 slice 3: the range sweep asks this for a destroyed multi the table still holds
                // (World.DestroyedHeldMultiBeyond), and a live lookup would answer "in range" and keep its house: the caller's
                // multi decides, destroyed or not
                distance += multi.MultiDistanceBonus;

                return Math.Abs(multi.X - currX) <= distance && Math.Abs(multi.Y - currY) <= distance;
            }

            return false;
        }

        public bool EntityIntoHouse(uint house, GameObject obj)
        {
            if (obj != null && TryGetHouse(house, out _))
            {
                Item found = _world.FindItem(house);

                if (found == null || !found.MultiInfo.HasValue)
                {
                    return true;
                }

                int minX = found.X + found.MultiInfo.Value.X;
                int maxX = found.X + found.MultiInfo.Value.Width;
                int minY = found.Y + found.MultiInfo.Value.Y;
                int maxY = found.Y + found.MultiInfo.Value.Height;

                return obj.X >= minX && obj.X <= maxX && obj.Y >= minY && obj.Y <= maxY;
            }

            return false;
        }

        public void Remove(uint serial)
        {
            if (TryGetHouse(serial, out House house))
            {
                house.ClearComponents();
                _houses.Remove(serial);
            }
        }

        /// <summary>
        /// T9 S9 (Codex audit P2 #1): the house placement preview's serial (GameScene.CreatePlacementPreview), keying its house
        /// here and its preview record in WorldEcs.Previews. Not a world serial, and not a preview gump's (0, 1,
        /// 0x4000_0000 + layer): with 0 it took the race-change gump's mobile record when both were open.
        /// </summary>
        public const uint PLACEMENT_PREVIEW_SERIAL = 0xFFFF_FFFE;

        public void RemoveMultiTargetHouse()
        {
            if (_houses.TryGetValue(PLACEMENT_PREVIEW_SERIAL, out House house))
            {
                house.ClearComponents();
                _houses.Remove(PLACEMENT_PREVIEW_SERIAL);
            }
        }


        public bool Exists(uint serial)
        {
            return _houses.ContainsKey(serial);
        }

        public void Clear()
        {
            foreach (KeyValuePair<uint, House> house in _houses)
            {
                house.Value.ClearComponents();
            }

            _houses.Clear();
        }
    }
}