using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderSemanticConvert
{
    public static string PathOf(RenderMetadataFamily family) => family switch
    {
        RenderMetadataFamily.Items => RenderMetadataFile.ItemsFileName,
        RenderMetadataFamily.Statics => RenderStaticFile.FileName,
        RenderMetadataFamily.Seasons => RenderSeasonFile.FileName,
        _ => throw new InvalidDataException("render semantics: unsupported family")
    };

    public static RenderMetadataTable Prepare(string family, string? directory)
    {
        if (family == "render-items") return RenderMetadataConvert.PrepareItems(directory);
        string name = family switch { "render-statics" => "statics", "render-seasons" => "seasons", _ => throw new InvalidDataException("render semantics: unknown stage") };
        string? path = directory == null ? null : Path.Combine(directory, name + ".json");
        string? input = null;
        if (path != null)
        {
            if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render semantics: JSON cap");
            input = File.ReadAllText(path);
        }
        return name == "statics"
            ? RenderStaticJson.Parse(input ?? RenderStaticJson.Export(RenderStaticSeed.Statics()), input == null ? null : RenderStaticSeed.Statics())
            : RenderSeasonJson.Parse(input ?? RenderSeasonJson.Export(RenderSeasonSeed.Seasons()), input == null ? null : RenderSeasonSeed.Seasons());
    }

    public static void ExportDefaults(string directory)
    {
        RenderMetadataConvert.ExportDefaults(directory);
        ReplacingFile.WriteAllText(Path.Combine(directory, "clips.json"), RenderClipJson.Export(RenderClips.Empty));
        ReplacingFile.WriteAllText(Path.Combine(directory, "statics.json"), RenderStaticJson.Export(RenderStaticSeed.Statics()));
        ReplacingFile.WriteAllText(Path.Combine(directory, "seasons.json"), RenderSeasonJson.Export(RenderSeasonSeed.Seasons()));
    }

    public static void Validate(RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        switch (table.Family)
        {
            case RenderMetadataFamily.Items: RenderMetadataFile.ReadItems(table, resolve); break;
            case RenderMetadataFamily.Statics: RenderStaticFile.Read(table, resolve); break;
            case RenderMetadataFamily.Seasons: RenderSeasonFile.Read(table, resolve); break;
            default: throw new InvalidDataException("render semantics: unsupported family");
        }
    }

    public static RenderMetadataDescriptor Describe(RenderMetadataTable table, ReadOnlySpan<byte> bytes) => new()
    {
        Path = PathOf(table.Family), Schema = table.Schema, Policy = RenderMetadataFile.PolicyVersion,
        SourceSetSha256 = table.SourceSetSha256, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
        Dependencies = table.Dependencies.ToArray().ToList()
    };

    public static void AddDescriptors(Manifest manifest, IEnumerable<RenderMetadataTable> tables)
    {
        manifest.RenderMetadata ??= [];
        foreach (var table in tables)
        {
            string path = PathOf(table.Family);
            manifest.RenderMetadata.RemoveAll(d => d.Path == path);
            manifest.RenderMetadata.Add(Describe(table, RenderMetadataFile.Encode(table)));
        }
        manifest.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
    }

    public static void Write(string pack, RenderMetadataTable table)
    {
        Validate(table);
        ReplacingFile.WriteAllBytes(Path.Combine(pack, PathOf(table.Family)), RenderMetadataFile.Encode(table));
    }

    /// <summary>Preflight every selected family and manifest before replacing any file.</summary>
    public static void Build(string pack, IReadOnlyList<RenderMetadataTable> tables, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        var outputs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            Validate(table, resolve);
            if (!outputs.TryAdd(PathOf(table.Family), RenderMetadataFile.Encode(table))) throw new InvalidDataException("render semantics: duplicate output family");
        }
        string path = Path.Combine(pack, "manifest.json");
        var manifest = File.Exists(path) ? ManifestFileIo.Read(path) : new Manifest();
        RenderMetadataConvert.ValidateManifest(manifest);
        AddDescriptors(manifest, tables);
        var files = Directory.Exists(pack) ? Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories) : [];
        manifest.Files = files.Where(p => !PackOutputFiles.IsNoPartOfAPack(System.IO.Path.GetRelativePath(pack, p).Replace('\\', '/')))
            .Select(p => (Absolute: p, Relative: System.IO.Path.GetRelativePath(pack, p).Replace('\\', '/')))
            .Where(p => !outputs.ContainsKey(p.Relative))
            .Select(p =>
            {
                using var s = File.OpenRead(p.Absolute);
                return new ManifestFile { Path = p.Relative, Size = s.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(s)) };
            }).ToList();
        foreach (var output in outputs)
            manifest.Files.Add(new() { Path = output.Key, Size = output.Value.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(output.Value)) });
        manifest.Files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        PublishedPacks.EnsureOutputDir(pack);
        PackOutputFiles.DeleteSignature(pack);
        foreach (var output in outputs) ReplacingFile.WriteAllBytes(Path.Combine(pack, output.Key), output.Value);
        ManifestFileIo.Write(path, manifest);
    }

    public static void Verify(string pack, RenderMetadataFamily family, RenderMetadataTable? expected = null,
        Func<RenderDependencyKind, uint, string?>? resolve = null, bool verifyManifestFiles = true)
    {
        if (family == RenderMetadataFamily.Items)
        {
            RenderMetadataConvert.VerifyItems(pack, expected, resolve, verifyManifestFiles);
            return;
        }
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        RenderMetadataConvert.ValidateManifest(manifest);
        if (verifyManifestFiles)
            foreach (var f in manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)))
            {
                using var s = File.OpenRead(Path.Combine(pack, f.Path));
                if (s.Length != f.Size || Convert.ToHexStringLower(SHA256.HashData(s)) != f.Sha256) throw new InvalidDataException("render semantics: inventory hash/size mismatch");
            }
        string name = PathOf(family), path = Path.Combine(pack, name);
        var descriptors = (manifest.RenderMetadata ?? []).Where(d => d.Path == name).ToArray();
        var inventory = manifest.Files.Where(f => f.Path == name).ToArray();
        if (!File.Exists(path))
        {
            if (descriptors.Length != 0 || inventory.Length != 0 || expected != null) throw new InvalidDataException("render semantics: declared/expected file missing");
            return;
        }
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render semantics: file cap");
        byte[] bytes = File.ReadAllBytes(path);
        var table = family == RenderMetadataFamily.Statics ? RenderStaticFile.Decode(bytes)
            : RenderMetadataFile.Decode(bytes, family, 1, RenderSeasonFile.Stride);
        Validate(table, resolve);
        if (descriptors.Length != 1 || inventory.Length != 1) throw new InvalidDataException("render semantics: missing descriptor/inventory");
        var d = Describe(table, bytes);
        var actual = descriptors[0];
        if (actual.Schema != d.Schema || actual.Policy != d.Policy || actual.SourceSetSha256 != d.SourceSetSha256 || actual.Sha256 != d.Sha256 ||
            !actual.Dependencies.SequenceEqual(d.Dependencies) || inventory[0].Sha256 != d.Sha256 || inventory[0].Size != bytes.Length)
            throw new InvalidDataException("render semantics: descriptor/inventory mismatch");
        if (expected != null && !bytes.AsSpan().SequenceEqual(RenderMetadataFile.Encode(expected))) throw new InvalidDataException("render semantics: input JSON differs from binary");
    }
}
