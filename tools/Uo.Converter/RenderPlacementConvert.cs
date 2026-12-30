using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>Install-free group/placement stage over canonical converted map blocks. Preflights the dependency set before writes.</summary>
public static class RenderPlacementConvert
{
    public static void Run(string pack, string? input, bool groupsStage, bool placementsStage, bool convert)
    {
        if (convert && input == null) throw new InvalidDataException("render groups/placements: --render-metadata is required");
        string manifestPath = Path.Combine(pack, "manifest.json");
        var manifest = File.Exists(manifestPath) ? ManifestFileIo.Read(manifestPath) : new Manifest();
        RenderMetadataConvert.ValidateManifest(manifest);
        VerifyInventory(pack, manifest);
        VerifyDescriptors(pack, manifest);
        var replacement = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        RenderGroupCatalog groups;
        if (input != null && groupsStage)
        {
            groups = RenderGroupJson.Parse(ReadJson(Path.Combine(input, "groups.json")));
            replacement.Add(RenderGroupFile.FileName, RenderMetadataFile.Encode(RenderGroupFile.Table(groups)));
        }
        else groups = ReadGroups(pack);
        RenderEnclosureConvert.ValidateGroups(pack,manifest,groups);

        var source = new MapSource(pack, manifest);
        if (input != null && placementsStage)
        {
            string directory = Path.Combine(input, "placements");
            if (!Directory.Exists(directory)) throw new InvalidDataException("render placements: missing placements input directory");
            foreach (string file in Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal))
            {
                var set = RenderPlacementJson.Parse(ReadJson(file), groups, source.Read);
                source.ValidateFacet(set.Facet);
                if (Path.GetFileName(file) != $"{set.Facet}.json") throw new InvalidDataException("render placements: facet filename mismatch");
                replacement.Add(RenderPlacementFile.FileName(set.Facet), RenderMetadataFile.Encode(RenderPlacementFile.Table(set)));
            }
        }

        // Includes preserved facets: a groups-only update cannot strand existing member bindings.
        var paths = ExistingPlacementPaths(pack).Concat(replacement.Keys.Where(p => p != RenderGroupFile.FileName)).Distinct().Order(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            byte[] bytes = replacement.TryGetValue(path, out var changed) ? changed : ReadBytes(Path.Combine(pack, path));
            var table = RenderMetadataFile.Decode(bytes, RenderMetadataFamily.Placements, 1, 32);
            var set = RenderPlacementFile.Read(table, groups);
            source.ValidateFacet(set.Facet);
            if (path != RenderPlacementFile.FileName(set.Facet)) throw new InvalidDataException("render placements: facet filename mismatch");
            foreach (var r in set.Records)
                if (!RenderPlacementSource.Contains(source.Read(r.Key.Block), r.Key)) throw new InvalidDataException("render placements: missing canonical target");
            if (!set.ValidateSource(k => RenderPlacementSource.Hash(source.Read(k)))) throw new InvalidDataException("render placements: source mismatch");
        }

        if (!convert)
        {
            VerifyInventory(pack, manifest);
            foreach (var pair in replacement)
                if (!ReadBytes(Path.Combine(pack, pair.Key)).AsSpan().SequenceEqual(pair.Value))
                    throw new InvalidDataException($"render groups/placements: input differs from {pair.Key}");
            VerifyDescriptors(pack, manifest);
            return;
        }

