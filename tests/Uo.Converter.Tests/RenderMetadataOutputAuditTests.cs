using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderMetadataOutputAuditTests
{
    [Fact]
    public void Default_compatibility_output_matches_independently_decoded_semantic_json()
    {
        string evidence = Environment.GetEnvironmentVariable("VMETA_T14_AUDIT");
        string root = Path.Combine(evidence ?? Path.GetTempPath(), "metadata-output-" + Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "semantic"), pack = Path.Combine(root, "pack"), install = Path.Combine(root, "install");
        try
        {
            Directory.CreateDirectory(install);
            foreach (string stem in new[] { "art", "texmaps", "multi", "light" })
                File.WriteAllBytes(Path.Combine(install, stem + ".mul"), [0]);
            foreach (string name in new[] { "artidx.mul", "texidx.mul", "multi.idx", "lightidx.mul" })
                File.WriteAllBytes(Path.Combine(install, name), Enumerable.Repeat((byte)255, 12).ToArray());
            File.WriteAllBytes(Path.Combine(install, "hues.mul"), new byte[708]);
            File.WriteAllBytes(Path.Combine(install, "radarcol.mul"), new byte[65536 * 2]);
            File.WriteAllBytes(Path.Combine(install, "tiledata.mul"), new byte[512 * (4 + 32 * 30) + 4 + 32 * 41]);
            RenderPoseTestPack.Write(pack, 0);
            var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            manifest.Facets = [new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }];
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            Cli("--export-render-metadata", input);
            // These stages use default compatibility sources, never the exported JSON as an input.
            string conversion = Cli("--uo", install, "--client-version", "7.0.9.0", "--only",
                "tiledata,hues,data,layers,lightclass,render-items,render-statics,render-seasons", "--out", pack);
            File.WriteAllText(Path.Combine(root, "conversion.txt"), conversion);
            Assert.Contains("render-items: 77 semantic rows", conversion);
            Cli("--only", "render-poses,render-profiles", "--out", pack);
            Cli("--only", "render-groups,render-placements", "--out", pack, "--render-metadata", input);
            File.WriteAllText(Path.Combine(input, "placements/0.json"), """{"renderMetadata":1,"kind":"placements","facet":0,"records":[]}""");
            File.WriteAllText(Path.Combine(input, "placement-patches/0.json"), """{"renderMetadata":1,"kind":"placementPatches","facet":0,"records":[]}""");
            Cli("--only", "render-placements", "--out", pack, "--render-metadata", input);
            Cli("--only", "render-placement-patches", "--out", pack, "--render-metadata", input);
            Cli("--only", "render-clips", "--out", pack);
            foreach (string stages in new[] { "render-items,render-statics,render-seasons", "render-poses,render-profiles", "render-groups,render-placements", "render-placement-patches", "render-clips" })
                Cli("--only", stages, "--out", pack, "--verify-only", "--render-metadata", input);

            manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            Assert.Equal(9, manifest.RenderMetadata.Count);
            var counts = new Dictionary<string, int>();
            foreach (var descriptor in manifest.RenderMetadata)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(pack, descriptor.Path));
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                Assert.Equal(descriptor.Sha256, hash);
                var inventory = Assert.Single(manifest.Files.Where(f => f.Path == descriptor.Path));
                Assert.Equal(hash, inventory.Sha256); Assert.Equal(bytes.Length, inventory.Size);
                var decoded = new IndependentTable(bytes);
                Assert.Equal(descriptor.Schema, decoded.Schema);
                Assert.Equal(descriptor.SourceSetSha256, Convert.ToHexStringLower(bytes.AsSpan(64, 32)));
                Assert.Equal(descriptor.Dependencies.Count, decoded.Dependencies);
                string name = descriptor.Path.Split('/')[1].Replace(".bin", "");
                var families = new Dictionary<string, (int Id, int Schema, int Stride)>
                {
                    ["items"] = (1, 2, 28), ["poses"] = (2, 1, 96), ["statics"] = (3, 1, 52),
                    ["profiles"] = (4, 1, 16), ["groups"] = (5, 1, 12), ["seasons"] = (6, 1, 12),
                    ["placements_0"] = (7, 1, 32), ["clips"] = (8, 1, 48), ["placement_patches_0"] = (9, 1, 68)
                };
                Assert.True(families.TryGetValue(name, out var contract), "unknown shipped metadata family: " + name);
                Assert.Equal(contract, (U16(bytes, 18), decoded.Schema, decoded.Stride));
                counts[name] = decoded.Count;
                if (name is "items" or "statics" or "seasons")
                {
                    string canonical = File.ReadAllText(Path.Combine(input, name + ".json")).Replace("\r\n", "\n");
                    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical))), descriptor.SourceSetSha256);
                }
                if (name == "items") AuditItems(decoded, Json(input, name));
                else if (name == "statics") AuditStatics(decoded, Json(input, name));
                else if (name == "seasons") AuditSeasons(decoded, Json(input, name));
                else
                {
                    Assert.Equal(0, decoded.Count);
                    Assert.Equal(name == "poses" ? 1 : 0, decoded.Dependencies);
                    if (name == "poses")
                    {
                        Assert.Equal(3, U16(bytes, 96)); Assert.Equal(0, U16(bytes, 98)); Assert.Equal(0, U32(bytes, 100));
                        Assert.Equal(SHA256.HashData(File.ReadAllBytes(Path.Combine(pack, "render/profiles.bin"))), bytes[104..136]);
                    }
                    if (name == "placements_0")
                    {
                        Assert.Equal(36, decoded.Arrays.Length);
                        Assert.Equal(new byte[] { 0, 0, 1, 0 }, decoded.Arrays[..4]);
                        // Empty catalog's canonical semantic payload is empty, independent of its framing.
                        Assert.Equal(SHA256.HashData([]), decoded.Arrays[4..]);
                    }
                    else if (name == "placement_patches_0") Assert.Equal(new byte[] { 0, 0, 1, 0 }, decoded.Arrays);
                    else Assert.Empty(decoded.Arrays);
                }
            }
            Assert.Equal(77, counts["items"]); Assert.Equal(1198, counts["statics"]); Assert.Equal(495, counts["seasons"]);
            AuditPortableStrings(pack, root);
            File.WriteAllText(Path.Combine(root, "audit.json"), JsonSerializer.Serialize(new { counts, derivedDuplicates = 0,
                unknownRows = 0, localPaths = 0, scope = "default compatibility metadata; optional authored families empty" }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally { if (evidence == null && Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Fresh_conversion_with_explicit_authoring_inputs_contains_no_local_identifiers()
    {
        string evidence = Environment.GetEnvironmentVariable("VMETA_T14_AUDIT");
        string root = Path.Combine(Path.GetTempPath(), "distinctive-vmeta-private-authoring-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(root, "install"), pack = Path.Combine(root, "pack"), input = Path.Combine(root, "semantic");
        try
        {
            Directory.CreateDirectory(install);
            foreach (string stem in new[] { "art", "texmaps", "multi", "light", "gumpart" })
                File.WriteAllBytes(Path.Combine(install, stem + ".mul"), [0]);
            foreach (string name in new[] { "artidx.mul", "texidx.mul", "multi.idx", "lightidx.mul", "gumpidx.mul" })
                File.WriteAllBytes(Path.Combine(install, name), Enumerable.Repeat((byte)255, 12).ToArray());
            File.WriteAllBytes(Path.Combine(install, "hues.mul"), new byte[708]);
            File.WriteAllBytes(Path.Combine(install, "radarcol.mul"), new byte[65536 * 2]);
            File.WriteAllBytes(Path.Combine(install, "tiledata.mul"), new byte[512 * (4 + 32 * 30) + 4 + 32 * 41]);
            File.WriteAllBytes(Path.Combine(install, "Cliloc.enu"), [2, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 3, 0, 111, 110, 101]);
            // Reviewer's body-9 repro: ten walk/stand directions share one one-pixel MUL frame.
            byte[] frame = new byte[537];
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), 0x7FFF);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(512), 1);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(516), 8);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(524), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(526), 1);
            new byte[] { 1, 0xF0, 0x3F, 0, 1, 0xFF, 0x7F, 0xFF, 0x7F }.CopyTo(frame, 528);
            File.WriteAllBytes(Path.Combine(install, "anim.mul"), frame);
            byte[] index = Enumerable.Repeat((byte)255, 1320 * 12).ToArray();
            for (int i = 990; i < 1000; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(index.AsSpan(i * 12), 0);
                BinaryPrimitives.WriteInt32LittleEndian(index.AsSpan(i * 12 + 4), frame.Length);
            }
            File.WriteAllBytes(Path.Combine(install, "anim.idx"), index);
            string bodies = Path.Combine(root, "bodies.json"), layers = Path.Combine(root, "layers.json"),
                lights = Path.Combine(root, "lights.json"), gump = Path.Combine(root, "gump.def"), cliloc = Path.Combine(root, "Clilocs.txt");
            File.WriteAllText(bodies, """{"preset":"aos"}""");
            File.WriteAllText(gump, "# explicit authoring input\n");
            File.WriteAllText(cliloc, "3100001 Portable text\n");
            Cli("--export-layer-rules", layers);
            Cli("--export-light-classes", lights);
            Cli("--export-render-metadata", input);
            string[] args = ["--uo", install, "--client-version", "7.0.9.0", "--out", pack, "--debug", Path.Combine(root, "debug"),
                "--only", "anims,gumps,cliloc,tiledata,hues,data,layers,lightclass,render-items,render-statics,render-seasons",
                "--bodies", "9", "--body-choices", bodies, "--layer-rules", layers, "--light-classes", lights,
                "--render-metadata", input, "--gump-def", gump, "--cliloc-overrides", cliloc];
            Cli(args);
            AuditPortableStrings(pack, root);
            var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            Assert.Equal("sha256", manifest.Bodies.Source);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(bodies))), manifest.Bodies.Sha256);
            // Verification/rebind uses the recorded choices, even after the authoring file disappears.
            File.Delete(bodies);
            Cli("--uo", install, "--client-version", "7.0.9.0", "--out", pack, "--only", "anims", "--bodies", "9", "--verify-only");
            var source = RenderPoseContent.FromPack(pack, [9]);
            File.WriteAllText(Path.Combine(input, "poses.json"), $$$"""
                {"renderMetadata":1,"kind":"poses","records":[{"body":9,"pose":"live","status":"reviewed",
                "sourceSha256":"{{{source.BodyHash(9)}}}","anchors":{"contact":[0,0]}}]}
                """);
            Cli("--only", "render-poses,render-profiles", "--out", pack, "--render-metadata", input);
            Cli("--only", "render-poses,render-profiles", "--out", pack, "--render-metadata", input, "--verify-only");
            manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
            Assert.Contains(manifest.RenderMetadata.Single(d => d.Path == RenderPoseFile.PosesPath).Dependencies,
                d => d.Kind == RenderDependencyKind.BodyContent && d.Id == 9 && d.Sha256 == source.BodyHash(9));
            manifest.Facets = [new() { Index = 0, Width = 8, Height = 8, BlocksX = 1, BlocksY = 1, RegionBlocks = 64 }];
            ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
            File.WriteAllText(Path.Combine(input, "placements/0.json"), """{"renderMetadata":1,"kind":"placements","facet":0,"records":[]}""");
            File.WriteAllText(Path.Combine(input, "placement-patches/0.json"), """{"renderMetadata":1,"kind":"placementPatches","facet":0,"records":[]}""");
            foreach (string stages in new[] { "render-groups,render-placements", "render-placement-patches", "render-clips" })
            {
                Cli("--only", stages, "--out", pack, "--render-metadata", input);
                Cli("--only", stages, "--out", pack, "--render-metadata", input, "--verify-only");
            }
            Assert.Equal(9, ManifestFileIo.Read(Path.Combine(pack, "manifest.json")).RenderMetadata.Count);
            AuditPortableStrings(pack, root);
        }
        finally { if (evidence == null && Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void AuditPortableStrings(string pack, string root)
    {
        foreach (string path in Directory.GetFiles(pack, "*", SearchOption.AllDirectories))
        {
            byte[] bytes = File.ReadAllBytes(path);
            string relative = Path.GetRelativePath(pack, path).Replace('\\', '/');
            Assert.False(relative.StartsWith("render/", StringComparison.OrdinalIgnoreCase) &&
                relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase), "authored render JSON in pack: " + relative);
            Check(relative);
            ScanBytes(bytes);
            uint magic = bytes.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : 0;
            if (magic is StoreConst.MagicGumps or TextConst.MagicCliloc or TextConst.MagicFontsAscii or TextConst.MagicFontsUnicode)
            {
                using var store = RecordStore.Open(path, magic);
                foreach (var record in store.Records)
                {
                    byte[] payload = new byte[record.RawBytes];
                    store.Read(record, payload);
                    ScanBytes(payload);
                }
            }
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = JsonDocument.Parse(bytes);
                Visit(doc.RootElement);
            }
            void Visit(JsonElement value)
            {
                if (value.ValueKind == JsonValueKind.String) Check(value.GetString());
                else if (value.ValueKind == JsonValueKind.Array) foreach (var child in value.EnumerateArray()) Visit(child);
                else if (value.ValueKind == JsonValueKind.Object) foreach (var property in value.EnumerateObject())
                    { Check(property.Name); Visit(property.Value); }
            }
            void ScanBytes(byte[] data)
            {
                Check(System.Text.Encoding.UTF8.GetString(data));
                Check(System.Text.Encoding.Unicode.GetString(data));
                Check(System.Text.Encoding.BigEndianUnicode.GetString(data));
            }
            void Check(string value)
            {
                Assert.DoesNotContain(Path.GetFileName(root), value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(Environment.UserName, value, StringComparison.OrdinalIgnoreCase);
                Assert.False(Path.IsPathRooted(value), "rooted path in " + relative);
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(value,
                    @"(?<![A-Za-z0-9_])[A-Za-z]:|\\\\|(?<!:)//|(?<![A-Za-z0-9_./\\-])[/\\][A-Za-z0-9_.-]+(?:[/\\]|$)"),
                    "local path in " + Path.GetRelativePath(pack, path));
            }
        }
    }

    [Theory]
    [InlineData("drive", "binary")]
    [InlineData("unc", "binary")]
    [InlineData("absolute", "binary")]
    [InlineData("drive", "json")]
    [InlineData("unc", "json")]
    [InlineData("absolute", "json")]
    [InlineData("directory", "json")]
    [InlineData("user", "json")]
    [InlineData("drive", "utf16")]
    [InlineData("drive", "zstd")]
    [InlineData("uncForward", "binary")]
    [InlineData("uncForward", "json")]
    [InlineData("absoluteNumeric", "binary")]
    [InlineData("absoluteNumeric", "json")]
    [InlineData("derived", "renderJson")]
    public void Output_scanner_rejects_local_identifiers_and_authored_render_json(string kind, string format)
    {
        string root = Path.Combine(Path.GetTempPath(), "distinctive-audit-control-" + Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "pack");
        try
        {
            Directory.CreateDirectory(pack);
            string value = kind switch
            {
                "drive" => @"Z:\private\authoring.json",
                "unc" => @"\\private-server\share\authoring.json",
                "uncForward" => "//private-server/share/authoring.json",
                "absolute" => "/private/authoring.json",
                "absoluteNumeric" => "/1234/authoring.json",
                "derived" => "portable",
                "directory" => Path.GetFileName(root),
                "user" => Environment.UserName,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            if (format == "renderJson")
            {
                Directory.CreateDirectory(Path.Combine(pack, "render"));
                File.WriteAllText(Path.Combine(pack, "render", "authored.json"), "{}");
            }
            else if (format == "zstd")
            {
                byte[] raw = System.Text.Encoding.UTF8.GetBytes(value);
                var writer = new RecordStoreWriter(1);
                int record = writer.Add(RecordStoreWriter.Encode(raw, StoreConst.CodecZstd), (uint)raw.Length, StoreConst.CodecZstd, 0, 0);
                writer.Slots[0].Record = (uint)record + 1;
                writer.Write(Path.Combine(pack, "arbitrary.bin"), TextConst.MagicCliloc, 0);
            }
            else if (format == "json") File.WriteAllText(Path.Combine(pack, "manifest.json"),
                JsonSerializer.Serialize(new { nested = new[] { new { value } } }));
            else
            {
                byte[] encoded = (format == "utf16" ? System.Text.Encoding.Unicode : System.Text.Encoding.UTF8).GetBytes(value);
                File.WriteAllBytes(Path.Combine(pack, "arbitrary.bin"), [0, 0, .. encoded, 0, 0]);
            }
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AuditPortableStrings(pack, root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Recording_old_body_choices_replaces_authoring_paths_with_hash_provenance()
    {
        var choices = BodyChoices.Parse("""{"preset":"lbr","forceOldAnimations":true}""");
        choices.Source = Path.Combine(Path.GetTempPath(), "private-authoring", "bodies.json");
        choices.Sha256 = new string('a', 64);
        var record = BodyChoices.FromRecord(choices.ToRecord()).ToRecord();
        Assert.Equal("sha256", record.Source);
        Assert.Equal(choices.Sha256, record.Sha256);
        Assert.Equal("lbr", record.Preset);
        Assert.True(record.ForceOldAnimations);
    }

    private static JsonElement[] Json(string input, string family)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(input, family + ".json")));
        return doc.RootElement.GetProperty("records").EnumerateArray().Select(e => e.Clone()).ToArray();
    }

    private static int Id(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetInt32() : Convert.ToInt32(e.GetString()[2..], 16);
    private static int EnumId(JsonElement e, params string[] names) => Array.IndexOf(names, e.GetString());

    private static void AuditItems(IndependentTable t, JsonElement[] json)
    {
        Assert.Equal(2, t.Schema); Assert.Equal(28, t.Stride); Assert.Equal(json.Length, t.Count);
        int array = 0;
        for (int i = 0; i < json.Length; i++)
        {
            var row = json[i]; byte[] b = t.Row(i); int fields = 0;
            Assert.Equal(Id(row.GetProperty("graphic")), U16(b, 0));
            if (row.TryGetProperty("mount", out var mount))
            {
                fields |= 1; Assert.Equal(EnumId(mount.GetProperty("mode"), "none", "explicit", "tileAnimId"), b[4]);
                Assert.Equal(Id(mount.GetProperty("body")), U16(b, 6));
            }
            else { Assert.Equal(0, b[4]); Assert.Equal(0, U16(b, 6)); }
            if (row.TryGetProperty("riderOffsetY", out var offset)) { fields |= 2; Assert.Equal(offset.GetInt32(), (sbyte)b[5]); }
            else Assert.Equal(0, b[5]);
            Assert.Equal(array, U32(b, 12));
            if (row.TryGetProperty("amountVariants", out var variants))
            {
                fields |= 4; Assert.Equal(variants.GetArrayLength(), U32(b, 16));
                foreach (var v in variants.EnumerateArray())
                {
                    Assert.Equal(Id(v.GetProperty("minimum")), U16(t.Arrays, array * 4));
                    Assert.Equal(Id(v.GetProperty("graphic")), U16(t.Arrays, array * 4 + 2)); array++;
                }
            }
            else Assert.Equal(0, U32(b, 16));
            Assert.Equal(fields, U16(b, 2));
            Assert.All(b[8..12].Concat(b[20..]), v => Assert.Equal(0, v));
            Assert.All(row.EnumerateObject(), p => Assert.Contains(p.Name, new[] { "graphic", "mount", "riderOffsetY", "amountVariants" }));
        }
        Assert.Equal(array * 4, t.Arrays.Length);
    }

    private static void AuditStatics(IndependentTable t, JsonElement[] json)
    {
        Assert.Equal(1, t.Schema); Assert.Equal(52, t.Stride); Assert.Equal(json.Length, t.Count); Assert.Empty(t.Arrays);
        for (int i = 0; i < json.Length; i++)
        {
            var row = json[i]; byte[] b = t.Row(i); var expected = new byte[52];
            BinaryPrimitives.WriteUInt16LittleEndian(expected, (ushort)Id(row.GetProperty("graphic")));
            expected[2] = row.TryGetProperty("context", out var c) && c.GetString() == "effect" ? (byte)1 : (byte)0;
            uint fields = 0;
            foreach (var p in row.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "graphic": case "context": break;
                    case "field": fields |= 4; expected[14] = (byte)EnumId(p.Value, "none", "fire", "paralyze", "energy", "poison", "stone"); break;
                    case "chair":
                        fields |= 8; var a = p.Value.EnumerateArray().ToArray();
                        for (int j = 0; j < 6; j++) expected[32 + j] = unchecked((byte)a[j].GetInt32());
                        expected[38] = a[6].GetBoolean() ? (byte)1 : (byte)0; break;
                    case "lightEnabled": fields |= 16; expected[17] = p.Value.GetBoolean() ? (byte)1 : (byte)0; break;
                    case "lightShape": fields |= 32; expected[18] = (byte)p.Value.GetInt32(); break;
                    case "lightColor": fields |= 64;
                        BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(20), (ushort)Id(p.Value.GetProperty("value")));
                        expected[22] = p.Value.GetProperty("isHue").GetBoolean() ? (byte)1 : (byte)0; break;
                    default: Assert.Fail("unreviewed/derived default static field: " + p.Name); break;
                }
            }
            BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(4), fields);
            Assert.Equal(expected, b);
        }
    }

    private static void AuditSeasons(IndependentTable t, JsonElement[] json)
    {
        // this pack is made without art, so no alternate season art is in it: the rows that say nothing else are left out
        json = json.Where(r => r.TryGetProperty("replacement", out _)).ToArray();
        Assert.Equal(1, t.Schema); Assert.Equal(12, t.Stride); Assert.Equal(json.Length, t.Count); Assert.Empty(t.Arrays);
        for (int i = 0; i < json.Length; i++)
        {
            var row = json[i]; byte[] b = t.Row(i);
            Assert.Equal(Id(row.GetProperty("graphic")), U16(b, 0));
            Assert.Equal(EnumId(row.GetProperty("kind"), "land", "static"), b[2]);
            Assert.Equal(row.GetProperty("season").GetInt32(), b[3]);
            Assert.Equal(1, b[4]); Assert.Equal(0, b[5]);
            Assert.Equal(Id(row.GetProperty("replacement")), U16(b, 6));
            Assert.Equal(0, U32(b, 8));
            Assert.All(row.EnumerateObject(), p => Assert.Contains(p.Name, new[] { "graphic", "kind", "season", "replacement", "alternateReplacement", "alternateVisible" }));
        }
    }

    private static int U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));
    private static int U32(byte[] b, int at) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)));
    private sealed class IndependentTable
    {
        internal int Schema, Stride, Count, Dependencies;
        internal byte[] Arrays;
        private readonly byte[] _rows;
        internal IndependentTable(byte[] b)
        {
            Assert.Equal(0x54444D52, U32(b, 0)); Assert.Equal(1, U32(b, 4));
            Assert.Equal(0, U32(b, 8)); Assert.Equal(0, U32(b, 12));
            Schema = U16(b, 16); Stride = U32(b, 20); Count = U32(b, 24); Dependencies = U32(b, 36);
            Assert.Equal(96, U32(b, 40)); Assert.Equal(40, U32(b, 44));
            Assert.Equal(96 + Dependencies * 40, U32(b, 28)); Assert.Equal(Count * Stride, U32(b, 32));
            int arrays = U32(b, 48); Assert.Equal(U32(b, 28) + Count * Stride, arrays);
            Assert.Equal(b.Length, arrays + U32(b, 52)); Assert.Equal(1, U32(b, 56)); Assert.Equal(0, U32(b, 60));
            _rows = b[U32(b, 28)..arrays]; Arrays = b[arrays..];
        }
        internal byte[] Row(int index) => _rows[(index * Stride)..((index + 1) * Stride)];
    }

    private static string Cli(params string[] args)
    {
        var result = RenderSemanticBuildTests.Cli(args);
        Assert.True(result.Code == 0, result.Output);
        return result.Output;
    }
}
