// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;

namespace ClassicUO.Utility;

// Scalar adapter shared with the renderer; never owns a world or a worker callback.
public static class ReplayClockSource
{
    public static int OwnerThread { get; private set; }
    public static ulong TimeUs { get; private set; }
    public static bool Active { get; private set; }
    public static long Milliseconds
    {
        get { RequireThread(); return checked((long)(TimeUs / 1000)); }
    }
    public static DateTime CalendarNow
    {
        get { RequireThread(); return DateTime.UnixEpoch.AddTicks(checked((long)TimeUs * 10)); }
    }
    public static void Install()
    {
        if (Active) throw new InvalidOperationException("A semantic clock is already installed");
        OwnerThread = Environment.CurrentManagedThreadId;
        Active = true;
    }
    public static void Latch(ulong timeUs) { RequireThread(); TimeUs = timeUs; }
    public static void Remove() { RequireThread(); TimeUs = 0; OwnerThread = 0; Active = false; }
    public static void RequireThread()
    {
        if (Active && OwnerThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Semantic clock/RNG reads require the mutation thread");
    }
}
#endif
