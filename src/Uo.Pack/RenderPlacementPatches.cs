namespace Uo.Pack;

public readonly record struct RenderPlacementPatch(PlacementKey Key, RenderContext Context, StaticVisualFacts Facts, string BlockSha256);

/// <summary>Sparse immutable exceptions, independent of membership and chunk residency.</summary>
public interface IRenderPlacementPatchSource
{
    StaticVisualFacts Find(in PlacementKey key, RenderContext context = RenderContext.World);
}

public sealed class RenderPlacementPatchSet : IRenderPlacementPatchSource
{
    public static RenderPlacementPatchSet Empty { get; } = new(0, []);
    private readonly RenderPlacementPatch[] _rows;
    private readonly Dictionary<(PlacementKey, RenderContext), StaticVisualFacts> _lookup;
    public ushort Facet { get; }
    public ReadOnlySpan<RenderPlacementPatch> Rows => _rows;

    public RenderPlacementPatchSet(ushort facet, IEnumerable<RenderPlacementPatch> rows)
    {
        if (facet > 63) throw new InvalidDataException("render placement patches: facet");
        Facet = facet;
        _rows = rows.Take(RenderMetadataFile.MaxRows + 1).OrderBy(r => r.Key.Block.DependencyId)
            .ThenBy(r => r.Key.X).ThenBy(r => r.Key.Y).ThenBy(r => r.Key.Z)
            .ThenBy(r => r.Key.OriginalGraphic).ThenBy(r => r.Key.Occurrence).ThenBy(r => r.Context).ToArray();
        _lookup = new(_rows.Length);
        var guards = new Dictionary<RenderMapBlockKey, string>();
        bool schema2 = false;
        for (int i = 0; i < _rows.Length; i++)
        {
            var r = _rows[i];
            r.Facts.Validate();
            if ((r.Facts.Fields | r.Facts.ClearFields) == 0) throw new InvalidDataException("render placement patches: empty patch");
            RenderMetadataFile.ValidateHash(r.BlockSha256);
            string hash = r.BlockSha256.ToLowerInvariant();
            if (r.Key.Schema != 1 || r.Key.Facet != facet || !Enum.IsDefined(r.Context) ||
                !_lookup.TryAdd((r.Key, r.Context), r.Facts) ||
                guards.TryGetValue(r.Key.Block, out string? old) && old != hash)
                throw new InvalidDataException("render placement patches: key/duplicate/guard");
            guards[r.Key.Block] = hash;
            _rows[i] = r with { BlockSha256 = hash };
            schema2 |= ((r.Facts.Fields | r.Facts.ClearFields) & ~(StaticVisualFields)8191) != 0;
        }
        if (_rows.Length > RenderMetadataFile.MaxRows || 100L + _rows.Length * (schema2 ? 96L : 68L) + guards.Count * 40L > RenderMetadataFile.MaxBytes)
            throw new InvalidDataException("render placement patches: decoded cap");
    }

    public StaticVisualFacts Find(in PlacementKey key, RenderContext context = RenderContext.World)
        => key.Schema == 1 && _lookup.TryGetValue((key, context), out var facts) ? facts : default;
}

public sealed partial class RenderMetadata
{
    public IRenderPlacementPatchSource PlacementPatches { get; } = RenderPlacementPatchSet.Empty;

    public RenderMetadata(RenderMetadata source, IRenderPlacementPatchSource patches) : this(source.Items.ToArray(), source.Poses)
    {
        Statics = source.Statics; Seasons = source.Seasons; Clips = source.Clips; PlacementPatches = patches;
    }
}
