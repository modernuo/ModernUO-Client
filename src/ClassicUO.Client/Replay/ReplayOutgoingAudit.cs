// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using Uo.Replay;

namespace ClassicUO.Replay;

internal sealed class ReplayOutgoingAudit : IDisposable
{
    private static ReplayOutgoingAudit _active;
    private readonly ReplayOfflineHost _host;
    private readonly ReplayEpochLease _lease;
    private readonly ulong[] _enqueuedUs;
    private int _generated, _matched;
    private ulong _lastOrdinal;
    private bool _disposed;

    internal ReplayOutgoingAudit(ReplayOfflineHost host, ReplayEpochLease lease, int capacity = 4096)
    {
        lease.RequireCurrent();
        ReplayAdmission.Require(_active == null && host == ReplayOfflineHost.Active && host.Effects.OutgoingCount == 0 &&
            ReplayClock.Active != null && capacity is > 0 and <= 1048576, "outgoing audit admission");
        _host = host;
        _lease = lease;
        _enqueuedUs = new ulong[capacity];
        _active = this;
    }

    // Called after the host commits the actual suppressed packet. The host remains the sole byte/cause store.
    internal static void Observe(ReplaySideEffects effects)
    {
        if (_active is not { } audit || audit._host.Effects != effects) return;
        audit.RequireCurrent();
        ReplayAdmission.Require(audit._generated < audit._enqueuedUs.Length && effects.OutgoingCount == audit._generated + 1,
            "outgoing generation capacity/order");
        audit._enqueuedUs[audit._generated++] = ReplayClock.Active.TimeUs;
    }

    internal void Match(in ReplayEvent e)
    {
        RequireCurrent();
        ReplayAdmission.Require(e.Kind == ReplayEventKind.OutgoingPacket && e.Payload.Length > 36 && _matched < _generated,
            "unexpected outgoing audit event");
        var expected = e.OutgoingPacket;
        ReplayAdmission.Require(expected.Ordinal > _lastOrdinal && expected.EnqueuedUs == _enqueuedUs[_matched] &&
            expected.CauseSequence == _host.Effects.OutgoingCause(_matched) && expected.Bytes.SequenceEqual(_host.Effects.Outgoing(_matched)),
            "outgoing bytes/order/cause/enqueue time mismatch");
        _lastOrdinal = expected.Ordinal; _matched++;
    }

    internal void RequireComplete()
    {
        RequireCurrent();
        ReplayAdmission.Require(_matched == _generated, "missing outgoing audit observation");
    }

    private void RequireCurrent()
    {
        _lease.RequireCurrent();
        if (_disposed || _active != this) throw new ObjectDisposedException(nameof(ReplayOutgoingAudit));
    }

    public void Dispose()
    {
        if (_disposed) return;
        // Epoch retirement precedes teardown; disposal must not require a current lease.
        if (_active == this) _active = null;
        _disposed = true;
    }
}
#endif
