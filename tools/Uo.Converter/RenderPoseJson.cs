using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Strict reviewed semantic input. No inferred baseline anatomy is emitted or compiled.</summary>
public static class RenderPoseJson
{
    private static readonly string[] FieldNames = ["ground", "riderSeat", "launchMain", "launchOff", "contact", "light", "shadowOrigin", "sliceProfile", "footprintProfile", "landmarkProfile", "invisible", "visualBodyKind", "ghostTarget", "actionProfile", "shadowCaster"];
    public const string EmptyPoses = "{\"renderMetadata\":1,\"kind\":\"poses\",\"records\":[]}\n";
    public const string EmptyProfiles = "{\"renderMetadata\":1,\"kind\":\"profiles\",\"profiles\":[]}\n";

    public static (string Poses, string Profiles) ExportVisualDefaults(IRenderPoseSource source)
    {
        var poses = RenderPoseVisualDefaults.Create(source);
        RenderPoseFile.ValidateContent(poses, source);
        return (ExportPoses(poses, source), ExportProfiles(poses.Profiles));
    }

    public static ushort[] ReferencedBodies(string json)
    {
        using var d = Document(json);
        var root = Obj(d.RootElement, "renderMetadata", "kind", "records"); Header(root, "poses");
        var bodies = Array(Need(root, "records"), RenderMetadataFile.MaxRows).Select(r => (ushort)Integer(Need(Obj(r,
            "body", "action", "direction", "pose", "frames", "mirrorDirection", "status", "sourceSha256", "anchors", "sliceProfile", "footprintProfile", "landmarkProfile", "invisible", "visualBodyKind", "ghostTarget", "actionProfile", "shadowCaster", "clear"), "body"), 0, 65534)).Distinct().Order().ToArray();
        return bodies.Concat(Array(Need(root, "records"), RenderMetadataFile.MaxRows).Where(r => r.TryGetProperty("ghostTarget", out _))
            .Select(r => (ushort)Integer(r.GetProperty("ghostTarget"), 0, 65534))).Distinct().Order().ToArray();
    }

