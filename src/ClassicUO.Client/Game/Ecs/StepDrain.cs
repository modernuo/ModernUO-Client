// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;
using StepsComponent = ClassicUO.Ecs.Steps;

namespace ClassicUO.Game
{
    /// <summary>
    /// Switch <c>step_drain</c> (default off): a non-local mobile's step lasts the server's learned step pace instead of the
    /// fixed MovementSpeed table time with the old "treat as mounted when steps are queued" guess. ModernUO paces NPCs on
    /// their AI move clock (max(50 ms, the move speed), with the Running bit whenever that is faster than a walk), so their
    /// steps come faster or slower than the table, and the old timing backed the queue up to MAX_STEP_COUNT and snapped.
    /// Players are held to the table by the server, so their learned pace is the table.
    /// <para>
    /// The pace is learned from the arrival times of move packets (<see cref="NoteArrival"/>, from WorldWriter.UpsertMobile)
    /// and fixed for the front step the first time it runs (<see cref="Duration"/>, WorldWriter.FixStepDuration); StepRules
    /// then completes the step after exactly that duration, and the next queued step starts where it was due (at most one
    /// frame of carry), so the frame quantisation does not stretch a walk. <c>CUO_STEP_DRAIN=1|0</c> overrides the switch and
    /// <c>CUO_STEP_DRAIN_CHECK=1</c> runs the old timing next to the new one, in developer builds.
    /// </para>
    /// </summary>
    internal static class StepDrain
    {
        // a step never shorter than this (ModernUO's AI move floor is 50 ms)
        public const int MIN_MS = 50;

        // move packets closer than this are one server tick's burst: no sample
        public const int BURST_MS = 25;

        // a longer gap between move packets is a pause: the samples restart
        public const int RESET_GAP_MS = 1000;

        // samples before a learned pace is used (the table until then)
        public const int LEARN_SAMPLES = 5;

        // the upper quartile is over the newest RECENT samples, the mean over all of them (StepCadence.SAMPLES)
        public const int RECENT = 5;

        // a learned pace at or above this share of the table is the table: arrival jitter around a table-paced player.
        // LEARN_SAMPLES back-to-back samples put the mean within 2 * jitter / 5 of the true pace, so a player held to the
        // table reaches 70 % only with arrival jitter over 3/4 of the table (75 ms when mounted and running)
        public const int SNAP_PCT = 70;

        // a step with a move queued behind it, while late, lasts this share of its pace
        public const int DRAIN_PCT = 75;

        // a backlog: with k >= BACKLOG_MOVES moves queued behind it a late step lasts 1/k of its pace (half with two, as the
        // switch-off timing's "mounted when queued" guess with one), and a fixed front step is judged again (CutBacklog)
        public const int BACKLOG_MOVES = 2;

        // the speed-up fast path (FastPace), at any learned pace before it: the newest FAST_SAMPLES samples all below the snap
        // pace (SNAP_PCT of the table) and their mean at least FAST_MARGIN_MS below it; and the run of short samples they end
        // starts after a sample no longer than FAST_LEAD_PCT of the table (none: 0, Cadence decides).
        // Jitter: three back-to-back samples span at least 3P - 2J for a pace P and arrival jitter J, so a walker held to the
        // table P qualifies only with J over 0.45 P + 1.5 FAST_MARGIN_MS: 225 ms walking, 135 ms running or mounted, 90 ms
        // mounted and running.
        // Stalls: the moves held by a stall arrive together at its end, the first one closing a sample as long as the stall
        // and the others giving short ones. Three short ones in a row need three held moves (two held moves and the next
        // on-time one give two), so a stall longer than three table steps: its sample is over FAST_LEAD_PCT of the table and
        // starts the run, whatever the mode and however many moves it holds. A stall over RESET_GAP_MS restarts the samples,
        // so its run of held moves has no sample before it. The lead limit (FastLeadPct) is two table steps, not three, for
        // the margin: with arrival jitter up to FAST_JITTER_MS a stall of 2-2.5 steps and its catch-up can still give three
        // short samples where twice the jitter reaches the snap margin (30% of the table: running or mounted, about 1 in
        // 150 such stalls at 250%, none at 200%). On foot (table 400) twice that jitter stays inside the margin, so the
        // limit is FAST_LEAD_WIDE_PCT (1000 ms, RESET_GAP_MS): a ModernUO NPC wanders one tile on a quarter of its
        // 400-500 ms AI ticks, so the last wander move before a charge is often two ticks back (800-1000 ms). The on-foot
        // result (no short stall fires) holds for arrival jitter up to FAST_JITTER_MS; above it (wifi-class, +-80-120 ms)
        // about 0.3-1.2% of stalls of 1.8-3 table steps fire, one or two steps at a short pace: an accepted cost.
        // A held run is armed from FAST_LEAD_PCT in every mode (StepCadence.Held).
        public const int FAST_SAMPLES = 3;
        public const int FAST_MARGIN_MS = 30;
        public const int FAST_LEAD_PCT = 200;
        public const int FAST_LEAD_WIDE_PCT = 250;
        public const int FAST_JITTER_MS = 60;

