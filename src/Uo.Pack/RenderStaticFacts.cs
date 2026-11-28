namespace Uo.Pack;

[Flags]
public enum StaticVisualFields : uint
{
    None = 0, Classification = 1, Tree = 2, Field = 4, Chair = 8,
    LightEnabled = 16, LightShape = 32, LightColor = 64, LightClass = 128,
    LightPoint = 256, LightExtent = 512, Facing = 1024, Cot = 2048,
    FieldReplacement = 4096,
    EffectOrigin = 8192, EffectPivot = 16384, ContactAlignment = 32768, CotExtent = 65536,
    RoofRole = 131072, ShadowCaster = 262144, ShadowOrigin = 524288, PhaseEligible = 1048576,
    All = 2097151
}

[Flags]
public enum StaticClassification : byte { None = 0, Cave = 1, Vegetation = 2, Rock = 4, PassableVegetation = 8 }
public enum TreePresentation : byte { None, Hatched, Plain, ImpassableHatched, ImpassablePlain }
public enum FieldVisualClass : byte { None, Fire, Paralyze, Energy, Poison, Stone }
public enum StaticFacing : byte { None, X, Y, Both }
public enum CotOverride : byte { Default, Eligible, Exempt }
public enum StaticRoofRole : byte { None, RoofComponent, CutoffCover }
public enum StaticShadowCaster : byte { Default, Never, ClassicSilhouette }
public readonly record struct StaticPixelPoint(short X, short Y);
public readonly record struct StaticLightExtent(short MinZ, short MaxZ);
public readonly record struct StaticZExtent(short MinZ, short MaxZ);
public readonly record struct EmitterColor(ushort Value, bool IsHue);
public readonly record struct FieldReplacement(ushort Graphic, ushort Hue);
public readonly record struct ChairVisual(sbyte Direction1, sbyte Direction2, sbyte Direction3, sbyte Direction4,
    sbyte OffsetY, sbyte MirrorOffsetY, bool DrawBack);

