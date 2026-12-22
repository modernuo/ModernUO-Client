// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;
using Xunit.Sdk;

namespace ClassicUO.UnitTests.TestSupport;

public class AllocationAssertTests
{
    [Fact]
    public void PerCallAllocationFailsEveryAttempt()
    {
        int calls = 0;
        var escaped = new object[100];
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.AtMost(0, () =>
        {
            for (int i = 0; i < 100; i++)
            {
                escaped[i] = new object();
                calls++;
            }
        }, attempts: 4, pauseMilliseconds: 0));

        Assert.InRange(calls, 400, 4400);
        Assert.Equal(0, calls % 100);
        Assert.Contains("min=", error.Message);
        Assert.Contains("max=", error.Message);
        Assert.Contains("attempts used=4/4", error.Message);
        Assert.Contains("bytes=[", error.Message);
        string[] bytes = error.Message.Split("bytes=[")[1].Split(']')[0].Split(',');
        Assert.Equal(4, bytes.Length);
        foreach (string attempt in bytes) Assert.True(long.Parse(attempt) >= 100 * 24);
        GC.KeepAlive(escaped);
    }

    [Fact]
    public void FirstAttemptAllocationCanSettleToZero()
    {
        int attempts = 0;
        var escaped = new object[1];
        AllocationAssert.Zero(() =>
        {
            if (++attempts == 1) escaped[0] = new object();
        });
        Assert.InRange(attempts, 8, 86);
        Assert.NotNull(escaped[0]);
    }

    [Fact]
    public void SetupAllocationsAreOutsideTheWindow()
    {
        int setups = 0;
        AllocationAssert.Zero(() => { }, setup: () =>
        {
            GC.KeepAlive(new byte[1024]);
            setups++;
        });
        Assert.InRange(setups, 7, 86);
    }

    [Fact]
    public void OperationExceptionsAreNotRetried()
    {
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => AllocationAssert.Zero(() =>
        {
            calls++;
            throw new InvalidOperationException();
        }));
        Assert.Equal(1, calls);
    }
    // Each escaping allocation is a real regression; a clean settlement must not hide later batches.
    [Fact]
    public void AllocationEveryOtherBatchFails()
    {
        int batches = 0;
        object escaped = null;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            if (++batches % 2 == 1) escaped = new object();
        }, pauseMilliseconds: 0));
        Assert.InRange(batches, 8, 86);
        Assert.Contains("judged bytes=[", error.Message);
        Assert.Equal(6, error.Message.Split("judged bytes=[")[1].Split(']')[0].Split(',').Length);
        Assert.Contains("settle attempts used=", error.Message);
        GC.KeepAlive(escaped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AllocationOncePer1001CallsFails(int phase)
    {
        int calls = phase;
        object escaped = null;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < 1000; i++)
                if (++calls % 1001 == 0) escaped = new object();
        }, pauseMilliseconds: 0));
        Assert.Contains("Allocation bound <= 0 B failed", error.Message);
        GC.KeepAlive(escaped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    public void SingleNoisyJudgedBatchPassesAndAllSixAreJudged(int noisyBatch)
    {
        int batches = 0;
        object escaped = null;
        AllocationAssert.Zero(() =>
        {
            if (++batches == noisyBatch) escaped = new object();
        }, pauseMilliseconds: 0);
        Assert.InRange(batches, 7, 47);
        Assert.NotNull(escaped);
    }

    [Fact]
    public void SetupExceptionIsNotRetried()
    {
        int setups = 0, calls = 0;
        Assert.Throws<InvalidOperationException>(() => AllocationAssert.Zero(() => calls++, setup: () =>
        {
            setups++;
            throw new InvalidOperationException();
        }));
        Assert.Equal(1, setups);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void JudgedExceptionIsNotRetried()
    {
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => AllocationAssert.Zero(() =>
        {
            if (++calls == 2) throw new InvalidOperationException();
        }));
        Assert.Equal(2, calls);
    }
    [Fact]
    public void Aggregate64RejectsReviewer63Of127Mutant()
    {
        int calls = 0;
        object escaped = null;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            // The reviewer's first call is clean, then every even call allocates.
            if (++calls % 2 == 0) escaped = new object();
        }, attempts: 4, pauseMilliseconds: 0, operationsPerBatch: 64));
        Assert.Contains("Allocation bound <= 0 B failed", error.Message);
        Assert.InRange(calls, 256, 2816);
        Assert.Equal(0, calls % 64);
        Assert.NotNull(escaped);
        GC.KeepAlive(escaped);
    }

    [Fact]
    public void Aggregate64ExcludesEveryCallsSetup()
    {
        int calls = 0, setups = 0;
        AllocationAssert.Zero(() => calls++, pauseMilliseconds: 0, operationsPerBatch: 64,
            perCallSetup: () =>
            {
                GC.KeepAlive(new byte[1024]);
                setups++;
            });
        Assert.InRange(calls, 448, 3008);
        Assert.Equal(0, calls % 64);
        Assert.Equal(calls, setups);
    }

    [Fact]
    public void PerCallSetupExceptionIsNotRetried()
    {
        int calls = 0, setups = 0;
        Assert.Throws<InvalidOperationException>(() => AllocationAssert.Zero(() => calls++,
            operationsPerBatch: 64, perCallSetup: () =>
            {
                if (++setups == 3) throw new InvalidOperationException();
            }));
        Assert.Equal(3, setups);
        Assert.Equal(2, calls);
    }
    // Preparing distinct method handles forces real JIT work without relying on tiering timing.
    private static RuntimeMethodHandle[] FreshMethods(int count)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(Guid.NewGuid().ToString()),
            AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule("JitBatches").DefineType("FreshMethods");
        for (int i = 0; i < count; i++)
        {
            var method = type.DefineMethod($"Batch{i}", MethodAttributes.Public | MethodAttributes.Static,
                typeof(void), Type.EmptyTypes);
            method.SetImplementationFlags(MethodImplAttributes.NoInlining);
            method.GetILGenerator().Emit(OpCodes.Ret);
        }
        var compiledType = type.CreateType();
        var handles = new RuntimeMethodHandle[count];
        for (int i = 0; i < count; i++) handles[i] = compiledType.GetMethod($"Batch{i}").MethodHandle;
        return handles;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AllocationsAccompanyingFreshJitAreRetried(int firstNoisyBatch)
    {
        var methods = FreshMethods(3);
        int batches = 0, compiled = 0;
        object escaped = null;
        AllocationAssert.Zero(() =>
        {
            int index = ++batches - firstNoisyBatch;
            if ((uint)index < (uint)methods.Length)
            {
                long before = JitInfo.GetCompiledMethodCount(currentThread: true);
                RuntimeHelpers.PrepareMethod(methods[index]);
                if (JitInfo.GetCompiledMethodCount(currentThread: true) > before) compiled++;
                escaped = new object();
            }
        }, attempts: 1, pauseMilliseconds: 0);
        Assert.Equal(3, compiled);
        Assert.InRange(batches, 10, 47);
        GC.KeepAlive(escaped);
    }

    [Fact]
    public void BytesAccompanyingACollectionAreMeasuredAgain()
    {
        int batches = 0;
        object escaped = null;
        AllocationAssert.Zero(() =>
        {
            if (++batches is 1 or 2 or 5)
            {
                escaped = new object();
                GC.Collect(0);
            }
        }, attempts: 1, pauseMilliseconds: 0);
        Assert.InRange(batches, 10, 47);
        GC.KeepAlive(escaped);
    }

    [Fact]
    public void ALargeAllocationCountsAlsoWhenACollectionAccompaniesIt()
    {
        int batches = 0;
        object escaped = null;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            if (++batches % 3 == 0)
            {
                escaped = new byte[AllocationAssert.COLLECTION_NOISE + 1];
                GC.Collect(0);
            }
        }, pauseMilliseconds: 0));
        Assert.Contains("exceeded=2/6", error.Message);
        Assert.Contains("GC-noisy: 0", error.Message);
        GC.KeepAlive(escaped);
    }

    [Fact]
    public void AnAllocationInEveryBatchFailsAlsoWithACollectionInEachOne()
    {
        object escaped = null;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            escaped = new object();
            GC.Collect(0);
        }, pauseMilliseconds: 0));
        Assert.Contains("collections in batches over the bound", error.Message);
        GC.KeepAlive(escaped);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(20)]
    public void PersistentJitFailsWithSharedRetryBudget(int settleNoisyBatches)
    {
        var methods = FreshMethods(90);
        int batches = 0, compiled = 0;
        var error = Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            int index = batches++;
            // One clean batch moves into judgment; the retry budget must survive the transition.
            if (index >= settleNoisyBatches && index < settleNoisyBatches + (settleNoisyBatches > 0 ? 3 : 1)) return;
            long before = JitInfo.GetCompiledMethodCount(currentThread: true);
            RuntimeHelpers.PrepareMethod(methods[index]);
            if (JitInfo.GetCompiledMethodCount(currentThread: true) > before) compiled++;
            GC.KeepAlive(new object());
        }, pauseMilliseconds: 0));
        Assert.Contains("JIT", error.Message);
        Assert.Contains("40", error.Message);
        Assert.Contains("JIT-noisy batches", error.Message);
        Assert.InRange(batches, 41, 44);
        if (settleNoisyBatches > 0)
        {
            Assert.DoesNotContain("settle=0", error.Message);
            Assert.DoesNotContain("judge=0", error.Message);
        }
        Assert.InRange(compiled, 40, 41);
    }

    // Synchronization must neither dispatch xUnit work through WaitOne nor trigger its own OSR.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void WaitForCompilation(ref int completed, int expected)
    {
        long deadline = Stopwatch.GetTimestamp() + 30 * Stopwatch.Frequency;
        while (Volatile.Read(ref completed) != expected)
        {
            if (Stopwatch.GetTimestamp() >= deadline) throw new TimeoutException("JIT worker did not complete.");
            Thread.SpinWait(64);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JitOnAnotherThreadDoesNotDiscardOrChangeBatchBytes(bool allocate)
    {
        var methods = FreshMethods(60);
        using var requested = new AutoResetEvent(false);
        int completed = 0;
        int index = 0, batches = 0, compiled = 0;
        bool stop = false;
        var worker = new Thread(() =>
        {
            while (true)
            {
                requested.WaitOne();
                if (stop) return;
                long before = JitInfo.GetCompiledMethodCount(currentThread: true);
                RuntimeHelpers.PrepareMethod(methods[index]);
                if (JitInfo.GetCompiledMethodCount(currentThread: true) > before) compiled++;
                Volatile.Write(ref completed, index + 1);
            }
        });
        worker.Start();
        object escaped = null;
        try
        {
            Action batch = () =>
            {
                batches++;
                requested.Set();
                WaitForCompilation(ref completed, index + 1);
                index++;
                if (allocate) escaped = new object();
            };
            // Warm synchronization and helper adapters before isolating other-thread compilation.
            Thread.SpinWait(64);
            for (int i = 0; i < 4; i++) batch();
            AllocationAssert.Zero(static () => { }, pauseMilliseconds: 0);
            methods = FreshMethods(60);
            index = batches = compiled = completed = 0;
            long expectedBytes = allocate ? 24 : 0;
            TimeSpan paused = GC.GetTotalPauseDuration();
            long bytes = AllocationAssert.AtMost(expectedBytes, batch, attempts: 1, pauseMilliseconds: 0);
            Assert.Equal(expectedBytes, bytes);
            // Only a collection (another test's) repeats a batch, never the other thread's JIT.
            Assert.InRange(batches, 7, GC.GetTotalPauseDuration() == paused ? 7 : 47);
            Assert.Equal(batches, compiled);
        }
        finally
        {
            stop = true;
            requested.Set();
            Assert.True(worker.Join(TimeSpan.FromSeconds(30)));
        }
        GC.KeepAlive(escaped);
    }

}