        /// <summary>The longest lead sample (% of the table) before the fast path's run: <see cref="FAST_LEAD_WIDE_PCT"/> where
        /// twice <see cref="FAST_JITTER_MS"/> fits inside the snap margin (on foot), else <see cref="FAST_LEAD_PCT"/>.</summary>
        public static int FastLeadPct(int table) =>
            table * (100 - SNAP_PCT) >= 2 * FAST_JITTER_MS * 100 ? FAST_LEAD_WIDE_PCT : FAST_LEAD_PCT;

        // step_pace_slow: a learned pace above this share of the table is slower than the table (jitter around a table pace
        // stays the table), and a step never lasts longer than SLOW_MAX_MS (a longer gap is a pause, RESET_GAP_MS)
        public const int SLOW_PCT = 115;
        public const int SLOW_MAX_MS = RESET_GAP_MS;

        // step_pace_slow: a slowed step's walk frames are at most this share of CHARACTER_ANIMATION_DELAY apart
        public const int SLOW_FRAME_MAX_PCT = 250;

        // step_pace_slow: only a steady pace is stretched: all StepCadence.SAMPLES samples lie within STEADY_PCT % of their
        // median, or within STEADY_MIN_MS. An NPC moves on its AI timer, so its intervals differ only by server tick and
        // network jitter: with +-30 ms on each arrival (+-60 ms per interval) 94 % of eight-sample windows qualify at any pace
        // from 460 ms (the slowest stretched walk) to 800 ms; the floor covers the short paces, the share the long ones. A
        // player tapping a walk with gaps of 500-1000 ms qualifies in about one window in 8000 (five samples within 20 %, the
        // first try, in one of 30, which stretched a 30-move tap walk in two of three seeds). One network stall keeps the pace
        // unsteady until it leaves the eight samples.
        public const int STEADY_PCT = 12;
        public const int STEADY_MIN_MS = 100;

        /// <summary>Tests: the switch (null: the setting, or CUO_STEP_DRAIN in developer builds).</summary>
        internal static bool? OverrideForTests;

        /// <summary>Tests: step_pace_slow (null: the setting, or CUO_STEP_PACE_SLOW in developer builds).</summary>
        internal static bool? SlowOverrideForTests;

#if CUO_DEVTOOLS
        private static readonly bool? s_env = Environment.GetEnvironmentVariable("CUO_STEP_DRAIN") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };

        private static readonly bool? s_slowEnv = Environment.GetEnvironmentVariable("CUO_STEP_PACE_SLOW") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };

        public static bool Check = Environment.GetEnvironmentVariable("CUO_STEP_DRAIN_CHECK") == "1";
#else
        public const bool Check = false;
