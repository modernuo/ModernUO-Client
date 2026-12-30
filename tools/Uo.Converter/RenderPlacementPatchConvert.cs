using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Metadata-only stage; preflights supplied and retained facets before replacing files.</summary>
public static class RenderPlacementPatchConvert
{
    public static void Run(string pack, string? input, bool convert)
    {
        if (convert && input == null) throw new InvalidDataException("render placement patches: input required");
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        RenderMetadataConvert.ValidateManifest(manifest);
        foreach (var f in manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)))
        {
            using var stream = File.OpenRead(Path.Combine(pack, f.Path));
            if (stream.Length != f.Size || Convert.ToHexStringLower(SHA256.HashData(stream)) != f.Sha256)
                throw new InvalidDataException("render placement patches: inventory mismatch");
        }
        var source = new RenderPlacementConvert.MapSource(pack, manifest);
        var replacements = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var existing = Existing(pack, manifest).ToArray();
        // Integrity is checked even for replacements; only retained rows must still bind the old source.
        foreach (string path in existing) Read(pack, manifest, path, source, validateSource: false);
        if (input != null)
        {
            string directory = Path.Combine(input, "placement-patches");
            if (!Directory.Exists(directory)) throw new InvalidDataException("render placement patches: missing input directory");
            foreach (string file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal))
            {
                if (new FileInfo(file).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render placement patches: JSON cap");
                var set = RenderPlacementPatchJson.Parse(File.ReadAllText(file), source.Read);
                source.ValidateFacet(set.Facet);
                if (Path.GetFileName(file) != $"{set.Facet}.json") throw new InvalidDataException("render placement patches: facet filename");
                replacements.Add(RenderPlacementPatchFile.FileName(set.Facet), RenderMetadataFile.Encode(RenderPlacementPatchFile.Table(set)));
            }
        }
        foreach (string path in existing)
            if (!replacements.ContainsKey(path)) Read(pack, manifest, path, source);
        if (!convert)
        {
            foreach (var pair in replacements)
                if (!ReadBytes(Path.Combine(pack, pair.Key)).AsSpan().SequenceEqual(pair.Value))
                    throw new InvalidDataException("render placement patches: supplied input differs");
            return;
        }
        manifest.RenderMetadata ??= [];
        foreach (var pair in replacements)
        {
            var table = RenderPlacementPatchFile.Decode(pair.Value);
            manifest.RenderMetadata.RemoveAll(d => d.Path == pair.Key);
            manifest.RenderMetadata.Add(new() { Path = pair.Key, Schema = table.Schema, Policy = RenderMetadataFile.PolicyVersion,
                Sha256 = Hash(pair.Value), SourceSetSha256 = table.SourceSetSha256, Dependencies = table.Dependencies.ToArray().ToList() });
            manifest.Files.RemoveAll(f => f.Path == pair.Key);
            manifest.Files.Add(new() { Path = pair.Key, Size = pair.Value.Length, Sha256 = Hash(pair.Value) });
        }
        manifest.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        manifest.Files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        PublishedPacks.EnsureOutputDir(pack);
        PackOutputFiles.DeleteSignature(pack);
        foreach (var pair in replacements) ReplacingFile.WriteAllBytes(Path.Combine(pack, pair.Key), pair.Value);
        ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
    }

    public static void Verify(string pack)
    {
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        if (Existing(pack, manifest).Any()) Run(pack, null, false);
    }

    public static void ExportDefaults(string directory) => Directory.CreateDirectory(Path.Combine(directory, "placement-patches"));
    private static bool IsPath(string path) => path.StartsWith("render/placement_patches_", StringComparison.Ordinal);
    private static IEnumerable<string> Existing(string pack, Manifest manifest)
    {
        string directory = Path.Combine(pack, "render");
        return (Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "placement_patches_*.bin").Select(f => "render/" + Path.GetFileName(f)) : [])
            .Concat(manifest.Files.Where(f => IsPath(f.Path)).Select(f => f.Path))
            .Concat((manifest.RenderMetadata ?? []).Where(d => IsPath(d.Path)).Select(d => d.Path)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
    }

    private static void Read(string pack, Manifest manifest, string path, RenderPlacementConvert.MapSource source, bool validateSource = true)
    {
        byte[] bytes = ReadBytes(Path.Combine(pack, path));
        var table = RenderPlacementPatchFile.Decode(bytes);
        var set = RenderPlacementPatchFile.Read(table);
        source.ValidateFacet(set.Facet);
        if (path != RenderPlacementPatchFile.FileName(set.Facet)) throw new InvalidDataException("render placement patches: path facet mismatch");
        var descriptors = (manifest.RenderMetadata ?? []).Where(d => d.Path == path).ToArray();
        var files = manifest.Files.Where(f => f.Path == path).ToArray();
        if (descriptors.Length != 1 || files.Length != 1) throw new InvalidDataException("render placement patches: missing/duplicate descriptor");
        var d = descriptors[0];
        if (d.Schema != table.Schema || d.Policy != RenderMetadataFile.PolicyVersion || d.Sha256 != Hash(bytes) || files[0].Sha256 != d.Sha256 ||
            files[0].Size != bytes.Length || d.SourceSetSha256 != table.SourceSetSha256 || d.Dependencies == null || !d.Dependencies.SequenceEqual(table.Dependencies.ToArray()))
            throw new InvalidDataException("render placement patches: descriptor mismatch");
        if (!validateSource) return;
        var blocks = new Dictionary<RenderMapBlockKey, BlockData>();
        foreach (var row in set.Rows)
        {
            if (!blocks.TryGetValue(row.Key.Block, out var block))
            {
                block = source.Read(row.Key.Block); blocks.Add(row.Key.Block, block);
                if (RenderPlacementSource.Hash(block) != row.BlockSha256) throw new InvalidDataException("render placement patches: source mismatch");
            }
            if (!RenderPlacementSource.Contains(block, row.Key)) throw new InvalidDataException("render placement patches: missing target");
        }
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] ReadBytes(string path)
    {
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render placement patches: file cap");
        return File.ReadAllBytes(path);
    }
}
