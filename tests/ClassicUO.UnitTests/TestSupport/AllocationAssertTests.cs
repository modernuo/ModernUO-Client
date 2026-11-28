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
        Assert.InRange(attempts, 2, 200);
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
        Assert.InRange(setups, 1, 200);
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
}
