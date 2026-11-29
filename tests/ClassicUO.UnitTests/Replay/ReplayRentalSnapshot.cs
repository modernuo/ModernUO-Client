#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Uo.Buffers;

namespace ClassicUO.UnitTests.Replay;

internal sealed class ReplayRentalSnapshot
{
    private readonly record struct Rental(object Status, long Generation, long Length, string Content);
    private readonly Dictionary<Array, Rental> _outstanding = new(ReferenceEqualityComparer.Instance);

    private static Dictionary<Array, object> Entries()
    {
        var rents = (IEnumerable)typeof(PoolAudit).GetField("_rents", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        return rents.Cast<object>().ToDictionary(
            pair => (Array)pair.GetType().GetProperty("Key").GetValue(pair),
            pair => pair.GetType().GetProperty("Value").GetValue(pair));
    }

    private static bool Rented(object status) => (bool)status.GetType().GetField("Rented").GetValue(status);
    private static long Generation(object status) => (long)status.GetType().GetField("Generation").GetValue(status);

    internal ReplayRentalSnapshot()
    {
        foreach (var pair in Entries().Where(p => Rented(p.Value)))
            _outstanding.Add(pair.Key, new Rental(pair.Value, Generation(pair.Value), pair.Key.LongLength, StaticStateFingerprint.Of(pair.Key)));
    }

    internal void Verify()
    {
        var after = Entries();
        foreach (var pair in _outstanding)
        {
            if (!after.TryGetValue(pair.Key, out var status) || !ReferenceEquals(pair.Value.Status, status) || !Rented(status))
                throw new InvalidOperationException("Previous rental is no longer outstanding");
            if (Generation(status) != pair.Value.Generation)
                throw new InvalidOperationException("Previous rental was returned and rented again");
            if (pair.Key.LongLength != pair.Value.Length || StaticStateFingerprint.Of(pair.Key) != pair.Value.Content)
                throw new InvalidOperationException("Previous rental content changed");
        }
        if (after.Any(p => Rented(p.Value) && !_outstanding.ContainsKey(p.Key)))
            throw new InvalidOperationException("New rental remains outstanding after End");
    }
}
#endif
