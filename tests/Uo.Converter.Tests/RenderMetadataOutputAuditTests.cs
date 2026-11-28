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
            Assert.Equal(77, counts["items"]); Assert.Equal(1198, counts["statics"]); Assert.Equal(498, counts["seasons"]);
            foreach (string path in Directory.GetFiles(pack, "*", SearchOption.AllDirectories))
            {
                Assert.False(Path.GetRelativePath(pack, path).StartsWith("render/") && path.EndsWith(".json"));
                string text = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path));
                Assert.DoesNotContain(root, text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("C:\\", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("C:/", text, StringComparison.OrdinalIgnoreCase);
            }
            File.WriteAllText(Path.Combine(root, "audit.json"), JsonSerializer.Serialize(new { counts, derivedDuplicates = 0,
                unknownRows = 0, localPaths = 0, scope = "default compatibility metadata; optional authored families empty" }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally { if (evidence == null && Directory.Exists(root)) Directory.Delete(root, true); }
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
            Assert.All(row.EnumerateObject(), p => Assert.Contains(p.Name, new[] { "graphic", "kind", "season", "replacement" }));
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