        // Existing inventory is checked before refreshing it, so corruption is never blessed by a partial build.
        VerifyInventory(pack, manifest);
        manifest.RenderMetadata ??= [];
        foreach (var pair in replacement)
        {
            bool isGroups = pair.Key == RenderGroupFile.FileName;
            var table = RenderMetadataFile.Decode(pair.Value, isGroups ? RenderMetadataFamily.Groups : RenderMetadataFamily.Placements, 1, isGroups ? 12U : 32U);
            manifest.RenderMetadata.RemoveAll(d => d.Path == pair.Key);
            manifest.RenderMetadata.Add(new RenderMetadataDescriptor
            {
                Path = pair.Key, Schema = 1, Policy = RenderMetadataFile.PolicyVersion,
                SourceSetSha256 = table.SourceSetSha256, Sha256 = Hash(pair.Value), Dependencies = table.Dependencies.ToArray().ToList()
            });
        }
        var inventory = Directory.Exists(pack) ? Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories) : [];
        manifest.Files = inventory.Where(p => !PackOutputFiles.IsNoPartOfAPack(Path.GetRelativePath(pack, p).Replace('\\', '/')))
            .Select(p => (Path: Path.GetRelativePath(pack, p).Replace('\\', '/'), Full: p)).Where(p => !replacement.ContainsKey(p.Path))
            .Select(p => { using var f = File.OpenRead(p.Full); return new ManifestFile { Path = p.Path, Size = f.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(f)) }; }).ToList();
        foreach (var pair in replacement) manifest.Files.Add(new ManifestFile { Path = pair.Key, Size = pair.Value.Length, Sha256 = Hash(pair.Value) });
        manifest.Files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        manifest.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        PublishedPacks.EnsureOutputDir(pack);
        PackOutputFiles.DeleteSignature(pack);
        foreach (var pair in replacement) ReplacingFile.WriteAllBytes(Path.Combine(pack, pair.Key), pair.Value);
        ManifestFileIo.Write(manifestPath, manifest);
    }

    public static void Verify(string pack)
    {
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        RenderMetadataConvert.ValidateManifest(manifest);
        if (!File.Exists(Path.Combine(pack, RenderGroupFile.FileName)) && !ExistingPlacementPaths(pack).Any() &&
            !(manifest.RenderMetadata ?? []).Any(d => IsFamilyPath(d.Path)) && !manifest.Files.Any(f => IsFamilyPath(f.Path))) return;
        Run(pack, null, true, true, false);
    }

    public static void ExportDefaults(string directory)
    {
        ReplacingFile.WriteAllText(Path.Combine(directory, "groups.json"), RenderGroupJson.Export(RenderGroupCatalog.Empty));
        Directory.CreateDirectory(Path.Combine(directory, "placements"));
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string ReadJson(string path)
    {
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render groups/placements: JSON cap");
        return File.ReadAllText(path);
    }
    private static byte[] ReadBytes(string path)
    {
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render groups/placements: file cap");
        return File.ReadAllBytes(path);
    }
    private static RenderGroupCatalog ReadGroups(string pack) => RenderGroupFile.Read(RenderMetadataFile.Decode(
        ReadBytes(Path.Combine(pack, RenderGroupFile.FileName)), RenderMetadataFamily.Groups, 1, 12));

    private static IEnumerable<string> ExistingPlacementPaths(string pack)
    {
        string dir = Path.Combine(pack, "render");
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "placements_*.bin").Select(p => "render/" + Path.GetFileName(p)).ToArray() : [];
    }
    private static void VerifyInventory(string pack, Manifest manifest)
    {
        foreach (var file in manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)))
        {
            using var f = File.OpenRead(Path.Combine(pack, file.Path));
            if (f.Length != file.Size || Convert.ToHexStringLower(SHA256.HashData(f)) != file.Sha256)
                throw new InvalidDataException($"render groups/placements: manifest integrity {file.Path}");
        }
    }
    private static void VerifyDescriptors(string pack, Manifest manifest)
    {
        var paths = ExistingPlacementPaths(pack).Concat(File.Exists(Path.Combine(pack, RenderGroupFile.FileName)) ? [RenderGroupFile.FileName] : Array.Empty<string>())
            .Concat((manifest.RenderMetadata ?? []).Where(d => IsFamilyPath(d.Path)).Select(d => d.Path))
            .Concat(manifest.Files.Where(f => IsFamilyPath(f.Path)).Select(f => f.Path)).Distinct(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (!File.Exists(Path.Combine(pack, path))) throw new InvalidDataException("render groups: missing dependency");
            byte[] bytes = ReadBytes(Path.Combine(pack, path));
            bool groups = path == RenderGroupFile.FileName;
            var table = RenderMetadataFile.Decode(bytes, groups ? RenderMetadataFamily.Groups : RenderMetadataFamily.Placements, 1, groups ? 12U : 32U);
            var d = manifest.RenderMetadata?.SingleOrDefault(d => d.Path == path);
            var f = manifest.Files.SingleOrDefault(f => f.Path == path);
            if (d == null || f == null || d.Schema != table.Schema || d.Sha256 != Hash(bytes) || f.Sha256 != d.Sha256 ||
                d.SourceSetSha256 != table.SourceSetSha256 || !d.Dependencies.SequenceEqual(table.Dependencies.ToArray()))
                throw new InvalidDataException("render groups/placements: manifest descriptor mismatch");
        }
        foreach (var d in manifest.RenderMetadata ?? [])
            if ((d.Path == RenderGroupFile.FileName || d.Path.StartsWith("render/placements_", StringComparison.Ordinal)) && !File.Exists(Path.Combine(pack, d.Path)))
                throw new InvalidDataException("render groups/placements: missing declared table");
    }

    private static bool IsFamilyPath(string path) => path == RenderGroupFile.FileName || path.StartsWith("render/placements_", StringComparison.Ordinal);

    internal sealed class MapSource(string pack, Manifest manifest)
    {
        private (ushort Facet, ushort X, ushort Y)? _key;
        private RegionHeader _header;
        private BlockData[] _blocks = [];
        private FacetRegions? _regions;
        internal FacetInfo ValidateFacet(ushort index)
        {
            // Unlike MapLoader's legacy facet-1 display alias, authored identity always names a real converted facet.
            var facet = (manifest.Facets ?? throw new InvalidDataException("render placements: missing facet inventory")).SingleOrDefault(f => f.Index == index);
            if (facet == null || facet.RegionBlocks != PackConst.RegionBlocks || facet.BlocksX <= 0 || facet.BlocksY <= 0 ||
                facet.Width != facet.BlocksX * 8L || facet.Height != facet.BlocksY * 8L)
                throw new InvalidDataException("render placements: undeclared/invalid facet");
            return facet;
        }

        internal BlockData Read(RenderMapBlockKey key)
        {
            var facet = ValidateFacet(key.Facet);
            if (key.X >= facet.BlocksX || key.Y >= facet.BlocksY)
                throw new InvalidDataException("render placements: undeclared/out-of-bounds facet block");
            var region = (key.Facet, (ushort)(key.X / PackConst.RegionBlocks), (ushort)(key.Y / PackConst.RegionBlocks));
            if (_key != region)
            {
                // composed: an overlay facet's inherited blocks are its base's (FacetOverlay), so block hashes see the facet as drawn
                _regions ??= new FacetRegions(pack, manifest.Facets);
                if (!File.Exists(_regions.SourcePath(key.Facet, region.Item2, region.Item3))) throw new InvalidDataException("render placements: missing map region");
                (_header, _blocks) = _regions.Read(key.Facet, region.Item2, region.Item3); _key = region;
                if (_header.Facet != key.Facet || _header.Rx != region.Item2 || _header.Ry != region.Item3) throw new InvalidDataException("render placements: region identity");
            }
            int x = key.X % PackConst.RegionBlocks, y = key.Y % PackConst.RegionBlocks;
            if (x >= _header.BlocksW || y >= _header.BlocksH) throw new InvalidDataException("render placements: block outside region");
            return _blocks[y * _header.BlocksW + x];
        }
    }
}