/// <summary>Authored facts only. Clear masks earlier authored values and selects canonical drawn-art fallback.</summary>
public readonly record struct StaticVisualFacts
{
    public StaticVisualFields Fields { get; init; }
    public StaticVisualFields ClearFields { get; init; }
    public StaticClassification Classification { get; init; }
    public TreePresentation Tree { get; init; }
    public FieldVisualClass Field { get; init; }
    public ChairVisual Chair { get; init; }
    public bool LightEnabled { get; init; }
    public byte LightShape { get; init; }
    public EmitterColor LightColor { get; init; }
    public LightClass LightClass { get; init; }
    public StaticPixelPoint LightPoint { get; init; }
    public StaticLightExtent LightExtent { get; init; }
    public StaticFacing Facing { get; init; }
    public CotOverride Cot { get; init; }
    public FieldReplacement FieldReplacement { get; init; }
    public StaticPixelPoint EffectOrigin { get; init; }
    public StaticPixelPoint EffectPivot { get; init; }
    public StaticPixelPoint ContactAlignment { get; init; }
    public StaticZExtent CotExtent { get; init; }
    public StaticRoofRole RoofRole { get; init; }
    public StaticShadowCaster ShadowCaster { get; init; }
    public StaticPixelPoint ShadowOrigin { get; init; }
    public bool PhaseEligible { get; init; }
    public bool Has(StaticVisualFields field) => (Fields & field) == field;

    public StaticVisualFacts Overlay(in StaticVisualFacts patch)
    {
        var affected = patch.Fields | patch.ClearFields;
        return new()
        {
            Fields = (Fields & ~affected) | patch.Fields,
            ClearFields = (ClearFields & ~affected) | patch.ClearFields,
            Classification = (affected & StaticVisualFields.Classification) != 0 ? patch.Classification : Classification,
            Tree = (affected & StaticVisualFields.Tree) != 0 ? patch.Tree : Tree,
            Field = (affected & StaticVisualFields.Field) != 0 ? patch.Field : Field,
            Chair = (affected & StaticVisualFields.Chair) != 0 ? patch.Chair : Chair,
            LightEnabled = (affected & StaticVisualFields.LightEnabled) != 0 ? patch.LightEnabled : LightEnabled,
            LightShape = (affected & StaticVisualFields.LightShape) != 0 ? patch.LightShape : LightShape,
            LightColor = (affected & StaticVisualFields.LightColor) != 0 ? patch.LightColor : LightColor,
            LightClass = (affected & StaticVisualFields.LightClass) != 0 ? patch.LightClass : LightClass,
            LightPoint = (affected & StaticVisualFields.LightPoint) != 0 ? patch.LightPoint : LightPoint,
            LightExtent = (affected & StaticVisualFields.LightExtent) != 0 ? patch.LightExtent : LightExtent,
            Facing = (affected & StaticVisualFields.Facing) != 0 ? patch.Facing : Facing,
            Cot = (affected & StaticVisualFields.Cot) != 0 ? patch.Cot : Cot,
            FieldReplacement = (affected & StaticVisualFields.FieldReplacement) != 0 ? patch.FieldReplacement : FieldReplacement,
            EffectOrigin = (affected & StaticVisualFields.EffectOrigin) != 0 ? patch.EffectOrigin : EffectOrigin,
            EffectPivot = (affected & StaticVisualFields.EffectPivot) != 0 ? patch.EffectPivot : EffectPivot,
            ContactAlignment = (affected & StaticVisualFields.ContactAlignment) != 0 ? patch.ContactAlignment : ContactAlignment,
            CotExtent = (affected & StaticVisualFields.CotExtent) != 0 ? patch.CotExtent : CotExtent,
            RoofRole = (affected & StaticVisualFields.RoofRole) != 0 ? patch.RoofRole : RoofRole,
            ShadowCaster = (affected & StaticVisualFields.ShadowCaster) != 0 ? patch.ShadowCaster : ShadowCaster,
            ShadowOrigin = (affected & StaticVisualFields.ShadowOrigin) != 0 ? patch.ShadowOrigin : ShadowOrigin,
            PhaseEligible = (affected & StaticVisualFields.PhaseEligible) != 0 ? patch.PhaseEligible : PhaseEligible,
        };
    }

    internal void Validate()
    {
        if (((Fields | ClearFields) & ~StaticVisualFields.All) != 0 || (Fields & ClearFields) != 0 ||
            (Classification & ~(StaticClassification.Cave | StaticClassification.Vegetation | StaticClassification.Rock | StaticClassification.PassableVegetation)) != 0 ||
            !Enum.IsDefined(Tree) || !Enum.IsDefined(Field) || !Enum.IsDefined(LightClass) || !Enum.IsDefined(Facing) || !Enum.IsDefined(Cot) ||
            !Enum.IsDefined(RoofRole) || !Enum.IsDefined(ShadowCaster) || CotExtent.MinZ > CotExtent.MaxZ ||
            LightExtent.MinZ > LightExtent.MaxZ ||
            Chair.Direction1 is < -1 or > 7 || Chair.Direction2 is < -1 or > 7 ||
            Chair.Direction3 is < -1 or > 7 || Chair.Direction4 is < -1 or > 7)
            throw new InvalidDataException("render statics: invalid fields/value");
        if ((!Has(StaticVisualFields.Classification) && Classification != default) ||
            (!Has(StaticVisualFields.Tree) && Tree != default) ||
            (!Has(StaticVisualFields.Field) && Field != default) ||
            (!Has(StaticVisualFields.Chair) && Chair != default) ||
            (!Has(StaticVisualFields.LightEnabled) && LightEnabled != default) ||
            (!Has(StaticVisualFields.LightShape) && LightShape != default) ||
            (!Has(StaticVisualFields.LightColor) && LightColor != default) ||
            (!Has(StaticVisualFields.LightClass) && LightClass != default) ||
            (!Has(StaticVisualFields.LightPoint) && LightPoint != default) ||
            (!Has(StaticVisualFields.LightExtent) && LightExtent != default) ||
            (!Has(StaticVisualFields.Facing) && Facing != default) ||
            (!Has(StaticVisualFields.Cot) && Cot != default) ||
            (!Has(StaticVisualFields.FieldReplacement) && FieldReplacement != default) ||
            (!Has(StaticVisualFields.EffectOrigin) && EffectOrigin != default) ||
            (!Has(StaticVisualFields.EffectPivot) && EffectPivot != default) ||
            (!Has(StaticVisualFields.ContactAlignment) && ContactAlignment != default) ||
            (!Has(StaticVisualFields.CotExtent) && CotExtent != default) ||
            (!Has(StaticVisualFields.RoofRole) && RoofRole != default) ||
            (!Has(StaticVisualFields.ShadowCaster) && ShadowCaster != default) ||
            (!Has(StaticVisualFields.ShadowOrigin) && ShadowOrigin != default) ||
            (!Has(StaticVisualFields.PhaseEligible) && PhaseEligible != default))
            throw new InvalidDataException("render statics: unused payload");
    }
}

public readonly record struct RenderStaticRecord(ushort Graphic, RenderContext Context, StaticVisualFacts Facts)
{
    internal int Key => Graphic * 2 + (int)Context;
}

public sealed class RenderStaticTable
{
    public static RenderStaticTable Empty { get; } = new([]);
    private readonly RenderStaticRecord[] _rows;
    public ReadOnlySpan<RenderStaticRecord> Rows => _rows;

    public RenderStaticTable(IEnumerable<RenderStaticRecord> rows)
    {
        _rows = rows.Take(131073).OrderBy(r => r.Key).ToArray();
        if (_rows.Length > 131072) throw new InvalidDataException("render statics: row cap");
        for (int i = 0; i < _rows.Length; i++)
        {
            var r = _rows[i];
            if (!Enum.IsDefined(r.Context) || (i > 0 && _rows[i - 1].Key == r.Key))
                throw new InvalidDataException("render statics: invalid/duplicate key");
            r.Facts.Validate();
        }
    }

    public StaticVisualFacts Find(ushort graphic, RenderContext context)
    {
        if (context > RenderContext.Effect) return default;
        int key = graphic * 2 + (int)context, lo = 0, hi = _rows.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int cmp = _rows[mid].Key.CompareTo(key);
            if (cmp == 0) return _rows[mid].Facts;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return default;
    }

    public StaticVisualFacts Resolve(ushort original, ushort drawn, RenderContext context)
    {
        var facts = Find(original, context);
        return original == drawn ? facts : facts.Overlay(Find(drawn, context));
    }
}
