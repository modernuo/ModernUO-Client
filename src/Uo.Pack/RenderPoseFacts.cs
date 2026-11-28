namespace Uo.Pack;

public enum VisualBodyKind : byte { Other, Human, Gargoyle }
[Flags]
public enum WeaponActionClass : byte { None = 0, IdleTwoHanded = 1, WalkTwoHanded = 2, TwoHanded = 3 }

[Flags]
public enum PoseVisualFields : uint
{
    None = 0, Ground = 1, RiderSeat = 2, LaunchMain = 4, LaunchOff = 8, Contact = 16,
    Light = 32, ShadowOrigin = 64, SliceProfile = 128, FootprintProfile = 256,
    LandmarkProfile = 512, Invisible = 1024, VisualBodyKind = 2048, GhostTarget = 4096, ActionProfile = 8192, ShadowCaster = 16384, All = 32767
}

public readonly record struct PoseVisualFacts(PoseVisualFields Fields, PoseVisualFields Clear,
    RenderPoint Ground = default, RenderPoint RiderSeat = default, RenderPoint LaunchMain = default,
    RenderPoint LaunchOff = default, RenderPoint Contact = default, RenderPoint Light = default,
    RenderPoint ShadowOrigin = default, uint SliceProfile = 0, uint FootprintProfile = 0,
    uint LandmarkProfile = 0, bool Invisible = false, PoseVisualFields Mirrored = 0,
    VisualBodyKind VisualBodyKind = default, ushort GhostTarget = 0, uint ActionProfile = 0)
{
    public StaticShadowCaster ShadowCaster { get; init; }

    public RenderPoint Anchor(PoseVisualFields field) => field switch
    {
        PoseVisualFields.Ground => Ground, PoseVisualFields.RiderSeat => RiderSeat,
        PoseVisualFields.LaunchMain => LaunchMain, PoseVisualFields.LaunchOff => LaunchOff,
        PoseVisualFields.Contact => Contact, PoseVisualFields.Light => Light,
        PoseVisualFields.ShadowOrigin => ShadowOrigin,
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };

    internal PoseVisualFacts Overlay(in PoseVisualFacts patch, bool mirrored)
    {
        var replace = patch.Fields | patch.Clear;
        var result = this with { Fields = (Fields & ~replace) | patch.Fields,
            Clear = (Clear & ~replace) | patch.Clear,
            Mirrored = (Mirrored & ~replace) | (mirrored ? patch.Fields & (PoseVisualFields)1023 : 0) };
        for (int i = 0; i < 11; i++)
        {
            var f = (PoseVisualFields)(1U << i);
            if ((replace & f) != 0) result = result.Set(f, (patch.Fields & f) != 0 ? patch.AnchorOrDefault(f) : default,
                (patch.Fields & f) != 0 ? patch.Profile(f) : 0, (patch.Fields & f) != 0 && patch.Invisible);
        }
        if ((replace & PoseVisualFields.VisualBodyKind) != 0) result = result with { VisualBodyKind = (patch.Fields & PoseVisualFields.VisualBodyKind) != 0 ? patch.VisualBodyKind : default };
        if ((replace & PoseVisualFields.GhostTarget) != 0) result = result with { GhostTarget = (patch.Fields & PoseVisualFields.GhostTarget) != 0 ? patch.GhostTarget : (ushort)0 };
        if ((replace & PoseVisualFields.ActionProfile) != 0) result = result with { ActionProfile = (patch.Fields & PoseVisualFields.ActionProfile) != 0 ? patch.ActionProfile : 0 };
        if ((replace & PoseVisualFields.ShadowCaster) != 0) result = result with { ShadowCaster = (patch.Fields & PoseVisualFields.ShadowCaster) != 0 ? patch.ShadowCaster : default };
        return result;
    }
    private RenderPoint AnchorOrDefault(PoseVisualFields f) => (uint)f <= 64 ? Anchor(f) : default;
    public uint Profile(PoseVisualFields f) => f switch { PoseVisualFields.SliceProfile => SliceProfile,
        PoseVisualFields.FootprintProfile => FootprintProfile, PoseVisualFields.LandmarkProfile => LandmarkProfile, PoseVisualFields.ActionProfile => ActionProfile, _ => 0 };
    public PoseVisualFacts Set(PoseVisualFields f, RenderPoint p = default, uint profile = 0, bool invisible = false) => f switch
    {
        PoseVisualFields.Ground => this with { Ground = p }, PoseVisualFields.RiderSeat => this with { RiderSeat = p },
        PoseVisualFields.LaunchMain => this with { LaunchMain = p }, PoseVisualFields.LaunchOff => this with { LaunchOff = p },
        PoseVisualFields.Contact => this with { Contact = p }, PoseVisualFields.Light => this with { Light = p },
        PoseVisualFields.ShadowOrigin => this with { ShadowOrigin = p }, PoseVisualFields.SliceProfile => this with { SliceProfile = profile },
        PoseVisualFields.FootprintProfile => this with { FootprintProfile = profile }, PoseVisualFields.LandmarkProfile => this with { LandmarkProfile = profile },
        PoseVisualFields.Invisible => this with { Invisible = invisible }, PoseVisualFields.ActionProfile => this with { ActionProfile = profile }, _ => throw new ArgumentOutOfRangeException(nameof(f))
    };
}

