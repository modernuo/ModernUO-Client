#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayCheckpointHashTests
{
    [Fact]
    public void SourceCheckpointHasIndependentCanonicalVectorsWithoutRecordingSelfReference()
    {
        // Independently constructed SHA-256 vectors of CUOCHK1 + domain + the explicit LE records below.
        string[] expected =
        {
            "5f6a87c9618dcf7b76a947d9794dd73ec7452078a52cfe4a80e453fc326ac9af", "71bfdeaa2581ba5299ef0a9d329eda809d48f180f55b54fda7c6a3d144f578aa",
            "c8b35effc4bc88ef39b9b76034e677a15e590b7d2513cc68c692792a58f9ac38", "b0fa0eef990edb2830e726d54c0f9e76b53868de543a9b7782d43995b0507953",
            "ce7177f29c7b58bc29d9be317679b518143ecbc7a9c2671627306b6a2539a029", "2fe22ba0dff6623a43421c88155e3c957a763073843d00ad50d4e7f80d59aff1",
            "940006e07bba8a144eba0bc1cfb93c1e57c56ab6099287ba90fb1258f2fb69b6", "82afc1208b50f54dff6ab972aaaa920ad312d2b6ad1ee52bcec51178077f50e0",
            "d9a1ec4845c7cdd91d135bd86c1d7d69a5f711295204918fe69619bec3bbc1a2", "b10082511a8c01a58344a549f28409391b52f1485ace6627969b578b37ad5f5b"
        };
        using var writer = new ReplaySourceCheckpointWriter(16);
        var identity = new ReplayObjectIdentity(ReplayObjectKind.Mobile, 1, 1, 0, 0, 0, 0, 0, 0);
        writer.Begin(42); writer.Entity(identity, new byte[] { 1, 2, 3 }); writer.Tile(0, 10, 20); writer.Placement(identity, -2, 3, 1, 42);
        Span<byte> state = stackalloc byte[1];
        for (int d = 2; d < 10; d++) { state[0] = (byte)d; writer.State((ReplayDigestKind)d, 1, state); }
        var actual = writer.End();
        for (int d = 0; d < 10; d++) Assert.Equal(expected[d], actual.Get((ReplayDigestKind)d).ToString());
    }

    [Fact]
    public void AllTenCheckpointDomainsMustMatchIndependentExpectedBytes()
    {
        var digest = new ReplayInputDigest(new(1,2,3,4),new(5,6,7,8),new(9,10,11,12),new(13,14,15,16),new(17,18,19,20),
            new(21,22,23,24),new(25,26,27,28),new(29,30,31,32),new(33,34,35,36),new(37,38,39,40));
        var payload = new byte[328]; BinaryPrimitives.WriteUInt64LittleEndian(payload, 7);
        // Independent wire vector: forty little-endian u64s in T1's frozen domain order.
        for (int i = 0; i < 40; i++) BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8 + i * 8), (ulong)i + 1);
        ReplayCheckpointHashes.Require(new ReplayStateHash(payload), 7, digest);
        for (int domain = 0; domain < 10; domain++)
        {
            payload[8 + domain * 32] ^= 1;
            Assert.Throws<InvalidDataException>(() => ReplayCheckpointHashes.Require(new ReplayStateHash(payload), 7, digest));
            payload[8 + domain * 32] ^= 1;
        }
        Assert.Throws<InvalidDataException>(() => ReplayCheckpointHashes.Require(new ReplayStateHash(payload), 8, digest));
    }
}

[Collection(nameof(ClassicUO.UnitTests.Buffers.LargeBufferPoolCollection))]
public sealed class ReplaySourceCheckpointBudgetTests
{
    [Fact]
    public void SourceCheckpointDoesNotConsumeAnotherLargePoolTypeSlot()
    {
        // LargeBufferPool has a process-lifetime type budget that ResetForTesting cannot restore.
        // Optional replay hashing must leave those slots available to real renderer array types.
        byte[] bytes = Uo.Buffers.BufferPool.Rent<byte>(131072); Uo.Buffers.BufferPool.Return(bytes);
        var count = typeof(Uo.Buffers.LargeBufferPool).GetField("_typeCount", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(count); int before = (int)count.GetValue(null);
        using var writer = new ReplaySourceCheckpointWriter(65536);
        Assert.Equal(before, (int)count.GetValue(null));
    }
}
#endif
