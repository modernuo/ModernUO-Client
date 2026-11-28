namespace Uo.Pack;

/// <summary>Signed untrimmed pixel-center coordinates; regions instead use half-open edges.</summary>
public readonly record struct RenderPoint(int X, int Y)
{
    public RenderPoint ReflectPixel(int originalWidth) => new(checked(originalWidth - 1 - X), Y);
    public RenderPoint ReflectMap() => new(Y, X);
}

public readonly record struct RenderSlice(int Left, int Top, int Right, int Bottom, int DepthOffset100, int HeightZ)
{
    public RenderSlice Reflect(int originalWidth) => this with { Left = checked(originalWidth - Right), Right = checked(originalWidth - Left) };
}

/// <summary>Independent visual intent, never collision geometry or cached image occupancy.</summary>
public sealed class RenderProfile
{
    private readonly RenderSlice[] _slices;
    private readonly RenderPoint[] _footprint, _landmarks;
    public uint Id { get; }
    public string Name { get; }
    public WeaponActionClass? WeaponClass { get; }
    public RenderEnclosureProfile? Enclosure { get; }
    public ReadOnlySpan<RenderSlice> Slices => _slices;
    public ReadOnlySpan<RenderPoint> Footprint => _footprint;
    /// <summary>Seated deformation breakpoints, ordered by strictly increasing untrimmed Y.</summary>
    public ReadOnlySpan<RenderPoint> Landmarks => _landmarks;

