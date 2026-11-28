// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;
using Xunit.Sdk;

namespace ClassicUO.UnitTests.TestSupport;

// These tests deliberately drive process-wide compilation and must not overlap other test classes.
[Collection(nameof(WallClockCollection))]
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
        Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            for (int i = 0; i < 1000; i++)
                if (++calls % 1001 == 0) escaped = new object();
        }, pauseMilliseconds: 0));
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
        Assert.ThrowsAny<XunitException>(() => AllocationAssert.Zero(() =>
        {
            // The reviewer's first call is clean, then every even call allocates.
            if (++calls % 2 == 0) escaped = new object();
        }, attempts: 4, pauseMilliseconds: 0, operationsPerBatch: 64));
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
                long before = JitInfo.GetCompiledMethodCount(currentThread: false);
                RuntimeHelpers.PrepareMethod(methods[index]);
                if (JitInfo.GetCompiledMethodCount(currentThread: false) > before) compiled++;
                escaped = new object();
            }
        }, attempts: 1, pauseMilliseconds: 0);
        Assert.Equal(3, compiled);
        Assert.InRange(batches, 10, 47);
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
            long before = JitInfo.GetCompiledMethodCount(currentThread: false);
            RuntimeHelpers.PrepareMethod(methods[index]);
            if (JitInfo.GetCompiledMethodCount(currentThread: false) > before) compiled++;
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

    [Fact]
    public void JitOnAnotherThreadAlsoDiscardsTheBatch()
    {
        var methods = FreshMethods(3);
        using var requested = new AutoResetEvent(false);
        using var completed = new AutoResetEvent(false);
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
                completed.Set();
            }
        });
        worker.Start();
        object escaped = null;
        try
        {
            Action batch = () =>
            {
                if (++batches <= 1 || index == methods.Length) return;
                requested.Set();
                Assert.True(completed.WaitOne(TimeSpan.FromSeconds(30)));
                index++;
                escaped = new object();
            };
            // Warm synchronization and assertion code before isolating other-thread compilation.
            for (int i = 0; i < 4; i++) batch();
            AllocationAssert.Zero(batch, pauseMilliseconds: 0);
            methods = FreshMethods(3);
            index = batches = compiled = 0;
            AllocationAssert.Zero(batch, pauseMilliseconds: 0);
            Assert.Equal(3, compiled);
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
