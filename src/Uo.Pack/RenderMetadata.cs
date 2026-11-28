namespace Uo.Pack;

public enum RenderMetadataFamily : ushort { Items = 1, Poses, Statics, Profiles, Groups, Seasons, Placements, Clips = 8, PlacementPatches = 9 }
public enum RenderContext : byte { World, Effect }
public enum GraphicKind : byte { Land, Static }
public enum PoseKind : byte { Live, Corpse, Seated }
public readonly record struct PoseKey(ushort Body, ushort Action, byte Direction, PoseKind Pose, ushort Frame);

// Family owners add typed presence/fields before introducing consumers.

/// <summary>Immutable, renderer-neutral asset facts. Missing facts leave the canonical/legacy fallback to the resolver.</summary>
public sealed partial class RenderMetadata
{
    public static RenderMetadata Empty { get; } = new([]);
    private readonly RenderItemRecord[] _items;
    public ReadOnlySpan<RenderItemRecord> Items => _items;
    public RenderPoses Poses { get; private init; } = RenderPoses.Empty;

    public RenderMetadata(IEnumerable<RenderItemRecord> items, RenderPoses poses) : this(items) => Poses = poses;

    public RenderMetadata(IEnumerable<RenderItemRecord> items)
    {
        _items = items.OrderBy(x => x.Graphic).ToArray();
        if (_items.Length > 65536) throw new InvalidDataException("render items: too many graphics");
        for (int i = 0; i < _items.Length; i++)
        {
            var row = _items[i];
            var f = row.Facts;
            if (i > 0 && _items[i - 1].Graphic == row.Graphic) throw new InvalidDataException("render items: duplicate graphic");
            if ((f.Fields & ~(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY | ItemVisualFields.AmountVariants | ItemVisualFields.StackOffset | ItemVisualFields.Field | ItemVisualFields.FieldReplacement)) != 0 ||
                !Enum.IsDefined(f.MountMode) || (!f.HasMountBody && (f.MountMode != 0 || f.Body != 0)) ||
                (f.MountMode == MountBodyMode.None && f.Body != 0) || (!f.HasRiderOffsetY && f.RiderOffsetY != 0) ||
                (f.HasAmountVariants != (f.AmountVariants != null)) || (!f.HasStackOffset && f.StackOffset != default) ||
                !Enum.IsDefined(f.Field) || (!f.HasField && f.Field != default) ||
                (!f.HasFieldReplacement && f.FieldReplacement != default))
                throw new InvalidDataException("render items: invalid fields or unused payload");
        }
    }

    public ItemVisualFacts ResolveItem(ushort graphic)
    {
        int lo = 0, hi = _items.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int cmp = _items[mid].Graphic.CompareTo(graphic);
            if (cmp == 0) return _items[mid].Facts;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return default;
    }

    public PoseVisualFacts ResolvePose(in PoseKey key) => Poses.Resolve(key);
}
