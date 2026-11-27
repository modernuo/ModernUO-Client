using System.Globalization;
using System.Text;
using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderGroupJson
{
    public static RenderGroupCatalog Parse(string text) => RenderGroupJsonInput.Parse(text, root =>
    {
        var fields = RenderGroupJsonInput.Object(root, "renderMetadata", "kind", "records");
        RenderGroupJsonInput.Header(fields, "groups");
        var templates = new List<RenderGroupTemplate>();
        foreach (var value in RenderGroupJsonInput.Array(fields, "records", RenderMetadataFile.MaxRows))
        {
            var row = RenderGroupJsonInput.Object(value, "id", "members");
            var members = new List<RenderGroupMember>();
            foreach (var member in RenderGroupJsonInput.Array(row, "members", 1024))
            {
                var m = RenderGroupJsonInput.Object(member, "graphic", "x", "y", "z", "role", "socket");
                var role = RenderGroupJsonInput.Required(m, "role").GetString() switch
                {
                    "component" => RenderGroupRole.Component, "roof" => RenderGroupRole.Roof,
                    "foliage" => RenderGroupRole.Foliage, "continuity" => RenderGroupRole.Continuity,
                    "enclosure" => RenderGroupRole.Enclosure, "animationSync" => RenderGroupRole.AnimationSync,
                    _ => throw new InvalidDataException("render groups: unknown role")
                };
                members.Add(new((ushort)RenderGroupJsonInput.Int(m, "graphic", 1, 65534),
                    (short)RenderGroupJsonInput.Int(m, "x", short.MinValue, short.MaxValue),
                    (short)RenderGroupJsonInput.Int(m, "y", short.MinValue, short.MaxValue),
                    (short)RenderGroupJsonInput.Int(m, "z", short.MinValue, short.MaxValue), role,
                    (uint)RenderGroupJsonInput.Int(m, "socket", 0, uint.MaxValue)));
            }
            templates.Add(new((uint)RenderGroupJsonInput.Int(row, "id", 1, uint.MaxValue), members));
        }
        return new RenderGroupCatalog(templates);
    });

    public static string Export(RenderGroupCatalog groups) => RenderGroupJsonInput.Write(w =>
    {
        w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "groups"); w.WriteStartArray("records");
        foreach (var t in groups.Templates)
        {
            w.WriteStartObject(); w.WriteNumber("id", t.Id); w.WriteStartArray("members");
            foreach (var m in t.Members)
            {
                w.WriteStartObject(); w.WriteNumber("graphic", m.Graphic); w.WriteNumber("x", m.X); w.WriteNumber("y", m.Y); w.WriteNumber("z", m.Z);
                w.WriteString("role", m.Role switch { RenderGroupRole.AnimationSync => "animationSync", _ => m.Role.ToString().ToLowerInvariant() });
                w.WriteNumber("socket", m.Socket); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject();
    });
}

internal static class RenderGroupJsonInput
{
    internal static T Parse<T>(string text, Func<JsonElement, T> parse)
    {
        if (Encoding.UTF8.GetByteCount(text) > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render groups/placements: JSON cap");
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return parse(doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        { throw new InvalidDataException("render groups/placements: invalid JSON value", e); }
    }

    internal static Dictionary<string, JsonElement> Object(JsonElement value, params string[] allowed)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("render groups/placements: expected object");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in value.EnumerateObject())
            if (!allowed.Contains(p.Name) || !fields.TryAdd(p.Name, p.Value))
                throw new InvalidDataException($"render groups/placements: unknown/duplicate key {p.Name}");
        return fields;
    }

    internal static JsonElement Required(Dictionary<string, JsonElement> fields, string name) =>
        fields.TryGetValue(name, out var value) ? value : throw new InvalidDataException($"render groups/placements: missing {name}");

    internal static long Int(Dictionary<string, JsonElement> fields, string name, long min, long max)
    {
        var value = Required(fields, name);
        long result;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out result)) { }
        else if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result)) { }
        else throw new InvalidDataException("render groups/placements: expected integer");
        if (result < min || result > max) throw new InvalidDataException("render groups/placements: integer range");
        return result;
    }

    internal static JsonElement.ArrayEnumerator Array(Dictionary<string, JsonElement> fields, string name, int cap)
    {
        var value = Required(fields, name);
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > cap) throw new InvalidDataException("render groups/placements: array cap");
        return value.EnumerateArray();
    }

    internal static void Header(Dictionary<string, JsonElement> fields, string kind)
    {
        Int(fields, "renderMetadata", 1, 1);
        if (Required(fields, "kind").GetString() != kind) throw new InvalidDataException("render groups/placements: kind");
    }

    internal static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" })) write(w);
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }
}
