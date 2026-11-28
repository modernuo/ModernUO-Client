#if CUO_DEVTOOLS
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ClassicUO.UnitTests.Replay;

// System assemblies stay outside the reflection inventory. Check the reachable shared seed source
// and small shared rentals explicitly. The observer is confined to this synchronous mutation thread.
internal sealed class RuntimeSharedState : EventListener
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly HashSet<(int Pool, int Buffer)> _rented = new();
    private readonly byte[] _bytes;
    private readonly char[] _chars;
    private readonly string _byteContent, _charContent;
    private string _randomContent;
    private readonly FieldInfo _randomSlot;
    private object _random;
    private HashSet<(int Pool, int Buffer)> _before;
    private bool _reading;
    private string _error;

    internal RuntimeSharedState()
    {
        Random.Shared.NextInt64();
        _randomSlot = typeof(Random).GetNestedTypes(BindingFlags.NonPublic)
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Single(f => f.Name == "t_random");
        _random = _randomSlot.GetValue(null);
        _randomContent = StaticStateFingerprint.Of(_random);
        _bytes = ArrayPool<byte>.Shared.Rent(32);
        _chars = ArrayPool<char>.Shared.Rent(32);
        Array.Fill(_bytes, (byte)17);
        Array.Fill(_chars, 'q');
        _byteContent = StaticStateFingerprint.Of(_bytes);
        _charContent = StaticStateFingerprint.Of(_chars);
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "System.Buffers.ArrayPoolEventSource") EnableEvents(source, EventLevel.Verbose);
    }

    protected override void OnEventWritten(EventWrittenEventArgs args)
    {
        if (_rented == null || _reading || Environment.CurrentManagedThreadId != _thread || args.EventId is not (1 or 3)) return;
        _reading = true;
        try
        {
            if ((int)args.Payload[1] == 0) return; // Empty singleton arrays have no rented storage.
            var id = ((int)args.Payload[2], (int)args.Payload[0]);
            if (args.EventId == 1)
            {
                if (!_rented.Add(id)) _error = "Shared rental identity reused while still outstanding";
            }
            else
            {
                if (_before?.Contains(id) == true) _error ??= "Previous shared rental was returned during replay";
                if (!_rented.Remove(id) && _before != null) _error ??= "Unobserved shared rental returned during replay";
            }
        }
        finally { _reading = false; }
    }

    internal void Capture()
    {
        if (!_rented.Contains((RuntimeHelpers.GetHashCode(ArrayPool<byte>.Shared), RuntimeHelpers.GetHashCode(_bytes))) ||
            !_rented.Contains((RuntimeHelpers.GetHashCode(ArrayPool<char>.Shared), RuntimeHelpers.GetHashCode(_chars))))
            throw new InvalidOperationException("Shared ArrayPool rent events unavailable");
        _before = new HashSet<(int Pool, int Buffer)>(_rented);
        _random = _randomSlot.GetValue(null);
        _randomContent = StaticStateFingerprint.Of(_random);
    }

    internal void Verify()
    {
        if (_error != null) throw new InvalidOperationException(_error);
        if (!_before.SetEquals(_rented)) throw new InvalidOperationException("Shared ArrayPool outstanding rental identities changed");
        if (_byteContent != StaticStateFingerprint.Of(_bytes) || _charContent != StaticStateFingerprint.Of(_chars))
            throw new InvalidOperationException("Previous shared rental content changed");
        if (!ReferenceEquals(_random, _randomSlot.GetValue(null)) || _randomContent != StaticStateFingerprint.Of(_random))
            throw new InvalidOperationException("Random.Shared mutation-thread state changed");
    }

    public override void Dispose()
    {
        if (_bytes != null) ArrayPool<byte>.Shared.Return(_bytes);
        if (_chars != null) ArrayPool<char>.Shared.Return(_chars);
        base.Dispose();
    }
}
#endif
