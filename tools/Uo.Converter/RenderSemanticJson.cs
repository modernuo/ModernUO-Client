using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

internal static class RenderSemanticJson
{
    internal static JsonDocument Document(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render metadata: JSON length cap");
        try { return JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException e) { throw new InvalidDataException("render metadata: invalid JSON", e); }
    }

    internal static Dictionary<string, JsonElement> Object(JsonElement e, params string[] names)
    {
        if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException("render metadata: expected object");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
            if (!names.Contains(p.Name) || !result.TryAdd(p.Name, p.Value)) throw new InvalidDataException($"render metadata: unknown/duplicate key {p.Name}");
        return result;
    }

    internal static JsonElement Required(Dictionary<string, JsonElement> o, string name) => o.TryGetValue(name, out var e)
        ? e : throw new InvalidDataException($"render metadata: missing {name}");

    internal static JsonElement[] Array(JsonElement e, int max = RenderMetadataFile.MaxRows)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() > max) throw new InvalidDataException("render metadata: expected bounded array");
        return e.EnumerateArray().ToArray();
    }

    internal static long Integer(JsonElement e, long min, long max)
    {
        long value;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value)) { }
        else if (e.ValueKind == JsonValueKind.String && e.GetString() is { } s && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(s.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)) { }
        else throw new InvalidDataException("render metadata: expected integer/hex ID");
        if (value < min || value > max) throw new InvalidDataException("render metadata: integer range");
        return value;
    }

    internal static bool Boolean(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false,
        _ => throw new InvalidDataException("render metadata: expected boolean")
    };

    internal static string String(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new InvalidDataException("render metadata: expected string");
    internal static string Name(string value) => char.ToLowerInvariant(value[0]) + value[1..];
    internal static string Name<T>(T value) where T : struct, Enum => string.Join(",", value.ToString().Split(", ").Select(Name));

    internal static T EnumValue<T>(JsonElement e) where T : struct, Enum
    {
        string text = String(e);
        ulong value = 0;
        string[] parts = text.Split(',');
        if (parts.Length > 1 && !typeof(T).IsDefined(typeof(FlagsAttribute), false)) throw new InvalidDataException("render metadata: expected enum name");
        var seen = new HashSet<string>();
        foreach (string part in parts)
        {
            string? match = Enum.GetNames<T>().FirstOrDefault(n => Name(n) == part);
            if (match == null || !seen.Add(part)) throw new InvalidDataException("render metadata: unknown/duplicate enum name");
            value |= Convert.ToUInt64(Enum.Parse<T>(match));
        }
        return (T)Enum.ToObject(typeof(T), value);
    }

    internal static (Dictionary<string, JsonElement> Root, JsonElement[] Rows, RenderMetadataDependency[] Dependencies) Root(JsonDocument doc, string kind)
    {
        var root = Object(doc.RootElement, "renderMetadata", "kind", "records", "dependencies");
        Integer(Required(root, "renderMetadata"), 1, 1);
        if (String(Required(root, "kind")) != kind) throw new InvalidDataException("render metadata: wrong family");
        var deps = new List<RenderMetadataDependency>();
        if (root.TryGetValue("dependencies", out var array))
            foreach (var e in Array(array))
            {
                var d = Object(e, "kind", "id", "sha256");
                string hash = String(Required(d, "sha256")); RenderMetadataFile.ValidateHash(hash);
                deps.Add(new(EnumValue<RenderDependencyKind>(Required(d, "kind")), (uint)Integer(Required(d, "id"), 0, uint.MaxValue), hash.ToLowerInvariant()));
            }
        return (root, Array(Required(root, "records")), deps.OrderBy(d => d.Kind).ThenBy(d => d.Id).ToArray());
    }

    internal static string Export(string kind, ReadOnlySpan<RenderMetadataDependency> deps, Action<Utf8JsonWriter> rows)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new() { Indented = true, NewLine = "\n" }))
        {
            w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", kind);
            w.WriteStartArray("dependencies");
            foreach (var d in deps)
            {
                w.WriteStartObject(); w.WriteString("kind", Name(d.Kind)); w.WriteNumber("id", d.Id);
                w.WriteString("sha256", d.Sha256.ToLowerInvariant()); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteStartArray("records"); rows(w); w.WriteEndArray(); w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    internal static string Hash(string canonical) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
}
