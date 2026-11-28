using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Reviewed item authoring input; merging and clear happen offline, never in the client.</summary>
public static class RenderMetadataJson
{
    public static RenderMetadataTable Parse(string text, RenderMetadata? baseline = null)
    {
        if (Encoding.UTF8.GetByteCount(text) > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render items: JSON length cap");
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = Object(doc.RootElement, "renderMetadata", "kind", "records", "dependencies");
            int schema = (int)Integer(Required(root, "renderMetadata"), 1, 2);
            if (Required(root, "kind").GetString() != "items")
                throw new InvalidDataException("render items: expected kind items");
            var rows = new Dictionary<ushort, ItemVisualFacts>();
            if (baseline != null) foreach (var row in baseline.Items) rows.Add(row.Graphic, row.Facts);
            var seen = new HashSet<ushort>();
            var records = Required(root, "records");
            if (records.ValueKind != JsonValueKind.Array || records.GetArrayLength() > RenderMetadataFile.MaxRows)
                throw new InvalidDataException("render items: expected bounded records array");
            foreach (var record in records.EnumerateArray())
            {
                var row = schema == 1 ? Object(record, "graphic", "mount", "riderOffsetY", "clear") :
                    Object(record, "graphic", "mount", "riderOffsetY", "clear", "amountVariants", "stackOffset", "field", "fieldReplacement");
                ushort graphic = (ushort)Integer(Required(row, "graphic"), 0, ushort.MaxValue);
                if (!seen.Add(graphic)) throw new InvalidDataException($"render items: duplicate graphic {graphic}");
                rows.TryGetValue(graphic, out var facts);
                if (row.TryGetValue("clear", out var clear))
                {
                    if (clear.ValueKind != JsonValueKind.Array) throw new InvalidDataException("render items: clear must be an array");
                    var names = new HashSet<string>();
                    foreach (var field in clear.EnumerateArray())
                    {
                        string name = field.GetString() ?? "";
                        if (!names.Add(name) || row.ContainsKey(name)) throw new InvalidDataException("render items: repeated/overlapping clear");
                        facts = name switch
                        {
                            "mount" => facts with { Fields = facts.Fields & ~ItemVisualFields.MountBody, MountMode = 0, Body = 0 },
                            "riderOffsetY" => facts with { Fields = facts.Fields & ~ItemVisualFields.RiderOffsetY, RiderOffsetY = 0 },
                            "amountVariants" when schema == 2 => facts with { Fields = facts.Fields & ~ItemVisualFields.AmountVariants, AmountVariants = null },
                            "stackOffset" when schema == 2 => facts with { Fields = facts.Fields & ~ItemVisualFields.StackOffset, StackOffset = default },
                            "field" when schema == 2 => facts with { Fields = facts.Fields & ~ItemVisualFields.Field, Field = default },
                            "fieldReplacement" when schema == 2 => facts with { Fields = facts.Fields & ~ItemVisualFields.FieldReplacement, FieldReplacement = default },
                            _ => throw new InvalidDataException($"render items: unknown clear field {name}"),
                        };
                    }
                }
                if (row.TryGetValue("mount", out var mount))
                {
                    var m = Object(mount, "mode", "body");
                    var mode = Required(m, "mode").GetString() switch
                    {
                        "none" => MountBodyMode.None,
                        "explicit" => MountBodyMode.Explicit,
                        "tileAnimId" => MountBodyMode.TileAnimId,
                        _ => throw new InvalidDataException("render items: unknown mount mode"),
                    };
                    ushort body = 0;
                    if (mode == MountBodyMode.None)
                    {
                        if (m.ContainsKey("body")) throw new InvalidDataException("render items: none cannot have a body");
                    }
                    else body = (ushort)Integer(Required(m, "body"), 0, ushort.MaxValue);
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.MountBody, MountMode = mode, Body = body };
                }
                if (row.TryGetValue("riderOffsetY", out var offset))
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.RiderOffsetY, RiderOffsetY = (sbyte)Integer(offset, sbyte.MinValue, sbyte.MaxValue) };
                if (row.TryGetValue("amountVariants", out var variants))
                {
                    if (variants.ValueKind != JsonValueKind.Array || variants.GetArrayLength() > 65536)
                        throw new InvalidDataException("render items: bounded amountVariants array required");
                    var entries = new List<ItemAmountVariant>();
                    foreach (var v in variants.EnumerateArray())
                    {
                        var e = Object(v, "minimum", "graphic");
                        entries.Add(new((ushort)Integer(Required(e, "minimum"), 0, 65535), (ushort)Integer(Required(e, "graphic"), 0, 65535)));
                    }
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.AmountVariants, AmountVariants = new(entries.ToArray()) };
                }
                if (row.TryGetValue("stackOffset", out var stack))
                {
                    var point = Object(stack, "x", "y");
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.StackOffset,
                        StackOffset = new((short)Integer(Required(point, "x"), short.MinValue, short.MaxValue),
                            (short)Integer(Required(point, "y"), short.MinValue, short.MaxValue)) };
                }
                if (row.TryGetValue("field", out var fieldValue))
                {
                    var kind = fieldValue.GetString() switch
                    {
                        "none" => FieldVisualClass.None, "fire" => FieldVisualClass.Fire,
                        "paralyze" => FieldVisualClass.Paralyze, "energy" => FieldVisualClass.Energy,
                        "poison" => FieldVisualClass.Poison, "stone" => FieldVisualClass.Stone,
                        _ => throw new InvalidDataException("render items: unknown field class")
                    };
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.Field, Field = kind };
                }
                if (row.TryGetValue("fieldReplacement", out var replacement))
                {
                    var value = Object(replacement, "graphic", "hue");
                    facts = facts with { Fields = facts.Fields | ItemVisualFields.FieldReplacement,
                        FieldReplacement = new((ushort)Integer(Required(value, "graphic"), 0, 65535),
                            (ushort)Integer(Required(value, "hue"), 0, 65535)) };
                }
                if (facts.Fields == 0) rows.Remove(graphic); else rows[graphic] = facts;
            }
            var dependencies = new List<RenderMetadataDependency>();
            if (root.TryGetValue("dependencies", out var deps))
            {
                if (deps.ValueKind != JsonValueKind.Array || deps.GetArrayLength() > RenderMetadataFile.MaxRows)
                    throw new InvalidDataException("render items: expected bounded dependencies array");
                foreach (var value in deps.EnumerateArray())
                {
                    var d = Object(value, "kind", "id", "sha256");
                    var kind = Required(d, "kind").GetString() switch
                    {
                        "bodyContent" => RenderDependencyKind.BodyContent,
                        "artContent" => RenderDependencyKind.ArtContent,
                        "profiles" => RenderDependencyKind.Profiles,
                        "mapRegion" => RenderDependencyKind.MapRegion,
                        _ => throw new InvalidDataException("render items: unknown dependency kind"),
                    };
                    string hash = Required(d, "sha256").GetString() ?? "";
                    RenderMetadataFile.ValidateHash(hash);
                    dependencies.Add(new(kind, (uint)Integer(Required(d, "id"), 0, uint.MaxValue), hash.ToLowerInvariant()));
                }
            }
            var metadata = new RenderMetadata(rows.Select(row => new RenderItemRecord(row.Key, row.Value)));
            var ordered = dependencies.OrderBy(d => d.Kind).ThenBy(d => d.Id).ToArray();
            // Canonical semantic input hash excludes whitespace, paths, atlas indices and authoring order.
            string sourceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Export(metadata, ordered))));
            return RenderMetadataFile.ItemsTable(metadata, sourceHash, ordered);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new InvalidDataException($"render items: invalid JSON/value: {e.Message}", e);
        }
    }

    private static Dictionary<string, JsonElement> Object(JsonElement element, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("render items: expected object");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in element.EnumerateObject())
        {
            if (!allowed.Contains(p.Name)) throw new InvalidDataException($"render items: unknown key {p.Name}");
            if (!result.TryAdd(p.Name, p.Value)) throw new InvalidDataException($"render items: duplicate key {p.Name}");
        }
        return result;
    }

    private static JsonElement Required(Dictionary<string, JsonElement> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : throw new InvalidDataException($"render items: missing {key}");

    private static long Integer(JsonElement value, long min, long max)
    {
        long result;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out result)) { }
        else if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result)) { }
        else throw new InvalidDataException("render items: expected integer or 0x ID");
        if (result < min || result > max) throw new InvalidDataException($"render items: integer outside {min}..{max}");
        return result;
    }

    public static string Export(RenderMetadata metadata, ReadOnlySpan<RenderMetadataDependency> dependencies = default)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            bool extended = false;
            foreach (var item in metadata.Items) extended |= item.Facts.HasAmountVariants || item.Facts.HasStackOffset || item.Facts.HasField || item.Facts.HasFieldReplacement;
            w.WriteStartObject(); w.WriteNumber("renderMetadata", extended ? 2 : 1); w.WriteString("kind", "items");
            w.WriteStartArray("dependencies");
            foreach (var d in dependencies)
            {
                w.WriteStartObject();
                w.WriteString("kind", d.Kind switch
                {
                    RenderDependencyKind.BodyContent => "bodyContent", RenderDependencyKind.ArtContent => "artContent",
                    RenderDependencyKind.Profiles => "profiles", RenderDependencyKind.MapRegion => "mapRegion",
                    _ => throw new InvalidDataException("render items: unknown dependency kind"),
                });
                w.WriteNumber("id", d.Id); w.WriteString("sha256", d.Sha256); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteStartArray("records");
            foreach (var row in metadata.Items)
            {
                w.WriteStartObject(); w.WriteString("graphic", $"0x{row.Graphic:X4}");
                if (row.Facts.HasMountBody)
                {
                    w.WriteStartObject("mount");
                    w.WriteString("mode", row.Facts.MountMode switch { MountBodyMode.None => "none", MountBodyMode.Explicit => "explicit", _ => "tileAnimId" });
                    if (row.Facts.MountMode != MountBodyMode.None) w.WriteString("body", $"0x{row.Facts.Body:X4}");
                    w.WriteEndObject();
                }
                if (row.Facts.HasRiderOffsetY) w.WriteNumber("riderOffsetY", row.Facts.RiderOffsetY);
                if (row.Facts.HasAmountVariants)
                {
                    w.WriteStartArray("amountVariants");
                    foreach (var e in row.Facts.AmountVariants!.Entries)
                    {
                        w.WriteStartObject(); w.WriteNumber("minimum", e.Minimum); w.WriteString("graphic", $"0x{e.Graphic:X4}"); w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                if (row.Facts.HasField) w.WriteString("field", row.Facts.Field.ToString().ToLowerInvariant());
                if (row.Facts.HasFieldReplacement)
                {
                    w.WriteStartObject("fieldReplacement"); w.WriteString("graphic", $"0x{row.Facts.FieldReplacement.Graphic:X4}");
                    w.WriteNumber("hue", row.Facts.FieldReplacement.Hue); w.WriteEndObject();
                }
                if (row.Facts.HasStackOffset)
                {
                    w.WriteStartObject("stackOffset"); w.WriteNumber("x", row.Facts.StackOffset.X); w.WriteNumber("y", row.Facts.StackOffset.Y); w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }
}
