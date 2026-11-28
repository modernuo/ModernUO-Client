// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Threading;
using Xunit;

namespace ClassicUO.UnitTests.TestSupport;

internal static class AllocationAssert
{
    public delegate void Batch<T>(ref T state) where T : allows ref struct;

    public static void Zero(Action batch, Action setup = null, int attempts = 40, int pauseMilliseconds = 50,
        int operationsPerBatch = 1, Action perCallSetup = null)
        => AtMost(0, batch, setup, attempts, pauseMilliseconds, operationsPerBatch, perCallSetup);

    public static long AtMost(long maximumBytes, Action batch, Action setup = null, int attempts = 40,
        int pauseMilliseconds = 50, int operationsPerBatch = 1, Action perCallSetup = null)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var state = (batch, setup, perCallSetup);
        return AtMost(maximumBytes, ref state,
            static (ref (Action batch, Action setup, Action perCallSetup) s) => s.batch(),
            static (ref (Action batch, Action setup, Action perCallSetup) s) => s.setup?.Invoke(),
            attempts, pauseMilliseconds, operationsPerBatch,
            static (ref (Action batch, Action setup, Action perCallSetup) s) => s.perCallSetup?.Invoke());
    }

    // Ref-struct callers can retain warmed writers/spans without capturing or boxing them.
    public static long AtMost<T>(long maximumBytes, ref T state, Batch<T> batch, Batch<T> setup = null,
        int attempts = 40, int pauseMilliseconds = 50, int operationsPerBatch = 1,
        Batch<T> perCallSetup = null) where T : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(attempts, 40);
        ArgumentOutOfRangeException.ThrowIfNegative(pauseMilliseconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(operationsPerBatch, 1);

        // Settlement absorbs tiering/OSR, but cannot accept a recurring allocation regression:
        // six additional whole batches are always judged, with at most one noisy batch allowed.
        var settledBytes = new long[attempts];
        var judgedBytes = new long[6];
        int settled = 0;
        for (; settled < attempts; settled++)
        {
            if (settled != 0 && pauseMilliseconds != 0) Thread.Sleep(pauseMilliseconds);
            settledBytes[settled] = Measure(ref state, batch, setup, operationsPerBatch, perCallSetup);
            if (settledBytes[settled] <= maximumBytes) break;
        }
        if (settled == attempts)
        {
            Assert.Fail($"Allocation bound <= {maximumBytes} B failed to settle: " +
                $"min={Minimum(settledBytes)} B, max={Maximum(settledBytes)} B, settle attempts used={attempts}/{attempts}, settle bytes=[{string.Join(", ", settledBytes)}]. " +
                "Every measured batch exceeded the bound.");
        }

        int dirty = 0;
        long minimum = long.MaxValue;
        for (int round = 0; round < judgedBytes.Length; round++)
        {
            long allocated = Measure(ref state, batch, setup, operationsPerBatch, perCallSetup);
            judgedBytes[round] = allocated;
            minimum = Math.Min(minimum, allocated);
            if (allocated > maximumBytes) dirty++;
        }
        if (dirty > 1)
        {
            Assert.Fail(
            $"Allocation bound <= {maximumBytes} B failed: settle attempts used={settled + 1}/{attempts}, " +
            $"settle bytes=[{string.Join(", ", settledBytes.AsSpan(0, settled + 1).ToArray())}], " +
            $"judged bytes=[{string.Join(", ", judgedBytes)}], exceeded={dirty}/6 (at most 1 allowed).");
        }
        return minimum;
    }

    private static long Measure<T>(ref T state, Batch<T> batch, Batch<T> setup, int operationsPerBatch,
        Batch<T> perCallSetup) where T : allows ref struct
    {
        setup?.Invoke(ref state);
        long total = 0;
        for (int operation = 0; operation < operationsPerBatch; operation++)
        {
            // AtomicFile recreates its input here; all replacement deltas still form one judged batch.
            perCallSetup?.Invoke(ref state);
            long before = GC.GetAllocatedBytesForCurrentThread();
            batch(ref state);
            total += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        return total;
    }

    private static long Minimum(long[] bytes)
    {
        long value = long.MaxValue;
        foreach (long count in bytes) value = Math.Min(value, count);
        return value;
    }

    private static long Maximum(long[] bytes)
    {
        long value = 0;
        foreach (long count in bytes) value = Math.Max(value, count);
        return value;
    }
}
