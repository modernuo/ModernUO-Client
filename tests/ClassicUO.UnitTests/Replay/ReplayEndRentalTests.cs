#if CUO_DEVTOOLS
using System;
using System.Linq;
using Uo.Buffers;
using ClassicUO.UnitTests.Network.Packets;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    [ReplayPoolAuditFact]
    public void EndReleasesEveryReplayRentalAndRetainsReadableOutgoingAudit() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeEndRentals));

    public static void ProbeEndRentals()
    {
        using var fixture = new ReplayOfflineHostTests();
        fixture.CheckEndRentals();
    }

    private void CheckEndRentals()
    {
        byte[] live = BufferPool.RentShared<byte>(32);
        Array.Fill(live, (byte)17);
        var snapshot = new ReplayRentalSnapshot();
        try
        {
            Start(0x1B, 0xBD, 0x65);
            Enter();
            _host.Dispatch(new PacketBuilder(0xBD, true).Build(), 2);
            _host.Dispatch(new byte[] { 0x65, 0, 10, 20 }, 3);
            Assert.True(_host.Effects.OutgoingCount > 0);
            var outgoing = _host.Effects.Outgoing(0).ToArray();
            ulong cause = _host.Effects.OutgoingCause(0);
            _host.End();
            Assert.Equal(outgoing, _host.Effects.Outgoing(0).ToArray());
            Assert.Equal(cause, _host.Effects.OutgoingCause(0));
            snapshot.Verify();
            _host.Dispose();
            snapshot.Verify();
        }
        finally { _host?.Dispose(); BufferPool.ReturnShared(live); }
    }
}
#endif
