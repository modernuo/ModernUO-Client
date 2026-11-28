using System.Text.Json;
using Uo.Pack;
using static Uo.Converter.RenderSemanticJson;

namespace Uo.Converter;

public static class RenderStaticJson
{
    private static readonly string[] Names = ["classification", "tree", "field", "chair", "lightEnabled", "lightShape", "lightColor", "lightClass", "lightPoint", "lightExtent", "facing", "cot", "fieldReplacement",
        "effectOrigin", "effectPivot", "contactAlignment", "cotExtent", "roofRole", "shadowCaster", "shadowOrigin", "phaseEligible"];

    public static RenderMetadataTable Parse(string text, RenderStaticTable? baseline = null)
    {
        using var doc = Document(text);
        var (_, records, deps) = Root(doc, "statics");
        var rows = (baseline ?? RenderStaticTable.Empty).Rows.ToArray().ToDictionary(r => (r.Graphic, r.Context), r => r.Facts);
        var seen = new HashSet<(ushort, RenderContext)>();
        foreach (var record in records)
        {
            var r = Object(record, ["graphic", "context", "clear", ..Names]);
            ushort graphic = (ushort)Integer(Required(r, "graphic"), 0, 0xFFFF);
            var context = r.TryGetValue("context", out var c) ? EnumValue<RenderContext>(c) : RenderContext.World;
            var key = (graphic, context);
            if (!seen.Add(key)) throw new InvalidDataException("render statics: duplicate key");
            rows.TryGetValue(key, out var f);
            if (r.TryGetValue("clear", out var clear))
            {
                var names = new HashSet<string>();
                foreach (var e in Array(clear, Names.Length))
                {
                    string name = String(e);
                    if (!Names.Contains(name) || !names.Add(name) || r.ContainsKey(name)) throw new InvalidDataException("render statics: unknown/overlapping clear");
                    f = f.Overlay(new() { ClearFields = Field(name) });
                }
            }
            foreach (string name in Names)
                if (r.TryGetValue(name, out var value)) f = f.Overlay(ReadValue(name, value) with { Fields = Field(name) });
            if ((f.Fields | f.ClearFields) == 0) rows.Remove(key); else rows[key] = f;
        }
        var result = new RenderStaticTable(rows.Select(r => new RenderStaticRecord(r.Key.Item1, r.Key.Item2, r.Value)));
        return RenderStaticFile.Table(result, Hash(Export(result, deps)), deps);
    }

    private static StaticVisualFields Field(string name) => Enum.Parse<StaticVisualFields>(char.ToUpperInvariant(name[0]) + name[1..]);

    private static JsonElement[] Tuple(JsonElement e, int count)
    {
        var a = Array(e, count);
        return a.Length == count ? a : throw new InvalidDataException("render statics: tuple size");
    }

    private static StaticVisualFacts ReadValue(string name, JsonElement e)
    {
        switch (name)
        {
            case "classification": return new() { Classification = EnumValue<StaticClassification>(e) };
            case "tree": return new() { Tree = EnumValue<TreePresentation>(e) };
            case "field": return new() { Field = EnumValue<FieldVisualClass>(e) };
            case "lightEnabled": return new() { LightEnabled = Boolean(e) };
            case "lightShape": return new() { LightShape = (byte)Integer(e, 0, 255) };
            case "lightClass": return new() { LightClass = EnumValue<LightClass>(e) };
            case "facing": return new() { Facing = EnumValue<StaticFacing>(e) };
            case "cot": return new() { Cot = EnumValue<CotOverride>(e) };
            case "roofRole": return new() { RoofRole = EnumValue<StaticRoofRole>(e) };
            case "shadowCaster": return new() { ShadowCaster = EnumValue<StaticShadowCaster>(e) };
            case "phaseEligible": return new() { PhaseEligible = Boolean(e) };
            case "effectOrigin": return new() { EffectOrigin = Point(e) };
            case "effectPivot": return new() { EffectPivot = Point(e) };
            case "contactAlignment": return new() { ContactAlignment = Point(e) };
            case "shadowOrigin": return new() { ShadowOrigin = Point(e) };
            case "cotExtent":
            {
                var a = Tuple(e, 2);
                return new() { CotExtent = new((short)Integer(a[0], short.MinValue, short.MaxValue), (short)Integer(a[1], short.MinValue, short.MaxValue)) };
            }
            case "lightPoint":
            {
                var a = Tuple(e, 2);
                return new() { LightPoint = new((short)Integer(a[0], short.MinValue, short.MaxValue), (short)Integer(a[1], short.MinValue, short.MaxValue)) };
            }
            case "lightExtent":
            {
                var a = Tuple(e, 2);
                return new() { LightExtent = new((short)Integer(a[0], short.MinValue, short.MaxValue), (short)Integer(a[1], short.MinValue, short.MaxValue)) };
            }
            case "lightColor":
            {
                var a = Object(e, "value", "isHue");
                return new() { LightColor = new((ushort)Integer(Required(a, "value"), 0, ushort.MaxValue), Boolean(Required(a, "isHue"))) };
            }
            case "fieldReplacement":
            {
                var a = Object(e, "graphic", "hue");
                return new() { FieldReplacement = new((ushort)Integer(Required(a, "graphic"), 0, ushort.MaxValue), (ushort)Integer(Required(a, "hue"), 0, ushort.MaxValue)) };
            }
            case "chair":
            {
                var a = Tuple(e, 7);
                return new() { Chair = new((sbyte)Integer(a[0], -1, 7), (sbyte)Integer(a[1], -1, 7), (sbyte)Integer(a[2], -1, 7),
                    (sbyte)Integer(a[3], -1, 7), (sbyte)Integer(a[4], -128, 127), (sbyte)Integer(a[5], -128, 127), Boolean(a[6])) };
            }
            default: throw new InvalidDataException("render statics: unknown field");
        }
    }

