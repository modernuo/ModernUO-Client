// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System.Collections.Generic;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.UI.Gumps;
using MUOC.Network;
using MUOC.Network.Encryption;
using MUOC.Utility.Logging;

namespace MUOC.Game.Managers
{
    internal class WMapEntity
    {
        public WMapEntity(uint serial)
        {
            Serial = serial;

            //var mob = World.Mobiles.Get(serial);

            //if (mob != null)
            //    GetName();
        }

        public bool IsGuild;
        public uint LastUpdate;
        public string Name;
        public readonly uint Serial;
        public int X, Y, HP, Map;

        internal const int HEALTH_UNKNOWN = -1;
        // Someone in the party and the guild gets both position packets in turn, several a second, and only the guild one has
        // the health. It is kept over the other's, but not for long after the last one.
        internal const uint HEALTH_KEPT_MS = 2000;

        private int _health = HEALTH_UNKNOWN;
        private uint _healthTicks;

        /// <summary>The last health received, in percent, or <see cref="HEALTH_UNKNOWN"/>. <see cref="HP"/> is 0 for both a dead
        /// character and an unknown health.</summary>
        internal int Health => Time.Ticks - _healthTicks <= HEALTH_KEPT_MS ? _health : HEALTH_UNKNOWN;

        internal void SetHealth(int percent)
        {
            _health = percent;
            _healthTicks = Time.Ticks;
        }

        //public string GetName()
        //{
        //    Entity e = World.Get(Serial);

        //    if (e != null && !e.IsDestroyed && !string.IsNullOrEmpty(e.Name) && Name != e.Name)
        //    {
        //        Name = e.Name;
        //    }

        //    return string.IsNullOrEmpty(Name) ? "<out of range>" : Name;
        //}
    }

    internal sealed class WorldMapEntityManager
    {
        private uint _lastUpdate, _lastPacketSend, _lastPacketRecv;
        private readonly List<WMapEntity> _toRemove = new List<WMapEntity>();
        private readonly World _world;

        public WorldMapEntityManager(World world) { _world = world; }

        public bool Enabled
        {
            get
            {
                return ProfileManager.CurrentProfile != null && ProfileManager.CurrentProfile.WorldMapShowParty &&
                        WorldMapGump.IsOpen;
            }
        }

        public readonly Dictionary<uint, WMapEntity> Entities = new Dictionary<uint, WMapEntity>();

        /// <summary>W5: whether <see cref="AddOrUpdate"/> without from_packet does anything now (a party/guild position
        /// packet within 10 s, and <see cref="Enabled"/>). World.Update asks once per frame instead of per ally.</summary>
        public bool AcceptsLocalUpdates => _lastPacketRecv >= Time.Ticks && Enabled;

        /// <summary>worldmap_idle_loop: the next party/guild query goes out in the first Update with Time.Ticks past this.</summary>
        public long NextQueryTick => _lastPacketSend;

        /// <summary>worldmap_idle_loop: the next stale-entity prune runs in the first Update with Time.Ticks past this.</summary>
        public long NextPruneTick => (long)_lastUpdate - 1;

        public void SetEnable(bool v)
        {
            if (v)
            {
                RequestServerPartyGuildInfo(true);
            }
        }

        public void AddOrUpdate
        (
            uint serial,
            int x,
            int y,
            int hp,
            int map,
            bool isguild,
            string name = null,
            bool from_packet = false,
            bool healthKnown = true
        )
        {
            if (from_packet)
            {
                _lastPacketRecv = Time.Ticks + 10000;
            }
            else if (_lastPacketRecv < Time.Ticks)
            {
                return;
            }

            if (!Enabled)
            {
                return;
            }

            if (string.IsNullOrEmpty(name))
            {
                Entity ent = _world.Get(serial);

                if (ent != null && !string.IsNullOrEmpty(ent.Name))
                {
                    name = ent.Name;
                }
            }

            if (!Entities.TryGetValue(serial, out WMapEntity entity) || entity == null)
            {
                entity = new WMapEntity(serial)
                {
                    X = x, Y = y, HP = hp, Map = map,
                    LastUpdate = Time.Ticks + 1000,
                    IsGuild = isguild,
                    Name = name
                };

                Entities[serial] = entity;
            }
            else
            {
                entity.X = x;
                entity.Y = y;
                entity.HP = hp;
                entity.Map = map;
                entity.IsGuild = isguild;
                entity.LastUpdate = Time.Ticks + 1000;

                if (string.IsNullOrEmpty(entity.Name) && !string.IsNullOrEmpty(name))
                {
                    entity.Name = name;
                }
            }

            if (healthKnown)
            {
                entity.SetHealth(hp);
            }
        }

        public void Remove(uint serial)
        {
            if (Entities.ContainsKey(serial))
            {
                Entities.Remove(serial);
            }
        }

        public void RemoveUnupdatedWEntity()
        {
            if (_lastUpdate > Time.Ticks)
            {
                return;
            }

            _lastUpdate = Time.Ticks + 1000;

            long ticks = Time.Ticks - 1000;

            foreach (WMapEntity entity in Entities.Values)
            {
                if (entity.LastUpdate < ticks)
                {
                    _toRemove.Add(entity);
                }
            }

            if (_toRemove.Count != 0)
            {
                foreach (WMapEntity entity in _toRemove)
                {
                    Entities.Remove(entity.Serial);
                }

                _toRemove.Clear();
            }
        }

        public WMapEntity GetEntity(uint serial)
        {
            Entities.TryGetValue(serial, out WMapEntity entity);

            return entity;
        }

        public void RequestServerPartyGuildInfo(bool force = false)
        {
            if (!force && !Enabled)
            {
                return;
            }

            if (_world.InGame && _lastPacketSend < Time.Ticks)
            {
                //GameActions.Print($"SENDING PACKET! {Time.Ticks}");

                _lastPacketSend = Time.Ticks + 250;

                //if (!force && !_can_send)
                //{
                //    return;
                //}

                NetClient.Socket.Send_QueryGuildPosition();

                if (_world.Party != null && _world.Party.Leader != 0)
                {
                    foreach (PartyMember e in _world.Party.Members)
                    {
                        if (e != null && SerialHelper.IsValid(e.Serial))
                        {
                            Mobile mob = _world.FindMobile(e.Serial);

                            if (mob == null || mob.Distance > _world.ClientViewRange)
                            {
                                NetClient.Socket.Send_QueryPartyPosition();

                                break;
                            }
                        }
                    }
                }
            }
        }

        public void Clear()
        {
            Entities.Clear();
            SetEnable(false);
        }
    }
}