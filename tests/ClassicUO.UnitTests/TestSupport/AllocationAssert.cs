// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Runtime;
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

        // Only JIT-quiet batches consume settlement or judgment slots. The shared retry
        // budget bounds calling-thread JIT noise without accepting recurring allocations.
        var settledBytes = new long[attempts];
        var judgedBytes = new long[6];
        int settleJitNoisy = 0, judgeJitNoisy = 0;
        int settled = 0;
        for (; settled < attempts; settled++)
        {
            if (settled != 0 && pauseMilliseconds != 0) Thread.Sleep(pauseMilliseconds);
            settledBytes[settled] = MeasureQuiet(ref state, batch, setup, operationsPerBatch, perCallSetup,
                ref settleJitNoisy, ref judgeJitNoisy, pauseMilliseconds, judging: false);
            if (settledBytes[settled] <= maximumBytes) break;
        }
        if (settled == attempts)
        {
            Assert.Fail($"Allocation bound <= {maximumBytes} B failed to settle: " +
                $"min={Minimum(settledBytes)} B, max={Maximum(settledBytes)} B, settle attempts used={attempts}/{attempts}, settle bytes=[{string.Join(", ", settledBytes)}]. " +
                "Every JIT-quiet measured batch exceeded the bound. " +
                $"JIT-noisy batches: settle={settleJitNoisy}, judge={judgeJitNoisy}.");
        }

        int dirty = 0;
        long minimum = long.MaxValue;
        for (int round = 0; round < judgedBytes.Length; round++)
        {
            long allocated = MeasureQuiet(ref state, batch, setup, operationsPerBatch, perCallSetup,
                ref settleJitNoisy, ref judgeJitNoisy, pauseMilliseconds, judging: true);
            judgedBytes[round] = allocated;
            minimum = Math.Min(minimum, allocated);
            if (allocated > maximumBytes) dirty++;
        }
        if (dirty > 1)
        {
            Assert.Fail(
            $"Allocation bound <= {maximumBytes} B failed: settle attempts used={settled + 1}/{attempts}, " +
            $"settle bytes=[{string.Join(", ", settledBytes.AsSpan(0, settled + 1).ToArray())}], " +
            $"judged bytes=[{string.Join(", ", judgedBytes)}], exceeded={dirty}/6 (at most 1 allowed). " +
            $"JIT-noisy batches: settle={settleJitNoisy}, judge={judgeJitNoisy}.");
        }
        return minimum;
    }

    private static long MeasureQuiet<T>(ref T state, Batch<T> batch, Batch<T> setup, int operationsPerBatch,
        Batch<T> perCallSetup, ref int settleJitNoisy, ref int judgeJitNoisy, int pauseMilliseconds, bool judging)
        where T : allows ref struct
    {
        while (true)
        {
            var measured = Measure(ref state, batch, setup, operationsPerBatch, perCallSetup);
            if (!measured.JitNoisy) return measured.Bytes;
            if (judging) judgeJitNoisy++;
            else settleJitNoisy++;
            if (settleJitNoisy + judgeJitNoisy > 40)
            {
                Assert.Fail($"JIT activity did not stop within 40 extra batch re-runs during " +
                    $"{(judging ? "judgment" : "settlement")}. " +
                    $"JIT-noisy batches: settle={settleJitNoisy}, judge={judgeJitNoisy}. " +
                    "No allocation judgment can be made for JIT-noisy batches.");
            }
            // Keep the configured pause between retries as well as settlement attempts.
            if (pauseMilliseconds != 0) Thread.Sleep(pauseMilliseconds);
        }
    }

    private static (long Bytes, bool JitNoisy) Measure<T>(ref T state, Batch<T> batch, Batch<T> setup, int operationsPerBatch,
        Batch<T> perCallSetup) where T : allows ref struct
    {
        setup?.Invoke(ref state);
        // JIT imports can allocate on the calling thread; background Tier1 compilation and
        // other tests cannot contribute to this thread's allocation counter.
        long compiledBefore = JitInfo.GetCompiledMethodCount(currentThread: true);
        long total = 0;
        for (int operation = 0; operation < operationsPerBatch; operation++)
        {
            // AtomicFile recreates its input here; all replacement deltas still form one judged batch.
            perCallSetup?.Invoke(ref state);
            long before = GC.GetAllocatedBytesForCurrentThread();
            batch(ref state);
            total += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        return (total, JitInfo.GetCompiledMethodCount(currentThread: true) != compiledBefore);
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
