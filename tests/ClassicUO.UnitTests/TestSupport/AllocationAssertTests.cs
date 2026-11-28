// SPDX-License-Identifier: BSD-2-Clause
using System;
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

        Assert.Equal(400, calls);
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
        Assert.InRange(attempts, 8, 46);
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
        Assert.InRange(setups, 7, 46);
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
        Assert.InRange(batches, 8, 46);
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
        Assert.Equal(7, batches);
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
        Assert.Equal(256, calls);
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
        Assert.Equal(448, calls);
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
}
