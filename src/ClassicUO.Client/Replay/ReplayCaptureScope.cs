// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Configuration;
using Uo.Replay;
namespace ClassicUO.Replay;
internal sealed class ReplayCaptureScope : IDisposable
{
    private static ReplayCaptureScope _active;
    internal static bool On { get; private set; }
    private readonly ReplayRecordingSink _sink;
    private readonly ReplayClock _clock;
    private readonly int[] _readBytes = new int[8192];
    private readonly ulong[] _readTimes = new ulong[8192];
    private int _head, _count;
    private ulong _frame = 1, _lastTime;
    private ReplayPhase _phase;
    private bool _open, _complete;

    internal ReplayCaptureScope(ReplayRecordingSink sink)
    {
        if (Settings.GlobalSettings?.ReplaySchedule != true || On || ReplaySession.Active != null ||
            ReplayClock.Active?.Mode != ReplayClockMode.Capture || Network.Harness.NetHarness.On ||
            sink.Header.CaptureMode != ReplayCaptureMode.FullClient)
            throw new InvalidOperationException("Capture requires replay_schedule=true, an exclusive capture clock and normalized FullClient metadata");
        _sink = sink; _clock = ReplayClock.Active; _lastTime = _clock.TimeUs;
        _active = this; On = true;
    }

    internal static void Received(int bytes)
    {
        var capture = _active;
        if (bytes <= 0) return;
        if (capture._count == capture._readBytes.Length) capture._sink.Invalidate("receive timestamp buffer overflow");
        int slot = (capture._head + capture._count++) % capture._readBytes.Length;
        capture._readBytes[slot] = bytes; capture._readTimes[slot] = capture._clock.TimeUs;
    }

    internal static void Dispatch(ReadOnlySpan<byte> packet)
    {
        var capture = _active;
        int bytes = packet.Length;
        ulong received = 0;
        while (bytes > 0)
        {
            if (capture._count == 0) capture._sink.Invalidate("decoded packet has no receive timestamp");
            int consumed = Math.Min(bytes, capture._readBytes[capture._head]);
            received = capture._readTimes[capture._head];
            bytes -= consumed; capture._readBytes[capture._head] -= consumed;
            if (capture._readBytes[capture._head] == 0)
            { capture._head = (capture._head + 1) % capture._readBytes.Length; capture._count--; }
        }
        capture._sink.Server(packet, received, capture._clock.TimeUs, capture._frame);
        capture._open = true; capture._lastTime = capture._clock.TimeUs; capture._phase = ReplayPhase.Packet;
    }

    internal static void Boundary(ReplayEventKind kind, in ReplaySchedule schedule)
    {
        var c = _active;
        if (c._open && (kind == ReplayEventKind.Update || c._phase == ReplayPhase.Draw))
        { c._sink.EndFrame(c._lastTime, c._frame++); c._open = false; }
        c._sink.Schedule(kind, schedule, c._frame);
        c._open = true; c._lastTime = schedule.TicksUs;
        c._phase = kind == ReplayEventKind.Update ? ReplayPhase.BeforeUpdate : ReplayPhase.Draw;
    }

    internal static void LocalAction(in ReplayEvent e)
    {
        var c = _active;
        c._sink.Action(e.ClientAction, c._clock.TimeUs, c._frame, e.ClientActionData);
        c._open = true; c._lastTime = c._clock.TimeUs; c._phase = ReplayPhase.LocalInput;
    }

    internal static void Outgoing(ReadOnlySpan<byte> packet, ReplayOutgoingDisposition disposition)
    {
        var c = _active;
        // Normalized collection preserves callbacks/counters, but a post-draw send needs a new logical frame:
        // T1 has no outgoing Draw phase. Exact source frame identity remains deliberately unsupported.
        if (c._phase == ReplayPhase.Draw)
        { c._sink.EndFrame(c._lastTime, c._frame++); c._phase = ReplayPhase.AfterUpdate; }
        else if (c._phase == ReplayPhase.BeforeUpdate) c._phase = ReplayPhase.AfterUpdate;
        c._sink.Outgoing(packet, c._clock.TimeUs, c._frame, c._phase, disposition);
        c._lastTime = c._clock.TimeUs; c._open = true;
    }

    internal static void Abort() => _active._sink.Abort();

    internal void Complete()
    {
        if (_count != 0 || !_open) _sink.Invalidate("incomplete receive stream/frame");
        _sink.EndFrame(_clock.TimeUs, _frame); _sink.Complete(_clock.TimeUs); _complete = true;
        On = false; _active = null;
    }

    public void Dispose()
    {
        if (_active != this) return;
        if (!_complete) _sink.Abort();
        On = false; _active = null;
    }
}
#endif
