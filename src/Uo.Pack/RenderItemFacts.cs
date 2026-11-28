namespace Uo.Pack;

[Flags]
public enum ItemVisualFields : ushort
{
    None = 0,
    MountBody = 1,
    RiderOffsetY = 2,
    AmountVariants = 4,
    StackOffset = 8,
    Field = 16,
    FieldReplacement = 32,
}

public enum MountBodyMode : byte
{
    None = 0,
    Explicit = 1,
    TileAnimId = 2,
}

/// <summary>TileAnimId uses a nonzero canonical tile AnimID, otherwise Body. Explicit ignores AnimID.</summary>
public readonly record struct ItemVisualFacts(ItemVisualFields Fields, MountBodyMode MountMode, ushort Body, sbyte RiderOffsetY)
{
    public ItemAmountVariants? AmountVariants { get; init; }
    public StaticPixelPoint StackOffset { get; init; }
    public FieldVisualClass Field { get; init; }
    public FieldReplacement FieldReplacement { get; init; }
    public bool HasField => (Fields & ItemVisualFields.Field) != 0;
    public bool HasFieldReplacement => (Fields & ItemVisualFields.FieldReplacement) != 0;
    public bool HasAmountVariants => (Fields & ItemVisualFields.AmountVariants) != 0;
    public bool HasStackOffset => (Fields & ItemVisualFields.StackOffset) != 0;
    public bool HasMountBody => (Fields & ItemVisualFields.MountBody) != 0;
    public bool HasRiderOffsetY => (Fields & ItemVisualFields.RiderOffsetY) != 0;
}

public readonly record struct RenderItemRecord(ushort Graphic, ItemVisualFacts Facts);

public readonly record struct ItemAmountVariant(ushort Minimum, ushort Graphic);

/// <summary>Ordered lower bounds, replacing an item's complete amount selection atomically.</summary>
public sealed class ItemAmountVariants : IEquatable<ItemAmountVariants>
{
    private readonly ItemAmountVariant[] _entries;
    public ReadOnlySpan<ItemAmountVariant> Entries => _entries;
    public ItemAmountVariants(ReadOnlySpan<ItemAmountVariant> entries)
    {
        if (entries.Length > 65536) throw new InvalidDataException("render items: variant cap");
        _entries = entries.ToArray();
        for (int i = 1; i < _entries.Length; i++)
            if (_entries[i - 1].Minimum >= _entries[i].Minimum)
                throw new InvalidDataException("render items: variants must have increasing unique lower bounds");
    }
    public ushort Select(ushort original, ushort amount)
    {
        int lo = 0, hi = _entries.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (_entries[mid].Minimum <= amount) lo = mid + 1; else hi = mid - 1;
        }
        return hi < 0 ? original : _entries[hi].Graphic;
    }
    public bool Equals(ItemAmountVariants? other) => other != null && Entries.SequenceEqual(other.Entries);
    public override bool Equals(object? obj) => obj is ItemAmountVariants other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var entry in _entries) hash.Add(entry);
        return hash.ToHashCode();
    }
}
