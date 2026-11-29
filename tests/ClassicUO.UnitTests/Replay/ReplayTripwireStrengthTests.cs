#if CUO_DEVTOOLS
using System;
using System.Buffers;
using System.Reflection;
using Uo.Buffers;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayTripwireStrengthTests
{
    [Fact]
    public void FingerprintTerminatesBoxedValueCycles()
    {
        object box = new ValueCycle();
        typeof(ValueCycle).GetField(nameof(ValueCycle.Next)).SetValue(box, box);
        string before = StaticStateFingerprint.Of(box, nodeBudget: 100);
        Assert.Equal(before, StaticStateFingerprint.Of(box, nodeBudget: 100));
        typeof(ValueCycle).GetField(nameof(ValueCycle.Number)).SetValue(box, 7);
        Assert.NotEqual(before, StaticStateFingerprint.Of(box, nodeBudget: 100));
    }

    private struct ValueCycle
    {
        public object Next;
        public int Number;
    }

    [Fact]
    public void RentalSnapshotsRejectReturningAndRerentingTheOriginalIdentity() =>
        ReplayCpuProbe.Run(typeof(ReplayTripwireStrengthTests), nameof(ProbeRentalContinuity));

    public static void ProbeRentalContinuity()
    {
        byte[] original = BufferPool.Rent<byte>(32);
        Array.Fill(original, (byte)17);
        var snapshot = new ReplayRentalSnapshot();
        BufferPool.Return(original);
        byte[] replacement = BufferPool.Rent<byte>(32);
        try
        {
            Assert.Same(original, replacement);
            Assert.Equal("Previous rental was returned and rented again", Assert.Throws<InvalidOperationException>(snapshot.Verify).Message);
        }
        finally { BufferPool.Return(replacement); }
    }

    [Fact]
    public void RuntimeChecksRejectReturningAndRerentingTheOriginalSharedIdentity() =>
        ReplayCpuProbe.Run(typeof(ReplayTripwireStrengthTests), nameof(ProbeSharedContinuity));

    public static void ProbeSharedContinuity()
    {
        using var runtime = new RuntimeSharedState();
        runtime.Capture();
        var original = (byte[])typeof(RuntimeSharedState).GetField("_bytes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
        ArrayPool<byte>.Shared.Return(original);
        byte[] replacement = ArrayPool<byte>.Shared.Rent(original.Length);
        Assert.Same(original, replacement);
        Assert.Equal("Previous shared rental was returned during replay", Assert.Throws<InvalidOperationException>(runtime.Verify).Message);
    }

    [Fact]
    public void EmptySharedRentAliasesDoNotCountAsStorageRentals() =>
        ReplayCpuProbe.Run(typeof(ReplayTripwireStrengthTests), nameof(ProbeEmptyShared));

    public static void ProbeEmptyShared()
    {
        using var runtime = new RuntimeSharedState();
        runtime.Capture();
        byte[] first = BufferPool.RentShared<byte>(0), second = BufferPool.RentShared<byte>(0);
        Assert.Same(first, second);
        BufferPool.ReturnShared(first);
        BufferPool.ReturnShared(second);
        Assert.Equal(0, PoolAudit.DoubleReturns);
        Assert.Equal(0, PoolAudit.ForeignReturns);
        runtime.Verify();
    }

    [Fact]
    public void RuntimeChecksRejectSharedRentalLeaksAndCorruptionAndRandomConsumption() =>
        ReplayCpuProbe.Run(typeof(ReplayTripwireStrengthTests), nameof(ProbeRuntime));

    public static void ProbeRuntime()
    {
        using var runtime = new RuntimeSharedState();
        runtime.Capture();
        byte[] extra = ArrayPool<byte>.Shared.Rent(32);
        try { Assert.Contains("rental identities", Assert.Throws<InvalidOperationException>(runtime.Verify).Message); }
        finally { ArrayPool<byte>.Shared.Return(extra); }
        runtime.Verify();
        var original = (byte[])typeof(RuntimeSharedState).GetField("_bytes", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
        original[0] = 99;
        Assert.Contains("shared rental content", Assert.Throws<InvalidOperationException>(runtime.Verify).Message);
        original[0] = 17;
        runtime.Verify();
        Random.Shared.NextInt64();
        Assert.Contains("Random.Shared", Assert.Throws<InvalidOperationException>(runtime.Verify).Message);
    }

    [Fact]
    public void FingerprintFollowsCyclesAndVeryDeepGraphsAndFailsItsBudget()
    {
        var root = new Link();
        var last = root;
        for (int i = 0; i < 10_000; i++) last = last.Next = new Link();
        last.Next = root;
        string before = StaticStateFingerprint.Of(root);
        last.Value = 9;
        Assert.NotEqual(before, StaticStateFingerprint.Of(root));
        Assert.Contains("node budget", Assert.Throws<InvalidOperationException>(() => StaticStateFingerprint.Of(root, nodeBudget: 100)).Message);
        Assert.Contains("node budget", Assert.Throws<InvalidOperationException>(() => StaticStateFingerprint.Of(new int[100], nodeBudget: 10)).Message);
        Assert.Equal(StaticStateFingerprint.Of(default(Friflo.Engine.ECS.EntityScripts)), StaticStateFingerprint.Of(default(Friflo.Engine.ECS.EntityScripts)));
    }

    [ReplayPoolAuditFact]
    public void RentalSnapshotsCoverSmallLargeAndSharedPayloadAndStatus() =>
        ReplayCpuProbe.Run(typeof(ReplayTripwireStrengthTests), nameof(ProbeRentals));

    public static void ProbeRentals()
    {
        Assert.True(PoolAudit.Enabled);
        byte[][] arrays = { BufferPool.Rent<byte>(32), BufferPool.RentShared<byte>(32), BufferPool.Rent<byte>(100_000) };
        bool returned = false;
        try
        {
            foreach (var array in arrays) Array.Fill(array, (byte)17);
            var snapshot = new ReplayRentalSnapshot();
            foreach (var array in arrays)
            {
                array[0] = 99;
                Assert.Equal("Previous rental content changed", Assert.Throws<InvalidOperationException>(snapshot.Verify).Message);
                array[0] = 17;
                snapshot.Verify();
            }
            var extra = BufferPool.Rent<byte>(32);
            try { Assert.Equal("New rental remains outstanding after End", Assert.Throws<InvalidOperationException>(snapshot.Verify).Message); }
            finally { BufferPool.Return(extra); }
            BufferPool.Return(arrays[0]);
            returned = true;
            Assert.Equal("Previous rental is no longer outstanding", Assert.Throws<InvalidOperationException>(snapshot.Verify).Message);
        }
        finally
        {
            if (!returned) BufferPool.Return(arrays[0]);
            BufferPool.ReturnShared(arrays[1]);
            BufferPool.Return(arrays[2]);
        }
    }

    private sealed class Link
    {
        internal Link Next;
        internal int Value;
    }
}
#endif