/// <summary>Null selectors are body/action defaults; frame intervals are half-open ordinals, never global indices.</summary>
public readonly record struct RenderPoseRecord(ushort Body, PoseKind Pose, ushort? Action, byte? Direction,
    ushort? FirstFrame, uint EndFrame, byte? MirrorDirection, PoseVisualFacts Facts)
{
    public int Specificity => FirstFrame.HasValue ? 3 : Direction.HasValue ? 2 : Action.HasValue ? 1 : 0;
}

public sealed class RenderPoses
{
    private readonly RenderPoseRecord[] _records;
    private readonly Dictionary<ushort, (int Start, int End)> _bodies = new();
    public static RenderPoses Empty { get; } = new([], RenderProfiles.Empty);
    public ReadOnlySpan<RenderPoseRecord> Records => _records;
    public RenderProfiles Profiles { get; }
    public RenderPoses(IEnumerable<RenderPoseRecord> records, RenderProfiles profiles)
    {
        Profiles = profiles;
        _records = records.OrderBy(r => r.Body).ThenBy(r => r.Pose).ThenBy(r => r.Specificity)
            .ThenBy(r => r.Action).ThenBy(r => r.Direction).ThenBy(r => r.FirstFrame).ToArray();
        if (_records.Length > RenderMetadataFile.MaxRows) throw new InvalidDataException("render poses: row cap");
        for (int i = 0; i < _records.Length; i++)
        {
            var r = _records[i]; var f = r.Facts;
            if (!Enum.IsDefined(r.Pose) || r.Body == AnimConst.NoBody || r.Direction > 7 || r.MirrorDirection > 7 ||
                r.Direction.HasValue && !r.Action.HasValue || r.FirstFrame.HasValue && !r.Direction.HasValue ||
                r.FirstFrame.HasValue && (r.EndFrame <= r.FirstFrame || r.EndFrame > 65536) ||
                !r.FirstFrame.HasValue && r.EndFrame != 0 || r.MirrorDirection.HasValue && (!r.Direction.HasValue || r.MirrorDirection == r.Direction) ||
                ((f.Fields | f.Clear) & ~PoseVisualFields.All) != 0 || (f.Fields | f.Clear) == 0 || (f.Fields & f.Clear) != 0 || f.Mirrored != 0)
                throw new InvalidDataException("render poses: selectors/fields");
            for (int bit = 0; bit < 11; bit++)
            {
                var field = (PoseVisualFields)(1U << bit);
                if (bit < 7) { RenderProfilesPoint(f.Anchor(field)); if ((f.Fields & field) == 0 && f.Anchor(field) != default) throw new InvalidDataException("render poses: unused anchor"); }
                else if (bit < 10)
                {
                    uint id = f.Profile(field);
                    if ((f.Fields & field) != 0 ? id == 0 || profiles.Find(id) == null : id != 0)
                        throw new InvalidDataException("render poses: missing/unused profile");
                }
            }
            if ((f.Fields & PoseVisualFields.Invisible) == 0 && f.Invisible) throw new InvalidDataException("render poses: unused invisible");
            if (!Enum.IsDefined(f.ShadowCaster) || (f.Fields & PoseVisualFields.ShadowCaster) == 0 && f.ShadowCaster != default)
                throw new InvalidDataException("render poses: shadow caster/unused policy");
            if (!Enum.IsDefined(f.VisualBodyKind) || (f.Fields & PoseVisualFields.VisualBodyKind) == 0 && f.VisualBodyKind != default ||
                f.GhostTarget == AnimConst.NoBody || (f.Fields & PoseVisualFields.GhostTarget) == 0 && f.GhostTarget != 0 ||
                ((f.Fields & PoseVisualFields.ActionProfile) != 0 ? f.ActionProfile == 0 || profiles.Find(f.ActionProfile)?.WeaponClass == null : f.ActionProfile != 0))
                throw new InvalidDataException("render poses: visual capabilities/action reference");
            if (!_bodies.TryGetValue(r.Body, out var range)) range = (i, i);
            if (i > 0)
            {
                var p = _records[i - 1];
                if (p.Body == r.Body && p.Pose == r.Pose && p.Specificity == r.Specificity && p.Action == r.Action && p.Direction == r.Direction &&
                    (!r.FirstFrame.HasValue || p.EndFrame > r.FirstFrame))
                    throw new InvalidDataException("render poses: duplicate/overlapping selectors");
            }
            _bodies[r.Body] = (range.Start, i + 1);
        }
        foreach (var group in _records.Where(r => r.MirrorDirection.HasValue)
            .GroupBy(r => (r.Body, r.Pose, r.Action, r.MirrorDirection, r.Specificity)))
        {
            RenderPoseRecord? previous = null;
            foreach (var r in group.OrderBy(r => r.FirstFrame))
            {
                if (previous is { } p && (!r.FirstFrame.HasValue || p.EndFrame > r.FirstFrame))
                    throw new InvalidDataException("render poses: ambiguous mirrored selectors");
                previous = r;
            }
        }
    }
    private static void RenderProfilesPoint(RenderPoint p) => RenderProfile.ValidatePoint(p);

