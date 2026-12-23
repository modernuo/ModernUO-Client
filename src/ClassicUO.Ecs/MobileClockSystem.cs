// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ClassicUO.Ecs
{
    /// <summary>
    /// E4: picks, from the <see cref="MobileClock"/> components alone, the mobiles whose per-frame update has work this
    /// frame. Read-only over the store (the caller then updates the legacy Mobiles by serial, which may delete entities,
    /// so the scan and the updates are separate phases). Zero allocation after warm-up.
    /// </summary>
    public sealed class MobileClockSystem
    {
        private readonly RecordQueries _queries;

        public MobileClockSystem(RecordStore store)
        {
            _queries = new RecordQueries(store);
        }

        /// <summary>Mobile entities seen by the last <see cref="CollectDue"/>.</summary>
        public int Scanned { get; private set; }

        /// <summary>
        /// evloop-4: over the mobiles the last <see cref="CollectDue"/> found not due, the earliest
        /// <see cref="MobileClockRules.NextVisualTick"/> (<see cref="MobileClockRules.NoVisualChange"/>: none). The due mobiles
        /// change this frame and are added by the caller after their update. Taken in the same scan.
        /// </summary>
        public long NextVisualTick { get; private set; }

        /// <summary>
        /// Appends the serials of the mobiles due at <paramref name="now"/> to <paramref name="due"/>. With
        /// <paramref name="trackVisual"/> false (the loop does not read the next visual change: vsync on, an fps cap, an
        /// inactive or minimized window, the legacy loop) the AnimationTimer stream is not read and
        /// <see cref="NextVisualTick"/> is <see cref="MobileClockRules.NoVisualChange"/>.
        /// </summary>
        public void CollectDue(long now, List<uint> due, bool trackVisual = true)
        {
            var visitor = new DueVisitor { Now = now, Due = due, Visual = MobileClockRules.NoVisualChange };

            Scanned = _queries.MobileClocks(trackVisual, ref visitor);
            NextVisualTick = visitor.Visual;
        }

        private struct DueVisitor : IMobileClockVisitor
        {
            public long Now;
            public List<uint> Due;
            public long Visual;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Visit(in Serial serial, in MobileClock clock, ref readonly AnimationTimer timer)
            {
                if (MobileClockRules.IsDue(in clock, Now))
                {
                    Due.Add(serial.Value);
                }
                else if (!Unsafe.IsNullRef(in timer))
                {
                    long v = MobileClockRules.NextVisualTick(in clock, in timer, Now);

                    if (v < Visual)
                    {
                        Visual = v;
                    }
                }
            }
        }
    }
}
