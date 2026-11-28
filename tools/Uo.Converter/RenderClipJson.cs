using System.Text.Json;
using Uo.Pack;
using static Uo.Converter.RenderSemanticJson;

namespace Uo.Converter;

public static class RenderClipJson
{
    private static readonly string[] Names = ["profile", "faces", "origin", "cover"];
    private static ClipVisualFields Field(string name) => Enum.Parse<ClipVisualFields>(char.ToUpperInvariant(name[0]) + name[1..]);
    private static JsonElement[] Tuple(JsonElement e, int count)
    {
        var a = Array(e, count);
        return a.Length == count ? a : throw new InvalidDataException("render clips: tuple size");
    }
    private static RenderPoint Point(JsonElement e)
    {
        var a = Tuple(e, 2);
        return new((int)Integer(a[0], -1_048_576, 1_048_576), (int)Integer(a[1], -1_048_576, 1_048_576));
    }
    public static bool ReferencesProfiles(string text)
    {
        using var doc = Document(text);
        var (_, records, _) = Root(doc, "clips");
        return records.Any(r => r.ValueKind == JsonValueKind.Object && r.TryGetProperty("profile", out _));
    }
    public static RenderMetadataTable Parse(string text, RenderMetadataTable? profiles = null)
    {
        using var doc = Document(text);
        var (_, records, declared) = Root(doc, "clips");
        var values = profiles == null ? RenderProfiles.Empty : RenderPoseFile.ReadProfiles(profiles);
        var rows = new List<RenderClipRecord>();
        var seenKeys = new HashSet<(ushort, RenderContext)>();
        foreach (var e in records)
        {
            var r = Object(e, ["graphic", "context", "clear", ..Names]);
            ushort graphic = (ushort)Integer(Required(r, "graphic"), 0, 65535);
            var context = r.TryGetValue("context", out var c) ? EnumValue<RenderContext>(c) : RenderContext.World;
            if (!seenKeys.Add((graphic, context))) throw new InvalidDataException("render clips: duplicate key");
            var facts = new ClipVisualFacts();
            if (r.TryGetValue("clear", out var clear))
            {
                var seen = new HashSet<string>();
                foreach (var n in Array(clear, Names.Length))
                {
                    string name = String(n);
                    if (!Names.Contains(name) || !seen.Add(name) || r.ContainsKey(name)) throw new InvalidDataException("render clips: unknown/overlapping clear");
                    facts = facts with { ClearFields = facts.ClearFields | Field(name) };
                }
            }
            foreach (string name in Names)
            {
                if (!r.TryGetValue(name, out var value)) continue;
                facts = facts with { Fields = facts.Fields | Field(name) };
                switch (name)
                {
                    case "profile":
                        uint id = value.ValueKind == JsonValueKind.String
                            ? values.Entries.ToArray().SingleOrDefault(p => p.Name == String(value))?.Id
                                ?? throw new InvalidDataException("render clips: unknown profile name")
                            : (uint)Integer(value, 1, uint.MaxValue);
                        facts = facts with { Profile = id }; break;
                    case "origin": facts = facts with { Origin = Point(value) }; break;
                    case "cover": var p = Point(value); facts = facts with { Cover = new(p.X, p.Y) }; break;
                    case "faces":
                        var faces = new List<RenderWallFace>();
                        foreach (var face in Array(value, 32))
                        {
                            var pair = Tuple(face, 2); faces.Add(new(Point(pair[0]), Point(pair[1])));
                        }
                        facts = facts with { Faces = new(faces.ToArray()) }; break;
                }
            }
            if ((facts.Fields | facts.ClearFields) != 0) rows.Add(new(graphic, context, facts));
        }
        var clips = new RenderClips(rows, values);
        var result = RenderClipFile.Table(clips, Hash(Export(clips)), profiles);
        if (declared.Length != 0 && !result.Dependencies.SequenceEqual(declared)) throw new InvalidDataException("render clips: declared binding mismatch");
        // Include the canonical profile dependency in the semantic digest, as for other families.
        return RenderClipFile.Table(clips, Hash(Export(clips, result.Dependencies)), profiles);
    }

    public static string Export(RenderClips clips, ReadOnlySpan<RenderMetadataDependency> dependencies = default) =>
        RenderSemanticJson.Export("clips", dependencies, w =>
        {
            void Point(RenderPoint p) { w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteEndArray(); }
            foreach (var row in clips.Records)
            {
                w.WriteStartObject(); w.WriteString("graphic", $"0x{row.Graphic:X4}"); w.WriteString("context", Name(row.Context));
                var f = row.Facts;
                if (f.Has(ClipVisualFields.Profile)) w.WriteString("profile", clips.Profiles.Find(f.Profile)!.Name);
                if (f.Has(ClipVisualFields.Faces))
                {
                    w.WriteStartArray("faces");
                    foreach (var face in f.Faces!.Segments) { w.WriteStartArray(); Point(face.Start); Point(face.End); w.WriteEndArray(); }
                    w.WriteEndArray();
                }
                if (f.Has(ClipVisualFields.Origin)) { w.WritePropertyName("origin"); Point(f.Origin); }
                if (f.Has(ClipVisualFields.Cover)) { w.WritePropertyName("cover"); Point(new(f.Cover.MinZ, f.Cover.MaxZ)); }
                w.WriteStartArray("clear");
                foreach (string name in Names) if ((f.ClearFields & Field(name)) != 0) w.WriteStringValue(name);
                w.WriteEndArray(); w.WriteEndObject();
            }
        });
}
