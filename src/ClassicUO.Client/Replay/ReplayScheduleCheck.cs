// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Renderer.Animations;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using Uo.Replay;

namespace ClassicUO.Replay;

// Shadow the original controller's scalar clock writes without running simulation a second time.
internal sealed class ReplayScheduleCheck(ulong initialTimeUs, bool enabled, bool scheduleEnabled)
{
    private ulong _lastUpdate = initialTimeUs;
    private uint _frames;
    private float _delta;
    internal ulong Uses { get; private set; }
    internal ulong Mismatches { get; private set; }

    internal void Observe(in ReplayEvent e)
    {
        if (!enabled) return;
        if (e.Kind == ReplayEventKind.Update)
        {
            _delta = (e.TimeUs - _lastUpdate) / 1000000f;
            _lastUpdate = e.TimeUs;
            _frames = unchecked(_frames + 1);
        }
        Uses++;
        uint ticks = unchecked((uint)(e.TimeUs / 1000));
        bool mismatch = Time.Ticks != ticks || Time.Frame != _frames || Time.Delta != _delta ||
            ReplayClockSource.TimeUs != e.TimeUs || AtlasPageClock.NowMs != checked((long)(e.TimeUs / 1000));
        if (mismatch)
        {
            Mismatches++;
            if (Mismatches <= 16)
                Log.Warn($"[replay-schedule] replay_schedule={scheduleEnabled} sequence={e.Sequence} ticks={Time.Ticks}/{ticks} frame={Time.Frame}/{_frames} delta={Time.Delta:R}/{_delta:R}");
        }
        if ((Uses & 255) == 0) Summary();
    }

    internal void RequireConsistent() => ReplayAdmission.Require(Mismatches == 0, "replay schedule checker mismatch");
    internal void Summary()
    {
        if (enabled) Log.Info($"[replay-schedule] replay_schedule={scheduleEnabled} uses={Uses} mismatches={Mismatches}");
    }
}
#endif
