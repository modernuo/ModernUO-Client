namespace Uo.Pack;

[Flags]
public enum ClipVisualFields : uint { None = 0, Profile = 1, Faces = 2, Origin = 4, Cover = 8, All = 15 }
public readonly record struct RenderWallFace(RenderPoint Start, RenderPoint End);
public readonly record struct RenderClipExtent(int MinZ, int MaxZ);

/// <summary>Immutable map-axis segments in signed 1/256-tile units, relative to the physical origin.</summary>
public sealed class RenderClipFaces
{
    private readonly RenderWallFace[] _segments;
    public ReadOnlySpan<RenderWallFace> Segments => _segments;
    public RenderClipFaces(ReadOnlySpan<RenderWallFace> segments)
    {
        if (segments.Length > 32) throw new InvalidDataException("render clips: face cap");
        foreach (var s in segments)
        {
            RenderProfile.ValidatePoint(s.Start); RenderProfile.ValidatePoint(s.End);
            if (s.Start == s.End) throw new InvalidDataException("render clips: empty face");
        }
        _segments = segments.ToArray();
    }
}

/// <summary>Authored visual intent only; clear selects the current drawn-art engine fallback.</summary>
public readonly record struct ClipVisualFacts
{
    public ClipVisualFields Fields { get; init; }
    public ClipVisualFields ClearFields { get; init; }
    public uint Profile { get; init; }
    public RenderClipFaces? Faces { get; init; }
    public RenderPoint Origin { get; init; }
    public RenderClipExtent Cover { get; init; }
    public bool Has(ClipVisualFields field) => (Fields & field) == field;
    public ClipVisualFacts Overlay(in ClipVisualFacts patch)
    {
        var affected = patch.Fields | patch.ClearFields;
        return new()
        {
            Fields = (Fields & ~affected) | patch.Fields,
            ClearFields = (ClearFields & ~affected) | patch.ClearFields,
            Profile = (affected & ClipVisualFields.Profile) != 0 ? patch.Profile : Profile,
            Faces = (affected & ClipVisualFields.Faces) != 0 ? patch.Faces : Faces,
            Origin = (affected & ClipVisualFields.Origin) != 0 ? patch.Origin : Origin,
            Cover = (affected & ClipVisualFields.Cover) != 0 ? patch.Cover : Cover
        };
    }
    internal void Validate(RenderProfiles profiles)
    {
        if (((Fields | ClearFields) & ~ClipVisualFields.All) != 0 || (Fields & ClearFields) != 0 ||
            Has(ClipVisualFields.Profile) != (Profile != 0) || Has(ClipVisualFields.Faces) != (Faces != null) ||
            (!Has(ClipVisualFields.Origin) && Origin != default) || (!Has(ClipVisualFields.Cover) && Cover != default) ||
            Cover.MinZ > Cover.MaxZ || !RenderProfile.Coordinate(Cover.MinZ) || !RenderProfile.Coordinate(Cover.MaxZ))
            throw new InvalidDataException("render clips: fields/unused payload/extent");
        RenderProfile.ValidatePoint(Origin);
        if (Has(ClipVisualFields.Profile) && profiles.Find(Profile) == null)
            throw new InvalidDataException("render clips: missing profile");
    }
}

public readonly record struct RenderClipRecord(ushort Graphic, RenderContext Context, ClipVisualFacts Facts)
{
    internal int Key => Graphic * 2 + (int)Context;
}

public sealed class RenderClips
{
    public static RenderClips Empty { get; } = new([]);
    private readonly RenderClipRecord[] _rows;
    public ReadOnlySpan<RenderClipRecord> Records => _rows;
    public RenderProfiles Profiles { get; }
    public RenderClips(IEnumerable<RenderClipRecord> rows, RenderProfiles? profiles = null)
    {
        Profiles = profiles ?? RenderProfiles.Empty;
        _rows = rows.Take(131073).OrderBy(r => r.Key).ToArray();
        if (_rows.Length > 131072) throw new InvalidDataException("render clips: row cap");
        for (int i = 0; i < _rows.Length; i++)
        {
            var r = _rows[i];
            if (!Enum.IsDefined(r.Context) || i > 0 && _rows[i - 1].Key == r.Key)
                throw new InvalidDataException("render clips: invalid/duplicate key");
            r.Facts.Validate(Profiles);
        }
    }
    public ClipVisualFacts Find(ushort graphic, RenderContext context)
    {
        if (!Enum.IsDefined(context)) return default;
        int key = graphic * 2 + (int)context, lo = 0, hi = _rows.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1, cmp = _rows[mid].Key.CompareTo(key);
            if (cmp == 0) return _rows[mid].Facts;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return default;
    }
    public ClipVisualFacts Resolve(ushort original, ushort drawn, RenderContext context)
    {
        var facts = Find(original, context);
        return original == drawn ? facts : facts.Overlay(Find(drawn, context));
    }
}

public sealed partial class RenderMetadata
{
    public RenderClips Clips { get; private init; } = RenderClips.Empty;
    public RenderMetadata(RenderMetadata source, RenderClips clips) : this(source.Items.ToArray(), source.Poses)
    {
        Statics = source.Statics; Seasons = source.Seasons; Clips = clips; PlacementPatches = source.PlacementPatches;
    }
    public ClipVisualFacts ResolveClip(ushort originalGraphic, ushort drawnGraphic, RenderContext context = RenderContext.World)
        => Clips.Resolve(originalGraphic, drawnGraphic, context);
}
