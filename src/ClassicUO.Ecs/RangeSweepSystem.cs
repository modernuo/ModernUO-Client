// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ClassicUO.Ecs
{
    /// <summary>The range rule of <c>GameObject.Distance</c> in one place: Chebyshev distance from the range centre.</summary>
    public static class RangeSweepRules
    {
        public static bool Beyond(int x, int y, int cx, int cy, int range)
        {
            return Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) > range;
        }
    }

    /// <summary>
    /// T5c: the 50 ms range sweep's selection, over the <see cref="Position"/> components alone. Read-only over the store: the
    /// caller removes through the funnel afterwards (a removal destroys entities, so scan and removals are separate phases).
    /// A mobile with queued steps is not decided here (<c>GameObject.Distance</c> uses the last step's tile, which the ECS does
    /// not hold): it is appended to <c>stepping</c> and the caller applies <see cref="RangeSweepRules.Beyond"/> to that tile.
    /// The order of the lists is the store's own and says nothing (<see cref="RecordQueries"/>): the caller sorts them into table
    /// order or asks only what they contain. Zero allocation after warm-up.
    /// </summary>
    public sealed class RangeSweepSystem
    {
        private readonly RecordQueries _queries;

        public RangeSweepSystem(RecordStore store)
        {
            _queries = new RecordQueries(store);
        }

        /// <summary>ClassicUO's <c>SerialHelper.IsValid</c>: a container serial that names a real mobile or item. Anything else (0, or the 0x80000000 | serial of a dying mobile) puts the item on the ground.</summary>
        private static bool IsValidSerial(uint serial) => serial > 0 && serial < 0x80000000;

        /// <summary>Entities seen by the last collect.</summary>
        public int Scanned { get; private set; }

        /// <summary>
        /// Mobiles beyond <paramref name="range"/> of (<paramref name="cx"/>, <paramref name="cy"/>) by their position go to
        /// <paramref name="beyond"/>; mobiles with queued steps (<see cref="MobileClockFlags.Stepping"/>) go to
        /// <paramref name="stepping"/> whatever their position. <paramref name="player"/> is never selected.
        /// </summary>
        public void CollectMobiles(int cx, int cy, int range, uint player, List<uint> beyond, List<uint> stepping)
        {
            var visitor = new MobileVisitor { X = cx, Y = cy, Range = range, Player = player, Beyond = beyond, Stepping = stepping };

            Scanned = _queries.SweepMobiles(ref visitor);
        }

        private struct MobileVisitor : IRecordVisitor<Serial, Position, MobileClock>
        {
            public int X, Y, Range;
            public uint Player;
            public List<uint> Beyond, Stepping;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial id, in Position position, in MobileClock clock)
            {
                uint serial = id.Value;

                if (serial == Player)
                {
                    return;
                }

                if ((clock.Flags & MobileClockFlags.Stepping) != 0)
                {
                    Stepping.Add(serial);
                }
                else if (RangeSweepRules.Beyond(position.X, position.Y, X, Y, Range))
                {
                    Beyond.Add(serial);
                }
            }
        }

        /// <summary>Ground items (legacy <c>OnGround</c>: no valid container serial) beyond <paramref name="range"/> by their position go to <paramref name="beyond"/>.</summary>
        public void CollectItems(int cx, int cy, int range, List<uint> beyond)
        {
            var visitor = new ItemVisitor { X = cx, Y = cy, Range = range, Beyond = beyond };

            Scanned = _queries.SweepGroundItems(ref visitor);

            // Item.OnGround is "the container serial is not valid": a dying mobile's equipment is re-keyed to 0x80000000 | serial
            // and stays EquippedOn without the OnGround tag, but the legacy sweep still treats it as a ground item
            _queries.SweepWornItems(ref visitor);
            _queries.SweepContainedItems(ref visitor);
        }

        private struct ItemVisitor : IRecordVisitor<Serial, Position>, IParentedItemVisitor<EquippedOn>, IParentedItemVisitor<ContainedIn>
        {
            public int X, Y, Range;
            public List<uint> Beyond;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in Position position)
            {
                if (RangeSweepRules.Beyond(position.X, position.Y, X, Y, Range))
                {
                    Beyond.Add(serial.Value);
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in Position position, in EquippedOn parent, bool onGround)
            {
                if (!IsValidSerial(parent.Parent) && !onGround)
                {
                    Visit(in serial, in position);
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in Position position, in ContainedIn parent, bool onGround)
            {
                if (!IsValidSerial(parent.Parent) && !onGround)
                {
                    Visit(in serial, in position);
                }
            }
        }

        /// <summary>The world-map pass's first half: mobiles whose pushed notoriety is <paramref name="ally"/>.</summary>
        public void CollectAllies(byte ally, List<uint> allies)
        {
            var visitor = new AllyVisitor { Ally = ally, Allies = allies };
            _queries.SweepInputs(ref visitor);
        }

        private struct AllyVisitor : IRecordVisitor<Serial, MobileInputs>
        {
            public byte Ally;
            public List<uint> Allies;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in MobileInputs inputs)
            {
                if (inputs.Notoriety == Ally)
                {
                    Allies.Add(serial.Value);
                }
            }
        }
    }
}
