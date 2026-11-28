// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Threading;
using Xunit;

namespace ClassicUO.UnitTests.TestSupport;

internal static class AllocationAssert
{
    public delegate void Batch<T>(ref T state) where T : allows ref struct;

    public static void Zero(Action batch, Action setup = null, int attempts = 200, int pauseMilliseconds = 50)
        => AtMost(0, batch, setup, attempts, pauseMilliseconds);

    public static long AtMost(long maximumBytes, Action batch, Action setup = null, int attempts = 200, int pauseMilliseconds = 50)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var state = (batch, setup);
        return AtMost(maximumBytes, ref state, static (ref (Action batch, Action setup) s) => s.batch(),
            static (ref (Action batch, Action setup) s) => s.setup?.Invoke(), attempts, pauseMilliseconds);
    }

    // Ref-struct callers can retain warmed writers/spans without capturing or boxing them.
    public static long AtMost<T>(long maximumBytes, ref T state, Batch<T> batch, Batch<T> setup = null,
        int attempts = 200, int pauseMilliseconds = 50) where T : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(pauseMilliseconds);

        // Allocate diagnostics before measuring. Setup and pauses never enter the current-thread window.
        var bytes = new long[attempts];
        long minimum = long.MaxValue, maximum = 0;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt != 0 && pauseMilliseconds != 0) Thread.Sleep(pauseMilliseconds);
            setup?.Invoke(ref state);
            long before = GC.GetAllocatedBytesForCurrentThread();
            batch(ref state);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            bytes[attempt] = allocated;
            minimum = Math.Min(minimum, allocated);
            maximum = Math.Max(maximum, allocated);
            if (minimum <= maximumBytes) return minimum;
        }

        Assert.Fail($"Allocation bound <= {maximumBytes} B failed: min={minimum} B, max={maximum} B, " +
            $"attempts used={attempts}/{attempts}, bytes=[{string.Join(", ", bytes)}]. " +
            "Every measured batch exceeded the bound.");
        return minimum;
    }
}
