// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.Replay;

namespace ClassicUO.Network;

internal sealed partial class OplRequestList
{
    internal void WriteReplayState(ReplayCanonicalBuffer bytes, Span<uint> keys)
    {
        ReplayAdmission.Require(_entries.Count <= keys.Length, "OPL state capacity");
        int n = 0; foreach (uint serial in _entries.Keys) keys[n++] = serial;
        keys[..n].Sort(); bytes.Value(n); bytes.Value(_pending); bytes.Value(_seq);
        for (int i = 0; i < n; i++)
        {
            var entry = _entries[keys[i]];
            bytes.Value(keys[i]); bytes.Value(entry.Revision); bytes.Value(entry.SentTick); bytes.Value(entry.Seq);
            bytes.Value(entry.Pending); bytes.Value(entry.HasRevision);
        }
        bytes.Value(_order.Count - _head);
        for (int i = _head; i < _order.Count; i++) { bytes.Value(_order[i].Serial); bytes.Value(_order[i].Seq); }
    }
}

internal sealed partial class OplRequestQueue
{
    internal void WriteReplayState(ReplayCanonicalBuffer bytes, Span<uint> keys)
    {
        ReplayAdmission.Require(_entries.Count <= keys.Length, "OPL state capacity");
        int n = 0; foreach (uint serial in _entries.Keys) keys[n++] = serial;
        keys[..n].Sort(); bytes.Value(n); bytes.Value(_pending); bytes.Value(_seq);
        bytes.Value(_tokens); bytes.Value(_lastTick); bytes.Value(_started);
        for (int i = 0; i < n; i++)
        {
            var entry = _entries[keys[i]];
            bytes.Value(keys[i]); bytes.Value(entry.Revision); bytes.Value(entry.SentTick); bytes.Value(entry.Seq);
            bytes.Value(entry.Bucket); bytes.Value(entry.Pending); bytes.Value(entry.HasRevision);
        }
        for (int bucket = 0; bucket < BucketCount; bucket++)
        {
            bytes.Value(_count[bucket]);
            for (int i = 0; i < _count[bucket]; i++)
            {
                var slot = _rings[bucket][(_head[bucket] + i) % _rings[bucket].Length];
                bytes.Value(slot.Serial); bytes.Value(slot.Seq);
            }
        }
    }
}
#endif
