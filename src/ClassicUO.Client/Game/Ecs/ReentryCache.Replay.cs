// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
namespace ClassicUO.Game;

internal sealed partial class ReentryCache
{
    // mobile_reentry_step: nothing is written while the cache is empty (always, with the switch and its checker off), so the
    // state of a recording made without them is unchanged
    internal void WriteReplayState(Replay.ReplayCanonicalBuffer bytes)
    {
        int count = 0;

        for (int i = 0; i < Capacity; i++)
        {
            if (_entries[i].Serial != 0)
            {
                count++;
            }
        }

        if (count == 0)
        {
            return;
        }

        bytes.Value(count);

        for (int i = 0; i < Capacity; i++)
        {
            ref readonly Entry e = ref _entries[i];

            if (e.Serial != 0)
            {
                bytes.Value(i); bytes.Value(e.Serial); bytes.Value(e.Time); bytes.Value(e.Body);
                bytes.Value(e.X); bytes.Value(e.Y); bytes.Value(e.Z); bytes.Value(e.Direction);
                bytes.Value(e.Cadence.Count); bytes.Value(e.Cadence.Next); bytes.Value(e.Cadence.Mode); bytes.Value(e.Cadence.TurnSinceMove);
                bytes.Value(e.Cadence.Anchor); bytes.Value(e.Cadence.LastMove);

                if (e.Cadence.Held != 0)
                {
                    bytes.Value(e.Cadence.Held);
                    bytes.Value(e.Cadence.HeldUntil);
                }

                for (int k = 0; k < ClassicUO.Ecs.StepCadence.SAMPLES; k++)
                {
                    bytes.Value(e.Cadence.Samples[k]);
                }
            }
        }
    }
}
#endif
