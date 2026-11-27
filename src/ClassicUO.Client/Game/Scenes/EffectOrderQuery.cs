// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes;

/// <summary>
/// Broad phase only: retain complete overlapping owner runs and intersecting scenery, in input
/// order, with raw strips retained for repeated owners. The ordinary resolver still makes every
/// ordering decision. Storage survives frames.
/// </summary>
internal sealed class EffectOrderQuery
{
    internal readonly EffectConflictIndex ConflictIndex = new();
    private const int BlockSize = 16;
    // Store endpoints directly: no width/height arithmetic that can overflow a union rectangle.
    private readonly record struct Bounds(int Left, int Top, int Right, int Bottom)
    {
        internal static Bounds Empty => new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
        internal static Bounds Of(Rectangle r) => new(r.Left, r.Top, r.Right, r.Bottom);
        internal Bounds Union(Bounds b) => new(Math.Min(Left, b.Left), Math.Min(Top, b.Top),
            Math.Max(Right, b.Right), Math.Max(Bottom, b.Bottom));
        internal bool Intersects(Rectangle r) => r.Left < Right && r.Right > Left && r.Top < Bottom && r.Bottom > Top;
    }

    private readonly record struct Unit(int Start, int Count, Bounds Bounds);
    private readonly Dictionary<int, (int Start, int Count)> _ownerRanges = new();
    private Unit[] _units = [];
    private Bounds[] _sceneryTree = [];
    private EffectOrderPiece[] _strips = [], _scenery = [];
    private int _unitCount, _leaves, _stripCount, _sceneryCount;
    private bool _cached, _repeatedOwners;
    private Rectangle _bounds;
    internal ReadOnlySpan<EffectOrderPiece> Strips => _strips.AsSpan(0, _stripCount);
    internal ReadOnlySpan<EffectOrderPiece> Scenery => _scenery.AsSpan(0, _sceneryCount);

    private static void Capacity<T>(ref T[] buffer, int count)
    {
        if (buffer.Length < count) Array.Resize(ref buffer, Math.Max(count, Math.Max(64, buffer.Length * 2)));
    }

    internal void Build(ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery)
    {
        Capacity(ref _units, strips.Length);
        Capacity(ref _strips, strips.Length);
        Capacity(ref _scenery, scenery.Length);
        _unitCount = 0;
        _repeatedOwners = false;
        _ownerRanges.Clear();
        for (int start = 0; start < strips.Length;)
        {
            int end = start + 1;
            var bounds = Bounds.Of(strips[start].Bounds);
            while (end < strips.Length && strips[end].Owner == strips[start].Owner)
                bounds = bounds.Union(Bounds.Of(strips[end++].Bounds));
            _units[_unitCount++] = new(start, end - start, bounds);
            int owner = strips[start].Owner;
            // The collector emits one run per owner. Repeated synthetic runs need the raw
            // sequence: the single-overlapping-owner resolver also consults its disjoint runs.
            if (!_ownerRanges.TryAdd(owner, (start, end - start)))
            {
                _ownerRanges[owner] = (0, -1);
                _repeatedOwners = true;
            }
            start = end;
        }
        _leaves = 1;
        while (_leaves < (scenery.Length + BlockSize - 1) / BlockSize) _leaves *= 2;
        Capacity(ref _sceneryTree, _leaves * 2);
        for (int leaf = 0; leaf < _leaves; leaf++)
        {
            var bounds = Bounds.Empty;
            int end = Math.Min(scenery.Length, (leaf + 1) * BlockSize);
            for (int i = leaf * BlockSize; i < end; i++) bounds = bounds.Union(Bounds.Of(scenery[i].Bounds));
            _sceneryTree[_leaves + leaf] = bounds;
        }
        for (int i = _leaves - 1; i > 0; i--)
            _sceneryTree[i] = _sceneryTree[i * 2].Union(_sceneryTree[i * 2 + 1]);
        _cached = false;
        ConflictIndex.Invalidate();
    }

    // Returned spans belong to this query and remain valid until the next different query/build.
    internal void Select(Rectangle bounds, ReadOnlySpan<EffectOrderPiece> strips, ReadOnlySpan<EffectOrderPiece> scenery)
    {
        if (_cached && bounds == _bounds) return;
        ConflictIndex.Invalidate();
        _bounds = bounds;
        _cached = true;
        _stripCount = _sceneryCount = 0;
        if (_repeatedOwners)
        {
            strips.CopyTo(_strips);
            _stripCount = strips.Length;
            SelectScenery(1, bounds, scenery);
            return;
        }
        foreach (ref readonly var unit in _units.AsSpan(0, _unitCount))
        {
            if (!unit.Bounds.Intersects(bounds)) continue;
            var pieces = strips.Slice(unit.Start, unit.Count);
            foreach (ref readonly var piece in pieces)
            {
                if (!bounds.Intersects(piece.Bounds)) continue;
                pieces.CopyTo(_strips.AsSpan(_stripCount));
                _stripCount += pieces.Length;
                break;
            }
        }
        // With no mobile overlap neither resolver nor checker can consult scenery.
        if (_stripCount != 0) SelectScenery(1, bounds, scenery);
    }

    internal ReadOnlySpan<EffectOrderPiece> OwnerPieces(int owner, ReadOnlySpan<EffectOrderPiece> strips)
    {
        if (!_ownerRanges.TryGetValue(owner, out var range)) return default;
        return range.Count < 0 ? strips : strips.Slice(range.Start, range.Count);
    }

    private void SelectScenery(int node, Rectangle bounds, ReadOnlySpan<EffectOrderPiece> scenery)
    {
        if (!_sceneryTree[node].Intersects(bounds)) return;
        if (node < _leaves)
        {
            SelectScenery(node * 2, bounds, scenery);
            SelectScenery(node * 2 + 1, bounds, scenery);
            return;
        }
        int start = (node - _leaves) * BlockSize, end = Math.Min(start + BlockSize, scenery.Length);
        for (int i = start; i < end; i++)
            if (bounds.Intersects(scenery[i].Bounds)) _scenery[_sceneryCount++] = scenery[i];
    }
}
