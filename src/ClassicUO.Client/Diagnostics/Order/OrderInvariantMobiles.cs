#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using ClassicUO.Game.Scenes;

namespace ClassicUO.OrderDiagnostics;

// Join queried owner runs to prepared mobiles once, retaining the original diagnostic iteration
// order (including duplicate serials). No full-strip scan for every disjoint mobile/effect pair.
internal sealed class OrderInvariantMobiles
{
    private readonly Dictionary<int, int> _owners = new();
    private int[] _next = [], _indices = [];
    private uint[] _selected = [];
    private uint _selection;
    private EffectMobileFrame _frame;
    private int _generation = -1, _count = -1;

    internal ReadOnlySpan<int> Select(EffectMobileFrame frame, ReadOnlySpan<EffectOrderPiece> strips)
    {
        var mobiles = frame.Mobiles;
        if (!ReferenceEquals(frame, _frame) || frame.Generation != _generation || mobiles.Length != _count)
        {
            if (_next.Length < mobiles.Length)
            {
                int capacity = Math.Max(mobiles.Length, Math.Max(64, _next.Length * 2));
                Array.Resize(ref _next, capacity);
                Array.Resize(ref _indices, capacity);
                Array.Resize(ref _selected, capacity);
            }
            _owners.Clear();
            for (int i = mobiles.Length - 1; i >= 0; i--)
            {
                int owner = unchecked((int)mobiles[i].Serial);
                _next[i] = _owners.TryGetValue(owner, out int next) ? next : -1;
                _owners[owner] = i;
            }
            _frame = frame;
            _generation = frame.Generation;
            _count = mobiles.Length;
        }
        if (++_selection == 0)
        {
            Array.Clear(_selected);
            _selection = 1;
        }
        int count = 0;
        for (int start = 0; start < strips.Length;)
        {
            int owner = strips[start].Owner;
            // Stamp the chain head once per selection, not the serial's prepared entries:
            // every distinct mobile index remains observable, even with duplicate serials.
            // Thus count <= mobiles.Length and the retained output buffer cannot overflow.
            if (_owners.TryGetValue(owner, out int index) && _selected[index] != _selection)
            {
                _selected[index] = _selection;
                for (; index >= 0; index = _next[index]) _indices[count++] = index;
            }
            do { start++; } while (start < strips.Length && strips[start].Owner == owner);
        }
        Array.Sort(_indices, 0, count);
        return _indices.AsSpan(0, count);
    }
}
#endif
