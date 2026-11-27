namespace Uo.Pack;

[Flags]
public enum ItemVisualFields : ushort
{
    None = 0,
    MountBody = 1,
    RiderOffsetY = 2,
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
    public bool HasMountBody => (Fields & ItemVisualFields.MountBody) != 0;
    public bool HasRiderOffsetY => (Fields & ItemVisualFields.RiderOffsetY) != 0;
}

public readonly record struct RenderItemRecord(ushort Graphic, ItemVisualFacts Facts);