    private static StaticPixelPoint Point(JsonElement e)
    {
        var a = Tuple(e, 2);
        return new((short)Integer(a[0], short.MinValue, short.MaxValue), (short)Integer(a[1], short.MinValue, short.MaxValue));
    }

    private static void WritePoint(Utf8JsonWriter w, StaticPixelPoint point)
    {
        w.WriteStartArray(); w.WriteNumberValue(point.X); w.WriteNumberValue(point.Y); w.WriteEndArray();
    }

    public static string Export(RenderStaticTable table, ReadOnlySpan<RenderMetadataDependency> dependencies = default) =>
        RenderSemanticJson.Export("statics", dependencies, w =>
        {
            foreach (var r in table.Rows)
            {
                w.WriteStartObject(); w.WriteString("graphic", $"0x{r.Graphic:X4}"); w.WriteString("context", Name(r.Context));
                var f = r.Facts;
                foreach (string name in Names)
                    if (f.Has(Field(name)))
                    {
                        w.WritePropertyName(name);
                        switch (name)
                        {
                            case "classification": w.WriteStringValue(Name(f.Classification)); break;
                            case "tree": w.WriteStringValue(Name(f.Tree)); break;
                            case "field": w.WriteStringValue(Name(f.Field)); break;
                            case "lightEnabled": w.WriteBooleanValue(f.LightEnabled); break;
                            case "lightShape": w.WriteNumberValue(f.LightShape); break;
                            case "lightClass": w.WriteStringValue(Name(f.LightClass)); break;
                            case "facing": w.WriteStringValue(Name(f.Facing)); break;
                            case "cot": w.WriteStringValue(Name(f.Cot)); break;
                            case "roofRole": w.WriteStringValue(Name(f.RoofRole)); break;
                            case "shadowCaster": w.WriteStringValue(Name(f.ShadowCaster)); break;
                            case "phaseEligible": w.WriteBooleanValue(f.PhaseEligible); break;
                            case "effectOrigin": WritePoint(w, f.EffectOrigin); break;
                            case "effectPivot": WritePoint(w, f.EffectPivot); break;
                            case "contactAlignment": WritePoint(w, f.ContactAlignment); break;
                            case "shadowOrigin": WritePoint(w, f.ShadowOrigin); break;
                            case "cotExtent": w.WriteStartArray(); w.WriteNumberValue(f.CotExtent.MinZ); w.WriteNumberValue(f.CotExtent.MaxZ); w.WriteEndArray(); break;
                            case "lightPoint": w.WriteStartArray(); w.WriteNumberValue(f.LightPoint.X); w.WriteNumberValue(f.LightPoint.Y); w.WriteEndArray(); break;
                            case "lightExtent": w.WriteStartArray(); w.WriteNumberValue(f.LightExtent.MinZ); w.WriteNumberValue(f.LightExtent.MaxZ); w.WriteEndArray(); break;
                            case "lightColor":
                                w.WriteStartObject(); w.WriteNumber("value", f.LightColor.Value); w.WriteBoolean("isHue", f.LightColor.IsHue); w.WriteEndObject(); break;
                            case "fieldReplacement":
                                w.WriteStartObject(); w.WriteNumber("graphic", f.FieldReplacement.Graphic); w.WriteNumber("hue", f.FieldReplacement.Hue); w.WriteEndObject(); break;
                            case "chair":
                                var chair = f.Chair;
                                w.WriteStartArray(); w.WriteNumberValue(chair.Direction1); w.WriteNumberValue(chair.Direction2); w.WriteNumberValue(chair.Direction3);
                                w.WriteNumberValue(chair.Direction4); w.WriteNumberValue(chair.OffsetY); w.WriteNumberValue(chair.MirrorOffsetY); w.WriteBooleanValue(chair.DrawBack); w.WriteEndArray(); break;
                        }
                    }
                if (f.ClearFields != 0)
                {
                    w.WriteStartArray("clear");
                    foreach (string name in Names) if ((f.ClearFields & Field(name)) != 0) w.WriteStringValue(name);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
        });
}
