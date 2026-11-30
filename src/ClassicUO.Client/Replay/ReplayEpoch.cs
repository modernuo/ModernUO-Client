// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Threading;

namespace ClassicUO.Replay;

// Workers may retain a lease with private decoded data. Publication always returns to the mutation thread.
internal sealed class ReplayEpoch : IDisposable
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private int _retired;
    internal ulong Id { get; }
    internal ulong Generation { get; }

    internal ReplayEpoch(ulong id, ulong generation)
    {
        ReplayAdmission.Require(id != 0 && generation != 0, "zero epoch/generation");
        Id = id;
        Generation = generation;
    }

    internal ReplayEpochLease Acquire()
    {
        RequireCurrent();
        return new(this);
    }

    internal void Require(ReplayEpochLease lease)
    {
        RequireCurrent();
        ReplayAdmission.Require(ReferenceEquals(lease.Owner, this), "foreign epoch lease");
    }

    internal void RequireCurrent()
    {
        if (Volatile.Read(ref _retired) != 0) throw new ObjectDisposedException(nameof(ReplayEpoch));
        RequireThread();
    }

    private void RequireThread()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Replay publication requires the mutation thread");
    }

    public void Dispose()
    {
        RequireThread();
        Volatile.Write(ref _retired, 1);
    }
}

internal readonly struct ReplayEpochLease(ReplayEpoch owner)
{
    internal ReplayEpoch Owner { get; } = owner;
    internal void RequireCurrent()
    {
        if (Owner == null) throw new ObjectDisposedException(nameof(ReplayEpochLease));
        Owner.RequireCurrent();
    }
    internal void Publish(Action publish)
    {
        RequireCurrent();
        ArgumentNullException.ThrowIfNull(publish);
        publish();
    }
}
#endif
