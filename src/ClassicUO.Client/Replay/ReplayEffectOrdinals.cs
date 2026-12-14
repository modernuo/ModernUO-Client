// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Replay;

/// <summary>The replay digest's identity of a graphic effect: the order in which effects were first seen. Keyed by the
/// object and its <see cref="GameObject.Incarnation"/>: with effect_pool a reused object is a new effect and gets the next
/// ordinal, as a new object would, so the digests of a pooled and an unpooled run match.</summary>
internal sealed class ReplayEffectOrdinals
{
    private readonly int _capacity;
    private readonly Dictionary<GameEffect, (uint Ordinal, uint Incarnation)> _map;

    internal ReplayEffectOrdinals(int capacity)
    {
        _capacity = capacity;
        _map = new(capacity, ReferenceEqualityComparer.Instance);
    }

    /// <summary>The count of ordinals handed out.</summary>
    internal uint Next { get; private set; }

    internal void Observe(GameEffect effect)
    {
        bool known = _map.TryGetValue(effect, out var entry);

        if (known && entry.Incarnation == effect.Incarnation) return;

        ReplayAdmission.Require(known || _map.Count < _capacity, "effect identity capacity");
        _map[effect] = (checked(++Next), effect.Incarnation);
    }

    internal uint Resolve(GameEffect effect)
    {
        ReplayAdmission.Require(_map.TryGetValue(effect, out var entry) && entry.Incarnation == effect.Incarnation, "unregistered effect identity");

        return entry.Ordinal;
    }

    internal void Clear() => _map.Clear();
}
#endif