#endif

        /// <summary>step_pace_slow: only with step_drain on (the pace it uses is step_drain's).</summary>
        public static bool SlowOn
        {
            get
            {
                if (!On)
                {
                    return false;
                }

                if (SlowOverrideForTests.HasValue)
                {
                    return SlowOverrideForTests.Value;
                }

#if CUO_DEVTOOLS
                if (s_slowEnv.HasValue)
                {
                    return s_slowEnv.Value;
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.StepPaceSlow;
            }
        }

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
                return Settings.GlobalSettings != null && Settings.GlobalSettings.StepDrain;
            }
        }

        /// <summary>Arrivals are recorded for the new path or its checker (off: the record is as before the switch).</summary>
        public static bool Learning => On || Check;

        public static byte Mode(bool run, bool mounted) => (byte)(1 | (run ? 2 : 0) | (mounted ? 4 : 0));

        /// <summary>
        /// One accepted packet of a non-local mobile at <paramref name="now"/>. A move samples the time since the sample
        /// anchor (the last sampled move) and moves the anchor there. A move right after a turn-only packet (ModernUO lets
        /// a player's step after a turn go at once) or within <see cref="BURST_MS"/> of the anchor (one server tick) is
        /// folded: no sample, the anchor stays, so the next sample spans it as if it were no move. The samples are thus
        /// back-to-back spans: their mean is the anchors' span over their count, which arrival jitter cannot shorten by more
        /// than twice the jitter over the count, and which a folded move only lengthens. A move after a turn whose sample is
        /// at or above the snap pace is not folded: an early step after a turn only shortens a sample, and this one is no
        /// faster than the snap (an NPC's turn packet before a wander move would otherwise join it to the wander's long
        /// gap, making a lead the fast path refuses). A pause or a new run/mount mode restarts the samples.
        /// <para>
        /// Held moves: after a stall (a pause, or a sample over <see cref="FAST_LEAD_PCT"/>% of the table) the moves the
        /// connection held arrive together and their samples say nothing of the pace. The sample at or above the snap pace
        /// that closes that run of short samples first removes the run's samples, so the pace after the run is the one
        /// before the stall (held moves are not folded further: a fold would join two of them into one sample at the pace
        /// and close the run early). A real charge after a pause still learns from its run as it goes (<see cref="Cadence"/>),
        /// and drops it only once it slows to the pace again.
        /// </para>
        /// </summary>
        public static void NoteArrival(ref StepCadence c, uint now, bool moved, bool run, bool mounted)
        {
            if (!moved)
            {
                c.TurnSinceMove = c.Mode != 0;

                return;
            }

            byte mode = Mode(run, mounted);
            int pause = (int)(now - c.LastMove);
            int gap = (int)(now - c.Anchor);

            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);

            if (c.Mode != mode || pause < 0 || pause > RESET_GAP_MS || gap < 0)
            {
                bool stall = c.Mode == mode && pause > 0;
                c.Samples = default;
                c.Count = 0;
                c.Next = 0;
                c.Mode = mode;
                c.Anchor = now;
                c.Held = (byte)(stall ? 1 : 0);
                c.HeldUntil = stall ? now + (uint)(Math.Min(pause, RESET_GAP_MS) + table) : 0;
            }
            else if (gap >= BURST_MS && (!c.TurnSinceMove || gap * 100 >= table * SNAP_PCT))
            {
                if (c.Held != 0)
                {
                    if (gap * 100 >= table * SNAP_PCT)
                    {
                        DropNewest(ref c, c.Held - 1);
                        c.Held = 0;
                        c.HeldUntil = 0;
                    }
                    else if ((int)(now - c.HeldUntil) > 0)
                    {
                        // longer than the stall's held run can last: real pace (a chase after a pause), kept
                        c.Held = 0;
                        c.HeldUntil = 0;
                    }
                    else
                    {
                        c.Held = (byte)Math.Min(c.Held + 1, byte.MaxValue);
                    }
                }

                c.Anchor = now;
                c.Samples[c.Next] = (ushort)Math.Min(gap, ushort.MaxValue);
                c.Next = (byte)((c.Next + 1) % StepCadence.SAMPLES);

                if (c.Count < StepCadence.SAMPLES)
                {
                    c.Count++;
                }

                if (gap * 100 > table * FAST_LEAD_PCT)
                {
                    c.Held = 1;
                    c.HeldUntil = now + (uint)(Math.Min(gap, RESET_GAP_MS) + table);
                }
            }

            c.LastMove = now;
            c.TurnSinceMove = false;
        }

        // the n newest samples out of the ring (a held run closed): the older ones stay where they are
        private static void DropNewest(ref StepCadence c, int n)
        {
            if (n <= 0)
            {
                return;
            }

            if (n >= c.Count)
            {
                c.Samples = default;
                c.Count = 0;
                c.Next = 0;

                return;
            }

            for (int k = 0; k < n; k++)
            {
                c.Next = (byte)((c.Next - 1 + StepCadence.SAMPLES) % StepCadence.SAMPLES);
                c.Samples[c.Next] = 0;
            }

            c.Count = (byte)(c.Count - n);
        }

        /// <summary>
        /// The learned pace in ms (0: not learned yet): the larger of the newest samples' upper quartile (the 4th of 5) and
        /// the mean of all samples, so a speed-up needs four of the five newest intervals short and the average short too;
        /// a short interval, a burst or symmetric arrival jitter does not move it.
        /// </summary>
        public static int Cadence(in StepCadence c)
        {
            int n = c.Count;

            if (n < LEARN_SAMPLES)
            {
                return 0;
            }

            int sum = 0;

            // the n newest slots back from Next (after a held run's drop the used slots need not start at 0)
            for (int i = 0; i < n; i++)
            {
                sum += c.Samples[(c.Next - 1 - i + StepCadence.SAMPLES) % StepCadence.SAMPLES];
            }

            int m = Math.Min(n, RECENT);
            Span<ushort> v = stackalloc ushort[RECENT];

            for (int k = 0; k < m; k++)
            {
                v[k] = c.Samples[(c.Next - 1 - k + StepCadence.SAMPLES) % StepCadence.SAMPLES];
            }

            for (int i = 1; i < m; i++)
            {
                ushort x = v[i];
                int j = i - 1;

                for (; j >= 0 && v[j] > x; j--)
                {
                    v[j + 1] = v[j];
                }

                v[j + 1] = x;
            }

            return Math.Max(sum / n, v[m * 3 / 4]);
        }

        /// <summary>
        /// The speed-up fast path: the slowest of the newest <see cref="FAST_SAMPLES"/> samples when all of them are below
        /// <see cref="SNAP_PCT"/>% of <paramref name="table"/>, their mean is at least <see cref="FAST_MARGIN_MS"/> below that,
        /// and the newest sample at or above the snap pace before them (the one the run of short samples starts after) is at
        /// most <see cref="FAST_LEAD_PCT"/>% of the table; else 0, also when every sample is short (<see cref="Cadence"/>
        /// decides then). A mobile that charges (ModernUO's passive to active AI speed) uses its new pace from the third short
        /// interval, where <see cref="Cadence"/>'s mean of eight lags four or more moves behind; a stall's held moves never
        /// qualify (the stall's own sample starts their run).
        /// </summary>
        public static int FastPace(in StepCadence c, int table)
        {
            if (c.Count <= FAST_SAMPLES)
            {
                return 0;
            }

            int snap = table * SNAP_PCT;
            int slowest = 0, sum = 0;

            for (int k = 0; k < FAST_SAMPLES; k++)
            {
                int v = c.Samples[(c.Next - 1 - k + StepCadence.SAMPLES) % StepCadence.SAMPLES];
                slowest = Math.Max(slowest, v);
                sum += v;
            }

            if (slowest * 100 >= snap || sum * 100 >= (snap - FAST_MARGIN_MS * 100) * FAST_SAMPLES)
            {
                return 0;
            }

            for (int k = FAST_SAMPLES; k < c.Count; k++)
            {
                int v = c.Samples[(c.Next - 1 - k + StepCadence.SAMPLES) % StepCadence.SAMPLES];

                if (v * 100 >= snap)
                {
                    return v * 100 <= table * FastLeadPct(table) ? slowest : 0;
                }
            }

            return 0;
        }

        /// <summary>The pace a step uses: <see cref="Cadence"/>, or <see cref="FastPace"/> when that is faster (0: none).</summary>
        public static int Pace(in StepCadence c, int table) => Pace(in c, table, out _);

        /// <summary><see cref="Pace(in StepCadence, int)"/>; <paramref name="fast"/>: the fast path's pace was used.</summary>
        public static int Pace(in StepCadence c, int table, out bool fast)
        {
            int cadence = Cadence(in c);
            int f = FastPace(in c, table);
            fast = f > 0 && (cadence == 0 || f < cadence);

            return fast ? f : cadence;
        }

        /// <summary>
        /// step_pace_slow: the median of the <see cref="StepCadence.SAMPLES"/> samples when they are all learned and steady
        /// (their spread within <see cref="STEADY_PCT"/>% of the median or within <see cref="STEADY_MIN_MS"/>), else 0. The
        /// median of a steady set, not <see cref="Cadence"/>, whose upper quartile and mean lean towards a stall.
        /// </summary>
        public static int SlowPace(in StepCadence c)
        {
            if (c.Count < StepCadence.SAMPLES)
            {
                return 0;
            }

            Span<ushort> v = stackalloc ushort[StepCadence.SAMPLES];

            for (int k = 0; k < StepCadence.SAMPLES; k++)
            {
                v[k] = c.Samples[k];
            }

            v.Sort();
            int median = v[StepCadence.SAMPLES / 2];

            return v[StepCadence.SAMPLES - 1] - v[0] <= Math.Max(median * STEADY_PCT / 100, STEADY_MIN_MS) ? median : 0;
        }

        /// <summary>The moves queued behind the front step (a turn in place takes no time).</summary>
        public static int MovesBehind(in StepsComponent s)
        {
            int n = 0;

            for (int k = 1; k < s.Count; k++)
            {
                ref readonly StepEntry a = ref s.Ring[s.Head + k - 1];
                ref readonly StepEntry b = ref s.Ring[s.Head + k];

                if (a.X != b.X || a.Y != b.Y)
                {
                    n++;
                }
            }

            return n;
        }

        /// <summary>
        /// The front step's duration: the table time for its run/mount mode, or the learned pace (<see cref="Pace"/>) when
        /// that is clearly faster (below <see cref="SNAP_PCT"/>% of the table); never longer than the table, never below
        /// <see cref="MIN_MS"/>. Drained (<see cref="DrainPct"/>: <see cref="DRAIN_PCT"/>%, 1 / the moves behind with
        /// <see cref="BACKLOG_MOVES"/> or more) when a move is queued behind it and the render is at least half a step late: the newest move arrived <paramref name="sinceLastMove"/> ms ago and the render reaches it
        /// <paramref name="movesBehind"/> steps after this one.
        /// </summary>
        public static int Duration(int table, int cadence, int movesBehind, int sinceLastMove, out bool drained) =>
            Duration(table, cadence, movesBehind, sinceLastMove, 0, out drained);

        /// <summary>
        /// <see cref="Duration(int, int, int, int, out bool)"/>; step_pace_slow: with nothing queued behind the step, a steady
        /// <paramref name="slowPace"/> (<see cref="SlowPace"/>, 0: none) above <see cref="SLOW_PCT"/>% of the table is used,
        /// up to <see cref="SLOW_MAX_MS"/>: the step ends about when the next move is due, so a slow walker keeps walking
        /// instead of standing between moves. A step with a move queued behind it is never stretched.
        /// </summary>
        public static int Duration(int table, int cadence, int movesBehind, int sinceLastMove, int slowPace, out bool drained) =>
            Duration(table, cadence, movesBehind, sinceLastMove, slowPace, out drained, out _);

        /// <summary>The front step's duration; <paramref name="stretched"/>: from the slow pace (step_pace_slow).</summary>
        public static int Duration(int table, int cadence, int movesBehind, int sinceLastMove, int slowPace, out bool drained, out bool stretched)
        {
            int d = table;
            stretched = false;

            if (cadence > 0 && cadence * 100 < table * SNAP_PCT)
            {
                d = cadence;
            }
            else if (movesBehind == 0 && slowPace * 100 > table * SLOW_PCT)
            {
                d = Math.Min(slowPace, SLOW_MAX_MS);
                stretched = true;
            }

            d = Math.Max(MIN_MS, d);

            int lateness = sinceLastMove + movesBehind * d;
            drained = movesBehind > 0 && lateness >= d / 2;

            if (drained)
            {
                d = Math.Max(MIN_MS, d * DrainPct(movesBehind) / 100);
            }

            return d;
        }

        /// <summary>
        /// The share of its pace a late step lasts with <paramref name="movesBehind"/> moves queued behind it:
        /// <see cref="DRAIN_PCT"/>, or 1 / <paramref name="movesBehind"/> from <see cref="BACKLOG_MOVES"/> on.
        /// </summary>
        public static int DrainPct(int movesBehind) => movesBehind >= BACKLOG_MOVES ? 100 / movesBehind : DRAIN_PCT;

        /// <summary>
        /// A fixed front step once <see cref="BACKLOG_MOVES"/> moves queue behind it (the held moves of a stall arrive while
        /// it runs): its duration is judged again with the moves now behind it, and when that is shorter the rest of the
        /// tile is walked at the new pace. That pace (<see cref="DrainPct"/>: 1/k of a pace no slower than the table) is at
        /// least twice the table speed, the <see cref="CatchUp"/> speed, so a near-full queue needs no further clamp. A move
        /// that still finds the queue full completes front entries at once when it is queued (WorldWriter's UpsertMobile)
        /// instead of the switch-off reset to its position. <paramref name="duration"/> is the new one and
        /// <paramref name="start"/> moves so the walked share of the tile is kept: the position never jumps. False: no
        /// change.
        /// </summary>
        public static bool CutBacklog(in StepsComponent s, bool run, bool mounted, uint ticks, out int duration, out uint start)
        {
            duration = s.FrontDuration;
            start = s.LastStepTime;

            if (s.FrontDuration == 0 || MovesBehind(in s) < BACKLOG_MOVES)
            {
                return false;
            }

            int elapsed = Math.Clamp((int)(ticks - s.LastStepTime), 0, s.FrontDuration);
            int remaining = s.FrontDuration - elapsed;

            if (remaining <= 0)
            {
                return false;
            }

            int d = Duration(in s, run, mounted, ticks, false, out _);
            int finish = d < s.FrontDuration ? (int)((long)remaining * d / s.FrontDuration) : remaining;

            if (finish >= remaining)
            {
                return false;
            }

            duration = Math.Max(1, (int)((long)finish * s.FrontDuration / remaining));
            start = ticks + (uint)finish - (uint)duration;

            return true;
        }

        /// <summary>The front step's duration from its record (the mount is the ECS's, as the step timing reads it).</summary>
        public static int Duration(in StepsComponent s, bool run, bool mounted, uint ticks, bool slow, out bool drained) =>
            Duration(in s, run, mounted, ticks, slow, out drained, out _);

        public static int Duration(in StepsComponent s, bool run, bool mounted, uint ticks, bool slow, out bool drained, out bool stretched) =>
            Duration(in s, run, mounted, ticks, slow, out drained, out stretched, out _);

        /// <summary>The front step's duration from its record; <paramref name="fast"/>: it is the fast path's pace (<see cref="FastPace"/>).</summary>
        public static int Duration(in StepsComponent s, bool run, bool mounted, uint ticks, bool slow, out bool drained, out bool stretched, out bool fast)
        {
            int table = MovementSpeed.TimeToCompleteMovement(run, mounted);
            bool mode = s.Cadence.Mode == Mode(run, mounted);
            int cadence = 0;
            fast = false;

            if (mode)
            {
                cadence = Pace(in s.Cadence, table, out fast);
            }
            int since = s.Cadence.Mode != 0 ? Math.Max(0, (int)(ticks - s.Cadence.LastMove)) : 0;
            int slowPace = slow && mode ? SlowPace(in s.Cadence) : 0;

            return Duration(table, cadence, MovesBehind(in s), since, slowPace, out drained, out stretched);
        }

        /// <summary>The steady band of a pace (<see cref="SlowPace"/>): within it an interval is jitter, not a speed-up.</summary>
        public static int SteadyTolerance(int pace) => Math.Max(pace * STEADY_PCT / 100, STEADY_MIN_MS);

        /// <summary>
        /// step_pace_slow: what to do with a stretched front step (<c>Steps.FrontStretched</c>) once a move queues behind it,
        /// judged once (the caller clears the flag):
        /// <list type="bullet">
        /// <item><see cref="StretchCut.JitterSkip"/>: the newest move kept the pace: its interval (the newest sample, in the
        /// step's mode) is within the steady band (<see cref="SteadyTolerance"/>) of the step's duration. A median pace has
        /// half its moves a little early; the step ends soon anyway and keeps its duration and start (NextStepTime's clamp
        /// takes the small delay).</item>
        /// <item><see cref="StretchCut.Cut"/>: a real early move (a shorter interval, a burst, a new run/mount mode): the
        /// rest of the tile takes <c>finish</c> = min(remaining, max(the switch-off duration - elapsed,
        /// <see cref="CatchUp"/>)) ms. The position is elapsed / duration of the tile (StepRules), so the walked share is
        /// kept: <paramref name="duration"/> = finish * duration / remaining and <paramref name="start"/> = now + finish -
        /// that, which ends the step at now + finish without a jump. The lag stays about one partial step.</item>
        /// </list>
        /// <see cref="StretchCut.None"/> for an unstretched step or with nothing queued.
        /// </summary>
        public static StretchCut CutStretched(in StepsComponent s, bool run, bool mounted, uint ticks, out int duration, out uint start)
        {
            duration = s.FrontDuration;
            start = s.LastStepTime;

            if (!s.FrontStretched || s.FrontDuration == 0 || MovesBehind(in s) == 0)
            {
                return StretchCut.None;
            }

            ref readonly StepCadence c = ref s.Cadence;

            if (c.Count > 0 && c.Anchor == c.LastMove && c.Mode == Mode(run, mounted))
            {
                int newest = c.Samples[(c.Next - 1 + StepCadence.SAMPLES) % StepCadence.SAMPLES];

                if (s.FrontDuration - newest <= SteadyTolerance(s.FrontDuration))
                {
                    return StretchCut.JitterSkip;
                }
            }

            int elapsed = Math.Clamp((int)(ticks - s.LastStepTime), 0, s.FrontDuration);
            int remaining = s.FrontDuration - elapsed;

            int off = Duration(in s, run, mounted, ticks, false, out _);
            int finish = Math.Min(remaining, Math.Max(off - elapsed, CatchUp(MovementSpeed.TimeToCompleteMovement(run, mounted), remaining, s.FrontDuration)));

            if (finish == remaining)
            {
                // nothing to shorten (the step ends now, or no sooner than it would): judged again next frame
                return StretchCut.None;
            }

            duration = Math.Max(1, (int)((long)finish * s.FrontDuration / remaining));
            start = ticks + (uint)finish - (uint)duration;

            return StretchCut.Cut;
        }

        /// <summary>
        /// step_pace_slow: the shortest time a cut stretched step may take for the rest of its tile: that share of the tile
        /// (<paramref name="remaining"/> of <paramref name="duration"/> ms) at <see cref="CATCHUP_SPEED"/> times the table
        /// speed (<paramref name="table"/> ms a tile), rounded up. A speed, not a time, so a long stretched step or a mounted
        /// run never snaps: at most twice a table walker's distance per frame (8 % of a tile per 60 Hz frame walking, a run's
        /// pace). Half a tile left of an 800 ms step on foot: 100 ms.
        /// </summary>
        public static int CatchUp(int table, int remaining, int duration) =>
            duration <= 0 ? 0 : (int)(((long)remaining * table + (long)CATCHUP_SPEED * duration - 1) / ((long)CATCHUP_SPEED * duration));

        // step_pace_slow: a cut stretched step walks the rest of its tile at most this many times the table speed
        public const int CATCHUP_SPEED = 2;

        /// <summary>
        /// step_pace_slow: the walk frame delay for a step that lasts <paramref name="duration"/> ms where the table is
        /// <paramref name="table"/>: <paramref name="delay"/> stretched by duration / table (at most
        /// <see cref="SLOW_FRAME_MAX_PCT"/>%), so the legs keep pace with a slowed step. Unchanged for a step no slower than
        /// the table.
        /// </summary>
        public static int WalkFrameDelay(int delay, int duration, int table)
        {
            if (duration <= table || table <= 0)
            {
                return delay;
            }

            int pct = Math.Min(duration * 100 / table, SLOW_FRAME_MAX_PCT);

            return delay * pct / 100;
        }

        /// <summary>When the step after a paced one starts: where it was due, at most one frame back.</summary>
        public static uint NextStepTime(uint lastStepTime, int duration, uint ticks, int frameDelay)
        {
            int over = (int)(ticks - (lastStepTime + (uint)duration));

            return over > 0 ? ticks - (uint)Math.Min(over, Math.Max(0, frameDelay)) : ticks;
        }

        // ---- counters (the summary) and CUO_STEP_DRAIN_CHECK

        public static long Fixed, Drained, Learned, Cut, FastUsed, BacklogCut, FullSkips;

