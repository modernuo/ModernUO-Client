// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;

namespace Uo.Render;

// T4 supplies one latched boundary to resource policy and camera prediction. Watchdogs stay on Stopwatch.
public static class ReplayRenderClock
{
    public static bool Active { get; private set; }
    private static int _thread;
    private static long _timestamp;
    public static double DrawElapsedSeconds { get; private set; }
    public static long Timestamp
    {
        get
        {
            if (!Active) return Stopwatch.GetTimestamp();
            if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("GPU semantic clock on worker");
            return _timestamp;
        }
    }
    public static void Latch(ulong timeUs, ulong drawElapsedUs)
    {
        int thread = Environment.CurrentManagedThreadId;
        if (Active && _thread != thread) throw new InvalidOperationException("GPU semantic clock on worker");
        _timestamp = checked((long)(((UInt128)timeUs * (ulong)Stopwatch.Frequency) / 1000000));
        DrawElapsedSeconds = drawElapsedUs / 1000000.0;
        _thread = thread; Active = true;
    }
    public static void Clear()
    {
        if (Active && _thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("GPU semantic clock on worker");
        Active = false; _thread = 0; _timestamp = 0; DrawElapsedSeconds = 0;
    }
}
#endif