    public PoseVisualFacts ResolveBody(ushort body, PoseKind pose)
    {
        if (!_bodies.TryGetValue(body, out var range)) return default;
        PoseVisualFacts result = default;
        for (int i = range.Start; i < range.End; i++)
        {
            ref readonly var row = ref _records[i];
            if (row.Pose == pose && row.Specificity == 0) result = result.Overlay(row.Facts, false);
        }
        return result;
    }

    public PoseVisualFacts Resolve(in PoseKey key)
    {
        // PoseKind is a closed byte range; runtime enum metadata caches can be reclaimed after warmup.
        if (key.Direction > 7 || key.Pose > PoseKind.Seated || !_bodies.TryGetValue(key.Body, out var range)) return default;
        PoseVisualFacts facts = default;
        // Body/action defaults precede the complete reused hierarchy, then explicit world-direction patches.
        for (int pass = 0; pass < 3; pass++)
        {
            for (int level = pass == 0 ? 0 : 2; level <= (pass == 0 ? 1 : 3); level++)
                for (int i = range.Start; i < range.End; i++)
                {
                    ref readonly var r = ref _records[i];
                    if (r.Pose != key.Pose || r.Specificity != level || r.Action.HasValue && r.Action != key.Action ||
                        r.FirstFrame.HasValue && (key.Frame < r.FirstFrame || key.Frame >= r.EndFrame)) continue;
                    bool mirror = r.Direction.HasValue && r.Direction != key.Direction && r.MirrorDirection == key.Direction;
                    if (pass == 1 && !mirror || pass == 2 && r.Direction != key.Direction) continue;
                    facts = facts.Overlay(r.Facts, mirror);
                }
        }
        return facts;
    }
}