#if CUO_DEVTOOLS
        public static long CheckFrames, CheckDiffs;
        private static long _nextSummary;

        /// <summary>CUO_STEP_DRAIN_CHECK: the old decision next to the new one on the same input, every frame.</summary>
        public static void Compare(uint serial, in StepInput inp, in StepCadence cadence, int duration, uint ticks, int frameDelay)
        {
            StepInput old = inp;
            old.Duration = 0;
            StepInput neu = inp;
            neu.Duration = duration;
            StepRules.Decide(in old, ticks, frameDelay, out StepDecision a);
            StepRules.Decide(in neu, ticks, frameDelay, out StepDecision b);
            CheckFrames++;

            if (!a.Equals(in b))
            {
                CheckDiffs++;

                if (CheckDiffs <= 20)
                {
                    int table = MovementSpeed.TimeToCompleteMovement(inp.Front.Run, inp.Mounted);
                    bool mode = cadence.Mode == Mode(inp.Front.Run, inp.Mounted);
                    int pace = mode ? Cadence(in cadence) : 0, fast = mode ? FastPace(in cadence, table) : 0;
                    Log.Info($"[step-drain-check] 0x{serial:X8} run {inp.Front.Run} mounted {inp.Mounted} queued {inp.Count} delay {(int)(ticks - inp.LastStepTime)}: table {table} ms, pace {pace} ms, fast {fast} ms, new {duration} ms | old {a} | new {b}");
                }
            }

            if (Time.Ticks >= _nextSummary)
            {
                _nextSummary = Time.Ticks + 5000;
                Log.Info(Summary());
            }
        }
#endif

        public static string Summary() =>
#if CUO_DEVTOOLS
            $"[step-drain-check] step_drain {(On ? "on" : "off")}: frames compared {CheckFrames}, decisions different {CheckDiffs}; " +
#else
            $"[step-drain] step_drain {(On ? "on" : "off")}: " +
#endif
            $"durations fixed {Fixed} (learned faster than the table {Learned}, speed-up fast path {FastUsed}, drained {Drained}, stretched steps cut {Cut}, backlog cuts {BacklogCut}, full-queue skips {FullSkips})";
    }

    /// <summary>step_pace_slow: <see cref="StepDrain.CutStretched"/>'s decision.</summary>
    internal enum StretchCut : byte
    {
        None,
        JitterSkip,
        Cut
    }
}