    public static RenderPoseBundle Compile(string posesJson, string profilesJson, IRenderPoseSource source)
    {
        try
        {
            var profiles = ParseProfiles(profilesJson);
            var names = profiles.Entries.ToArray().ToDictionary(p => p.Name, p => p.Id, StringComparer.Ordinal);
            var records = new List<RenderPoseRecord>();
            using var d = Document(posesJson);
            var root = Obj(d.RootElement, "renderMetadata", "kind", "records"); Header(root, "poses");
            foreach (var element in Array(Need(root, "records"), RenderMetadataFile.MaxRows))
            {
                var r = Obj(element, "body", "action", "direction", "pose", "frames", "mirrorDirection", "status", "sourceSha256", "anchors", "sliceProfile", "footprintProfile", "landmarkProfile", "invisible", "visualBodyKind", "ghostTarget", "actionProfile", "shadowCaster", "clear");
                Reviewed(r);
                ushort body = (ushort)Integer(Need(r, "body"), 0, 65534);
                string hash = Text(Need(r, "sourceSha256")); RenderMetadataFile.ValidateHash(hash);
                if (!string.Equals(hash, source.BodyHash(body), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("render poses: stale/missing resolved body content");
                ushort? action = r.TryGetValue("action", out var a) ? (ushort)Integer(a, 0, 65535) : null;
                byte? direction = r.TryGetValue("direction", out var dir) ? (byte)Integer(dir, 0, 7) : null;
                byte? mirror = r.TryGetValue("mirrorDirection", out var mir) ? (byte)Integer(mir, 0, 7) : null;
                PoseKind pose = Text(Need(r, "pose")) switch { "live" => PoseKind.Live, "corpse" => PoseKind.Corpse, "seated" => PoseKind.Seated, _ => throw new InvalidDataException("render poses: pose enum") };
                ushort? first = null; uint end = 0;
                if (r.TryGetValue("frames", out var frames))
                {
                    var interval = Array(frames, 2); if (interval.Length != 2) throw new InvalidDataException("render poses: frames is [first,end)");
                    first = (ushort)Integer(interval[0], 0, 65535); end = (uint)Integer(interval[1], 1, 65536);
                }
                PoseVisualFacts facts = default;
                if (r.TryGetValue("anchors", out var anchors))
                    foreach (var (name, value) in Obj(anchors, FieldNames[..7]))
                    {
                        var field = Field(name); facts = facts.Set(field, Point(value)) with { Fields = facts.Fields | field };
                    }
                for (int i = 7; i < 10; i++)
                    if (r.TryGetValue(FieldNames[i], out var profile))
                    {
                        if (!names.TryGetValue(Text(profile), out uint id)) throw new InvalidDataException("render poses: unresolved profile name");
                        var field = (PoseVisualFields)(1U << i); facts = facts.Set(field, profile: id) with { Fields = facts.Fields | field };
                    }
                if (r.TryGetValue("invisible", out var invisible))
                {
                    if (invisible.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("render poses: boolean required");
                    facts = facts with { Fields = facts.Fields | PoseVisualFields.Invisible, Invisible = invisible.GetBoolean() };
                }
                if (r.TryGetValue("visualBodyKind", out var kind)) facts = facts with { Fields = facts.Fields | PoseVisualFields.VisualBodyKind,
                    VisualBodyKind = Text(kind) switch { "other" => VisualBodyKind.Other, "human" => VisualBodyKind.Human, "gargoyle" => VisualBodyKind.Gargoyle, _ => throw new InvalidDataException("render poses: body kind") } };
                if (r.TryGetValue("shadowCaster", out var caster)) facts = facts with { Fields = facts.Fields | PoseVisualFields.ShadowCaster,
                    ShadowCaster = Text(caster) switch { "default" => StaticShadowCaster.Default, "never" => StaticShadowCaster.Never, "classicSilhouette" => StaticShadowCaster.ClassicSilhouette, _ => throw new InvalidDataException("render poses: shadow caster") } };
                if (r.TryGetValue("ghostTarget", out var ghost)) facts = facts with { Fields = facts.Fields | PoseVisualFields.GhostTarget, GhostTarget = (ushort)Integer(ghost, 0, 65534) };
                if (r.TryGetValue("actionProfile", out var actionProfile))
                {
                    if (!names.TryGetValue(Text(actionProfile), out uint id)) throw new InvalidDataException("render poses: unresolved action profile");
                    facts = facts with { Fields = facts.Fields | PoseVisualFields.ActionProfile, ActionProfile = id };
                }
                if (r.TryGetValue("clear", out var clear))
                    foreach (var c in Array(clear, 15))
                    {
                        var field = Field(Text(c));
                        if (((facts.Fields | facts.Clear) & field) != 0) throw new InvalidDataException("render poses: duplicate/conflicting clear");
                        facts = facts with { Clear = facts.Clear | field };
                    }
                // No-op rows are authoring noise and cannot become a derived baseline table.
                if ((facts.Fields | facts.Clear) == 0) throw new InvalidDataException("render poses: empty semantic patch");
                records.Add(new(body, pose, action, direction, first, end, mirror, facts));
            }
            var poses = new RenderPoses(records, profiles);
            RenderPoseFile.ValidateContent(poses, source);
            string profileText = ExportProfiles(profiles);
            var pt = RenderPoseFile.ProfilesTable(profiles, Hash(profileText));
            var deps = RenderPoseFile.ReferencedBodies(records).Distinct().Order().Select(b => new RenderMetadataDependency(RenderDependencyKind.BodyContent, b, source.BodyHash(b)!))
                .Append(new(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(pt))).ToArray();
            var poseTable = RenderPoseFile.PosesTable(poses, Hash(ExportPoses(poses, source)), deps);
            var bundle = new RenderPoseBundle(poseTable, pt);
            RenderPoseFile.Read(bundle.Poses, bundle.Profiles, source);
            return bundle;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new InvalidDataException($"render poses/profiles: invalid JSON/value: {e.Message}", e); }
    }

    private static RenderProfiles ParseProfiles(string json)
    {
        using var d = Document(json);
        var root = Obj(d.RootElement, "renderMetadata", "kind", "profiles"); Header(root, "profiles");
        var named = new SortedDictionary<string, Dictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var p in Array(Need(root, "profiles"), RenderMetadataFile.MaxRows))
        {
            var r = Obj(p, "name", "status", "slices", "footprint", "landmarks", "weaponClass", "enclosure"); Reviewed(r);
            if (!named.TryAdd(Text(Need(r, "name")), r)) throw new InvalidDataException("render profiles: duplicate name");
        }
        var profiles = new List<RenderProfile>();
        foreach (var (name, r) in named)
        {
            var slices = new List<RenderSlice>();
            if (r.TryGetValue("slices", out var list))
                foreach (var s in Array(list, 512))
                {
                    var a = Array(s, 6); if (a.Length != 6) throw new InvalidDataException("render profiles: slice requires 6 integers");
                    var n = a.Select(e => (int)Integer(e, -1_048_576, 1_048_576)).ToArray();
                    slices.Add(new(n[0], n[1], n[2], n[3], n[4], n[5]));
                }
            var footprint = r.TryGetValue("footprint", out var f) ? Array(f, 32).Select(Point).ToArray() : [];
            var landmarks = r.TryGetValue("landmarks", out var l) ? Array(l, 32).Select(Point).ToArray() : [];
            WeaponActionClass? weaponClass = r.TryGetValue("weaponClass", out var wc) ? Text(wc) switch
            { "none" => WeaponActionClass.None, "idleTwoHanded" => WeaponActionClass.IdleTwoHanded, "walkTwoHanded" => WeaponActionClass.WalkTwoHanded, "twoHanded" => WeaponActionClass.TwoHanded, _ => throw new InvalidDataException("render profiles: weapon class") } : null;
            if (r.TryGetValue("enclosure", out var enclosure))
            {
                if (slices.Count != 0 || footprint.Length != 0 || landmarks.Length != 0 || weaponClass != null)
                    throw new InvalidDataException("render enclosure: profile kinds cannot mix");
                var e = Obj(enclosure, "template", "contentSocket", "frontSocket", "rearSocket", "content", "front", "rear");
                RenderEnclosureRegion Region(string key)
                {
                    var a = Array(Need(e, key), 6);
                    if (a.Length != 6) throw new InvalidDataException("render enclosure: six region integers required");
                    var n = a.Select(x => (int)Integer(x, -1_048_576, 1_048_576)).ToArray();
                    return new(n[0], n[1], n[2], n[3], n[4], n[5]);
                }
                profiles.Add(RenderProfile.CreateEnclosure((uint)profiles.Count + 1, new RenderEnclosureProfile((uint)Integer(Need(e, "template"), 1, uint.MaxValue),
                    (uint)Integer(Need(e, "contentSocket"), 0, uint.MaxValue), (uint)Integer(Need(e, "frontSocket"), 0, uint.MaxValue),
                    (uint)Integer(Need(e, "rearSocket"), 0, uint.MaxValue), Region("content"), Region("front"), Region("rear")), name));
            }
            else profiles.Add(new((uint)profiles.Count + 1, slices.ToArray(), footprint, landmarks, name, weaponClass));
        }
        return new(profiles);
    }

    public static (string Poses, string Profiles) Export(RenderPoseBundle bundle, IRenderPoseSource source)
    {
        var poses = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, source);
        return (ExportPoses(poses, source), ExportProfiles(poses.Profiles));
    }

    private static string ExportProfiles(RenderProfiles profiles) => Json(w =>
    {
        w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "profiles"); w.WriteStartArray("profiles");
        foreach (var p in profiles.Entries)
        {
            w.WriteStartObject(); w.WriteString("name", p.Name); w.WriteString("status", "reviewed");
            if (p.WeaponClass is { } wc) w.WriteString("weaponClass", wc switch { WeaponActionClass.None => "none", WeaponActionClass.IdleTwoHanded => "idleTwoHanded", WeaponActionClass.WalkTwoHanded => "walkTwoHanded", _ => "twoHanded" });
            if (p.Enclosure is { } enclosure)
            {
                w.WriteStartObject("enclosure");
                w.WriteNumber("template", enclosure.Template); w.WriteNumber("contentSocket", enclosure.ContentSocket);
                w.WriteNumber("frontSocket", enclosure.FrontSocket); w.WriteNumber("rearSocket", enclosure.RearSocket);
                void Region(string key, RenderEnclosureRegion r)
                {
                    w.WriteStartArray(key);
                    foreach (int n in new[] { r.Left, r.Top, r.Right, r.Bottom, r.MinZ, r.MaxZ }) w.WriteNumberValue(n);
                    w.WriteEndArray();
                }
                Region("content", enclosure.Content); Region("front", enclosure.Front); Region("rear", enclosure.Rear);
                w.WriteEndObject();
            }
            w.WriteStartArray("slices");
            foreach (var s in p.Slices) { w.WriteStartArray(); foreach (int n in new[] { s.Left, s.Top, s.Right, s.Bottom, s.DepthOffset100, s.HeightZ }) w.WriteNumberValue(n); w.WriteEndArray(); }
            w.WriteEndArray(); w.WriteStartArray("footprint"); foreach (var point in p.Footprint) WritePoint(w, point); w.WriteEndArray();
            w.WriteStartArray("landmarks"); foreach (var point in p.Landmarks) WritePoint(w, point); w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject();
    });

    private static string ExportPoses(RenderPoses poses, IRenderPoseSource source) => Json(w =>
    {
        w.WriteStartObject(); w.WriteNumber("renderMetadata", 1); w.WriteString("kind", "poses"); w.WriteStartArray("records");
        foreach (var r in poses.Records)
        {
            w.WriteStartObject(); w.WriteNumber("body", r.Body); w.WriteString("pose", r.Pose.ToString().ToLowerInvariant());
            if (r.Action.HasValue) w.WriteNumber("action", r.Action.Value);
            if (r.Direction.HasValue) w.WriteNumber("direction", r.Direction.Value);
            if (r.FirstFrame.HasValue) { w.WriteStartArray("frames"); w.WriteNumberValue(r.FirstFrame.Value); w.WriteNumberValue(r.EndFrame); w.WriteEndArray(); }
            if (r.MirrorDirection.HasValue) w.WriteNumber("mirrorDirection", r.MirrorDirection.Value);
            w.WriteString("status", "reviewed"); w.WriteString("sourceSha256", source.BodyHash(r.Body)?.ToLowerInvariant());
            var f = r.Facts;
            w.WriteStartObject("anchors");
            for (int i = 0; i < 7; i++) if (((uint)f.Fields & (1U << i)) != 0) { w.WritePropertyName(FieldNames[i]); WritePoint(w, f.Anchor((PoseVisualFields)(1U << i))); }
            w.WriteEndObject();
            for (int i = 7; i < 10; i++) if (((uint)f.Fields & (1U << i)) != 0) w.WriteString(FieldNames[i], poses.Profiles.Find(f.Profile((PoseVisualFields)(1U << i)))!.Name);
            if ((f.Fields & PoseVisualFields.Invisible) != 0) w.WriteBoolean("invisible", f.Invisible);
            if ((f.Fields & PoseVisualFields.VisualBodyKind) != 0) w.WriteString("visualBodyKind", f.VisualBodyKind.ToString().ToLowerInvariant());
            if ((f.Fields & PoseVisualFields.ShadowCaster) != 0) w.WriteString("shadowCaster", f.ShadowCaster switch { StaticShadowCaster.Default => "default", StaticShadowCaster.Never => "never", _ => "classicSilhouette" });
            if ((f.Fields & PoseVisualFields.GhostTarget) != 0) w.WriteNumber("ghostTarget", f.GhostTarget);
            if ((f.Fields & PoseVisualFields.ActionProfile) != 0) w.WriteString("actionProfile", poses.Profiles.Find(f.ActionProfile)!.Name);
            w.WriteStartArray("clear"); for (int i = 0; i < 15; i++) if (((uint)f.Clear & (1U << i)) != 0) w.WriteStringValue(FieldNames[i]); w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject();
    });

    internal static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" })) write(w);
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }
    private static void WritePoint(Utf8JsonWriter w, RenderPoint p) { w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteEndArray(); }
    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static PoseVisualFields Field(string name)
    {
        int i = System.Array.IndexOf(FieldNames, name); if (i < 0) throw new InvalidDataException("render poses: unknown field");
        return (PoseVisualFields)(1U << i);
    }
    private static RenderPoint Point(JsonElement e)
    {
        var a = Array(e, 2); if (a.Length != 2) throw new InvalidDataException("render poses: point requires 2 integers");
        return new((int)Integer(a[0], -1_048_576, 1_048_576), (int)Integer(a[1], -1_048_576, 1_048_576));
    }
    private static JsonDocument Document(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render poses: JSON length cap");
        return JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 });
    }
    private static Dictionary<string, JsonElement> Obj(JsonElement e, params string[] allowed)
    {
        if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException("render poses: object required");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject()) if (!allowed.Contains(p.Name) || !result.TryAdd(p.Name, p.Value)) throw new InvalidDataException($"render poses: unknown/duplicate key {p.Name}");
        return result;
    }
    private static JsonElement Need(Dictionary<string, JsonElement> r, string key) => r.TryGetValue(key, out var v) ? v : throw new InvalidDataException($"render poses: missing {key}");
    private static void Header(Dictionary<string, JsonElement> r, string kind)
    { if (Integer(Need(r, "renderMetadata"), 1, 1) != 1 || Text(Need(r, "kind")) != kind) throw new InvalidDataException("render poses: schema/kind"); }
    private static void Reviewed(Dictionary<string, JsonElement> r)
    { if (Text(Need(r, "status")) != "reviewed") throw new InvalidDataException("render poses: only reviewed independent semantic facts compile"); }
    private static string Text(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw new InvalidDataException("render poses: string required");
    private static JsonElement[] Array(JsonElement e, int cap)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() > cap) throw new InvalidDataException("render poses: array/count cap");
        return e.EnumerateArray().ToArray();
    }
    private static long Integer(JsonElement e, long min, long max)
    {
        long n;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out n)) { }
        else if (e.ValueKind == JsonValueKind.String && e.GetString() is { } text && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)) { }
        else throw new InvalidDataException("render poses: integer required");
        if (n < min || n > max) throw new InvalidDataException("render poses: integer range"); return n;
    }
}
