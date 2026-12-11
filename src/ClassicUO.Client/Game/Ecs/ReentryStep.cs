// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game
{
    /// <summary>
    /// Switch <c>mobile_reentry_step</c> (default off). A mobile at the edge of the update range leaves and returns as it or
    /// the player steps: the client's range sweep (or the server's 0x1D) removes it, and the server's 0x78 creates it again
    /// on its new tile, so it disappears and pops back a tile further on. With the switch, a mobile removed less than
    /// <see cref="WINDOW_MS"/> ago that returns one tile from where it was is created on that old tile and walks the step in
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

        public static bool Check = Environment.GetEnvironmentVariable("CUO_REENTRY_STEP_CHECK") == "1";
#else
        public const bool Check = false;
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
        public static bool Learning => On || Check;

        /// <summary>The distance (Chebyshev) of a return from the remembered end position.</summary>
        public static int Distance(in ReentryCache.Entry back, int x, int y) => Math.Max(Math.Abs(back.X - x), Math.Abs(back.Y - y));

        /// <summary>A return one tile from the remembered end position: the step that is walked in.</summary>
        public static bool Adjacent(in ReentryCache.Entry back, int x, int y) => Distance(in back, x, y) == 1;

        public static long Returns, Stepped, Same, Far;

#if CUO_DEVTOOLS
        private static long _nextSummary;

        /// <summary>CUO_REENTRY_STEP_CHECK: a remembered mobile is created again; the old placement next to the new.</summary>
        public static void Compare(uint serial, in ReentryCache.Entry back, int x, int y, uint now)
        {
            bool adjacent = Adjacent(in back, x, y);

            if (Returns <= 20 || !adjacent)
            {
                string neu = adjacent ? $"created at {back.X},{back.Y} and steps to {x},{y}" : $"appears at {x},{y} ({Distance(in back, x, y)} tiles away)";
                Log.Info($"[reentry-step-check] 0x{serial:X8} back after {now - back.Time} ms: was at {back.X},{back.Y} | old: appears at {x},{y} | new: {neu}");
            }

            if (Time.Ticks >= _nextSummary)
            {
                _nextSummary = Time.Ticks + 5000;
                Log.Info(Summary());
            }
        }
#endif

        public static void Note(int distance)
        {
            Returns++;

            if (distance == 1)
            {
                Stepped++;
            }
            else if (distance == 0)
            {
                Same++;
            }
            else
            {
                Far++;
            }
        }

        public static string Summary() =>
            $"[reentry-step-check] mobile_reentry_step {(On ? "on" : "off")}: returns within {WINDOW_MS} ms {Returns} (one tile away {Stepped}, same tile {Same}, farther {Far})";
    }

    /// <summary>
    /// mobile_reentry_step: the end position of mobiles that were removed, for <see cref="ReentryStep.WINDOW_MS"/>. Written
    /// only at a removal (WorldWriter.RemoveMobile and SweepMobile), read when a mobile is created; a hit consumes its entry.
    /// A ring of <see cref="Capacity"/> entries (12 KiB per World, no allocation after construction) scanned linearly: only
    /// removals and creations touch it, never a frame. The oldest entry is overwritten when the ring is full. Cleared with
    /// the world (map change, login, world clear). Main thread.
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
        private int _next;

        public void Save(uint serial, ushort body, int x, int y, sbyte z, byte direction, in ClassicUO.Ecs.StepCadence cadence, uint now)
        {
            if (serial == 0)
            {
                return;
            }

            int slot = -1;

            for (int i = 0; i < Capacity; i++)
            {
                if (_entries[i].Serial == serial)
                {
                    slot = i;

                    break;
                }
            }

            if (slot < 0)
            {
                slot = _next;
                _next = (_next + 1) % Capacity;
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
            _next = 0;
        }
    }
}