    public RenderProfile(uint id, ReadOnlySpan<RenderSlice> slices = default,
        ReadOnlySpan<RenderPoint> footprint = default, ReadOnlySpan<RenderPoint> landmarks = default, string? name = null, WeaponActionClass? weaponClass = null)
    {
        if (id == 0 || slices.Length > 512 || footprint.Length > 32 || landmarks.Length > 32 ||
            footprint.Length is 1 or 2) throw new InvalidDataException("render profiles: id/count cap");
        if (weaponClass.HasValue && ((byte)weaponClass.Value & ~3) != 0) throw new InvalidDataException("render profiles: weapon class");
        WeaponClass = weaponClass;
        Name = name ?? $"profile-{id:D8}";
        if (Name.Length is 0 or > 128 || Name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new InvalidDataException("render profiles: invalid stable name");
        Id = id; _slices = slices.ToArray(); _footprint = footprint.ToArray(); _landmarks = landmarks.ToArray();
        foreach (var s in slices)
            if (s.Left >= s.Right || s.Top >= s.Bottom || !Coordinate(s.Left) || !Coordinate(s.Right) ||
                !Coordinate(s.Top) || !Coordinate(s.Bottom) || !Coordinate(s.DepthOffset100) || !Coordinate(s.HeightZ))
                throw new InvalidDataException("render profiles: invalid slice");
        foreach (var p in footprint) ValidatePoint(p);
        foreach (var p in landmarks) ValidatePoint(p);
        for (int i = 1; i < landmarks.Length; i++)
            if (landmarks[i - 1].Y >= landmarks[i].Y) throw new InvalidDataException("render profiles: unordered landmarks");
        long sign = 0;
        for (int i = 0; i < footprint.Length; i++)
        {
            var a = footprint[i]; var b = footprint[(i + 1) % footprint.Length]; var c = footprint[(i + 2) % footprint.Length];
            long cross = (long)(b.X - a.X) * (c.Y - b.Y) - (long)(b.Y - a.Y) * (c.X - b.X);
            if (cross == 0 || sign != 0 && Math.Sign(cross) != sign) throw new InvalidDataException("render profiles: strictly convex footprint required");
            sign = Math.Sign(cross);
            // All vertices must lie strictly on the interior side of every edge (also rejects star polygons).
            for (int j = 0; j < footprint.Length; j++)
            {
                if (j == i || j == (i + 1) % footprint.Length) continue;
                var p = footprint[j];
                long side = (long)(b.X - a.X) * (p.Y - a.Y) - (long)(b.Y - a.Y) * (p.X - a.X);
                if (side == 0 || Math.Sign(side) != sign) throw new InvalidDataException("render profiles: self-intersecting/nonconvex footprint");
            }
        }
    }

    public static RenderProfile CreateEnclosure(uint id, RenderEnclosureProfile enclosure, string? name = null)
        => new(id,name,enclosure);

    private RenderProfile(uint id, string? name, RenderEnclosureProfile enclosure)
        : this(id, name: name)
    {
        Enclosure = enclosure ?? throw new ArgumentNullException(nameof(enclosure));
    }

    internal static bool Coordinate(int n) => n is >= -1_048_576 and <= 1_048_576;
    internal static void ValidatePoint(RenderPoint p)
    {
        if (!Coordinate(p.X) || !Coordinate(p.Y)) throw new InvalidDataException("render profiles: coordinate cap");
    }

    /// <summary>Exact rectangular partition of the untrimmed frame. No truncation, holes or overlapping coverage.</summary>
    public void ValidateCoverage(int width, int height, bool invisible)
    {
        if (width < 0 || height < 0 || width > 65535 || height > 65535) throw new InvalidDataException("render profiles: frame dimensions");
        if (invisible) { if (_slices.Length != 0) throw new InvalidDataException("render profiles: invisible pose has slices"); return; }
        if (width == 0 || height == 0 || _slices.Length == 0) throw new InvalidDataException("render profiles: empty visible pose");
        long area = 0;
        for (int i = 0; i < _slices.Length; i++)
        {
            var s = _slices[i];
            if (s.Left < 0 || s.Top < 0 || s.Right > width || s.Bottom > height) throw new InvalidDataException("render profiles: slice outside frame");
            area += (long)(s.Right - s.Left) * (s.Bottom - s.Top);
            for (int j = 0; j < i; j++)
            {
                var t = _slices[j];
                if (s.Left < t.Right && t.Left < s.Right && s.Top < t.Bottom && t.Top < s.Bottom)
                    throw new InvalidDataException("render profiles: overlapping slices");
            }
        }
        if (area != (long)width * height) throw new InvalidDataException("render profiles: slice coverage gap");
    }
}

public sealed class RenderProfiles
{
    private readonly RenderProfile[] _profiles;
    private readonly Dictionary<(uint Template, uint Socket), RenderEnclosureProfile>? _enclosures;
    public static RenderProfiles Empty { get; } = new([]);
    public ReadOnlySpan<RenderProfile> Entries => _profiles;
    public bool HasEnclosures => (_enclosures?.Count ?? 0) != 0;
    public RenderProfiles(IEnumerable<RenderProfile> profiles)
    {
        _profiles = profiles.OrderBy(p => p.Id).ToArray();
        if (_profiles.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != _profiles.Length)
            throw new InvalidDataException("render profiles: duplicate name");
        if (_profiles.Length > RenderMetadataFile.MaxRows) throw new InvalidDataException("render profiles: count cap");
        foreach (var profile in _profiles)
            if (profile.Enclosure is { } enclosure)
            {
                _enclosures ??= new();
                foreach (uint socket in new[] { enclosure.ContentSocket, enclosure.FrontSocket, enclosure.RearSocket })
                    if (!_enclosures.TryAdd((enclosure.Template, socket), enclosure))
                        throw new InvalidDataException("render enclosure: ambiguous profile binding");
            }
        for (int i = 1; i < _profiles.Length; i++)
            if (_profiles[i - 1].Id == _profiles[i].Id) throw new InvalidDataException("render profiles: duplicate id");
    }
    public RenderEnclosureProfile? FindEnclosure(uint template, uint socket)
        => _enclosures != null && _enclosures.TryGetValue((template, socket), out var profile) ? profile : null;

    public RenderProfile? Find(uint id)
    {
        int lo = 0, hi = _profiles.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1; int cmp = _profiles[mid].Id.CompareTo(id);
            if (cmp == 0) return _profiles[mid];
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return null;
    }
}
