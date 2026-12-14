// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;

namespace ClassicUO.Game
{
    /// <summary>
    /// Switch <c>mobile_reentry_step</c> (default off). A mobile at the edge of the update range leaves and returns as it or
    /// the player steps: the client's range sweep (or the server's 0x1D) removes it, and the server's 0x78 creates it again
    /// on its new tile, so it disappears and pops back a tile further on. With the switch, a mobile removed at the edge of range
    /// (<see cref="EdgeDistance"/>) less than <see cref="WINDOW_MS"/> ago that returns one tile from where it was is created
    /// on that old tile and walks the step in
    /// (WorldWriter.UpsertMobile). Any return of the same body within the window also keeps step_drain's learned pace.
    /// Farther returns, another body or an older removal appear as before.
    /// <c>CUO_REENTRY_STEP=1|0</c> overrides the switch and <c>CUO_REENTRY_STEP_CHECK=1</c> logs each return with the old
    /// placement (the packet's tile) and the new one, in developer builds.
    /// </summary>
    internal static class ReentryStep
    {
        public const int WINDOW_MS = 2000;

        /// <summary>Tests: the switch (null: the setting, or CUO_REENTRY_STEP in developer builds).</summary>
        internal static bool? OverrideForTests;

#if CUO_DEVTOOLS
        private static readonly bool? s_env = Environment.GetEnvironmentVariable("CUO_REENTRY_STEP") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#endif

        public static bool On
        {
            get
            {
                if (OverrideForTests.HasValue)
                {
                    return OverrideForTests.Value;
                }

#if CUO_DEVTOOLS
                if (s_env.HasValue)
                {
                    return s_env.Value;
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.MobileReentryStep;
            }
        }

        /// <summary>Removals are remembered for the new path or its checker (off: nothing is recorded).</summary>
#if CUO_DEVTOOLS
        public static bool Learning => On || MovementDiagnostics.ReentryStepCheck.On;
#else
        public static bool Learning => On;
#endif

        /// <summary>
        /// A removal this many tiles or more from the player (World.RangeSize) is at the edge of range: the smaller of the
        /// client's view range and the server's update range, less <see cref="EDGE_MARGIN"/>. A mobile removed nearer (a
        /// hide, a mount, a death) is not remembered, so a reveal or a dismount next to the old tile does not walk in.
        /// </summary>
        public static int EdgeDistance(int clientViewRange) => Math.Min(clientViewRange, UPDATE_RANGE) - EDGE_MARGIN;

        // the server's update range (ModernUO's default), and the tiles inside it that still count as the edge (the player's
        // confirmed position can trail a step)
        public const int UPDATE_RANGE = 18;
        public const int EDGE_MARGIN = 2;

        /// <summary>The distance (Chebyshev) of a return from the remembered end position.</summary>
        public static int Distance(in ReentryCache.Entry back, int x, int y) => Math.Max(Math.Abs(back.X - x), Math.Abs(back.Y - y));
    }

    /// <summary>
    /// mobile_reentry_step: the end position of mobiles that were removed, for <see cref="ReentryStep.WINDOW_MS"/>. Written
    /// only at a removal at the edge of range (WorldWriter.RemoveMobile and SweepMobile), read when a mobile is created; a
    /// hit consumes its entry.
    /// <see cref="Capacity"/> entries (12 KiB per World, no allocation after construction) scanned linearly: only removals
    /// and creations touch it, never a frame. A save takes the serial's own entry, else a free slot (never used, or freed by
    /// a take), else overwrites the oldest entry. Cleared with the world (map change, login, world clear). Main thread.
    /// </summary>
    internal sealed partial class ReentryCache
    {
        public const int Capacity = 256;

        public struct Entry
        {
            public uint Serial;
            public uint Time;
            public ushort Body;
            public ushort X, Y;
            public sbyte Z;
            public byte Direction;
            // step_drain's learned pace, so a mobile that flickers at the edge of range does not learn it again each time
            public ClassicUO.Ecs.StepCadence Cadence;
        }

        private readonly Entry[] _entries = new Entry[Capacity];

        public void Save(uint serial, ushort body, int x, int y, sbyte z, byte direction, in ClassicUO.Ecs.StepCadence cadence, uint now)
        {
            if (serial == 0)
            {
                return;
            }

            // the serial's own entry, else a free slot, else the oldest entry
            int slot = -1, free = -1, oldest = 0;
            uint oldestAge = 0;

            for (int i = 0; i < Capacity; i++)
            {
                ref readonly Entry e = ref _entries[i];

                if (e.Serial == serial)
                {
                    slot = i;

                    break;
                }

                if (e.Serial == 0)
                {
                    if (free < 0)
                    {
                        free = i;
                    }
                }
                else if (now - e.Time > oldestAge)
                {
                    oldestAge = now - e.Time;
                    oldest = i;
                }
            }

            if (slot < 0)
            {
                slot = free >= 0 ? free : oldest;
            }

            _entries[slot] = new Entry { Serial = serial, Time = now, Body = body, X = (ushort)x, Y = (ushort)y, Z = z, Direction = direction, Cadence = cadence };
        }

        /// <summary>The entry of <paramref name="serial"/> with this body, removed at most <see cref="ReentryStep.WINDOW_MS"/>
        /// before <paramref name="now"/>; consumed whether it is returned or too old.</summary>
        public bool TryTake(uint serial, ushort body, uint now, out Entry entry)
        {
            entry = default;

            if (serial == 0)
            {
                return false;
            }

            for (int i = 0; i < Capacity; i++)
            {
                if (_entries[i].Serial != serial)
                {
                    continue;
                }

                Entry e = _entries[i];
                _entries[i] = default;

                if (e.Body != body || now - e.Time > ReentryStep.WINDOW_MS)
                {
                    return false;
                }

                entry = e;

                return true;
            }

            return false;
        }

        public void Clear()
        {
            Array.Clear(_entries);
        }
    }
}
