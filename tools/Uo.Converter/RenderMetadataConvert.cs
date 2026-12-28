using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderMetadataConvert
{
    public static RenderMetadata DefaultItems()
    {
        var records = new List<RenderItemRecord>();
        foreach (var e in MountTable.Entries)
            records.Add(new(e.Item, new(ItemVisualFields.MountBody | ItemVisualFields.RiderOffsetY,
                e.Item is 0x3E9B or 0x3E9D or 0x3E9C ? MountBodyMode.Explicit : MountBodyMode.TileAnimId, e.Body, e.OffsetY)));
        foreach (ushort graphic in new ushort[] { 0x0EEA, 0x0EED, 0x0EF0 })
            records.Add(new(graphic, new ItemVisualFacts(ItemVisualFields.AmountVariants, 0, 0, 0)
            { AmountVariants = new([new(2, (ushort)(graphic + 1)), new(6, (ushort)(graphic + 2))]) }));
        return new(records);
    }

    public static RenderMetadataTable PrepareItems(string? directory) => directory == null
        ? RenderMetadataJson.Parse(RenderMetadataJson.Export(DefaultItems()))
        : RenderMetadataJson.Parse(ReadInput(Path.Combine(directory, "items.json")), DefaultItems());

    private static string ReadInput(string path)
    {
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render items: JSON length cap");
        return File.ReadAllText(path);
    }

    public static void ExportDefaults(string directory)
    {
        ReplacingFile.WriteAllText(Path.Combine(directory, "items.json"), RenderMetadataJson.Export(DefaultItems()));
        RenderPoseConvert.ExportTemplates(directory);
    }

    public static RenderMetadataDescriptor Describe(RenderMetadataTable table, ReadOnlySpan<byte> bytes) => new()
    {
        Path = RenderMetadataFile.ItemsFileName, Schema = table.Schema, Policy = RenderMetadataFile.PolicyVersion,
        SourceSetSha256 = table.SourceSetSha256, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
        Dependencies = table.Dependencies.ToArray().ToList(),
    };

    public static void WriteItems(string pack, RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        RenderMetadataFile.ReadItems(table, resolve); // admission and dependency checks precede every output write
        ReplacingFile.WriteAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName), RenderMetadataFile.Encode(table));
    }

    /// <summary>Install-free partial stage. It replaces only items and the manifest, preserving every unrelated file.</summary>
    public static void BuildItems(string pack, RenderMetadataTable table, Func<RenderDependencyKind, uint, string?>? resolve = null)
    {
        RenderMetadataFile.ReadItems(table, resolve);
        string manifestPath = Path.Combine(pack, "manifest.json");
        var manifest = File.Exists(manifestPath) ? ManifestFileIo.Read(manifestPath) : new Manifest();
        ValidateManifest(manifest);
        byte[] bytes = RenderMetadataFile.Encode(table);
        UpdateManifest(pack, manifest, Describe(table, bytes), bytes.Length);
        PublishedPacks.EnsureOutputDir(pack);
        PackOutputFiles.DeleteSignature(pack);
        ReplacingFile.WriteAllBytes(Path.Combine(pack, RenderMetadataFile.ItemsFileName), bytes);
        ManifestFileIo.Write(manifestPath, manifest);
    }

    private static void UpdateManifest(string pack, Manifest manifest, RenderMetadataDescriptor items, long itemsBytes)
    {
        manifest.RenderMetadata ??= [];
        manifest.RenderMetadata.RemoveAll(d => d.Path == RenderMetadataFile.ItemsFileName);
        manifest.RenderMetadata.Add(items);
        manifest.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        var files = Directory.Exists(pack) ? Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories) : [];
        manifest.Files = files.Where(p => !PackOutputFiles.IsNoPartOfAPack(Path.GetRelativePath(pack, p).Replace('\\', '/')) &&
                Path.GetRelativePath(pack, p).Replace('\\', '/') != RenderMetadataFile.ItemsFileName)
            .Select(p =>
            {
                using var stream = File.OpenRead(p);
                return new ManifestFile { Path = Path.GetRelativePath(pack, p).Replace('\\', '/'), Size = stream.Length,
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(stream)) };
            }).ToList();
        manifest.Files.Add(new ManifestFile { Path = items.Path, Size = itemsBytes, Sha256 = items.Sha256 });
        manifest.Files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
    }

    public static void ValidateManifest(Manifest manifest, bool validateBodies = true)
    {
        if (manifest == null || manifest.Version != PackConst.Version || manifest.Files == null || manifest.FilesNotGiven)
            throw new InvalidDataException("manifest: unsupported version, or no list of files");
        if (manifest.Facets == null || manifest.Facets.Contains(null!))
            throw new InvalidDataException("manifest: no list of facets, or an empty entry in it");
        try { if (validateBodies) BodyChoices.FromRecord(manifest.Bodies); }
        catch (BodyChoicesException e) { throw new InvalidDataException(e.Message, e); }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in manifest.Files)
        {
            if (f == null || !RelativePath(f.Path) || !paths.Add(f.Path) || f.Size < 0)
                throw new InvalidDataException("manifest: malformed or double file entry");
            RenderMetadataFile.ValidateHash(f.Sha256);
            f.Sha256 = f.Sha256.ToLowerInvariant();
        }
        paths.Clear();
        foreach (var d in manifest.RenderMetadata ?? [])
        {
            if (d == null || !RelativePath(d.Path) || !d.Path.StartsWith("render/", StringComparison.Ordinal) ||
                !d.Path.EndsWith(".bin", StringComparison.Ordinal) || !paths.Add(d.Path) || d.Schema == 0 ||
                d.Policy != RenderMetadataFile.PolicyVersion || d.Dependencies == null)
                throw new InvalidDataException("render items: malformed metadata descriptor");
            RenderMetadataFile.ValidateHash(d.Sha256);
            d.Sha256 = d.Sha256.ToLowerInvariant();
            var normalized = new RenderMetadataTable(RenderMetadataFamily.Items, 1, 8, d.SourceSetSha256, [], d.Dependencies.ToArray());
            d.SourceSetSha256 = normalized.SourceSetSha256;
            d.Dependencies = normalized.Dependencies.ToArray().ToList();
        }
    }

    private static bool RelativePath(string path) => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) &&
        !path.Contains('\\') && !path.Contains(':') && path.Split('/').All(part => part.Length != 0 && part is not "." and not "..");

    public static void VerifyItems(string pack, RenderMetadataTable? expected = null, Func<RenderDependencyKind, uint, string?>? resolve = null,
        bool verifyManifestFiles = true)
    {
        string path = Path.Combine(pack, RenderMetadataFile.ItemsFileName);
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        ValidateManifest(manifest);
        if (verifyManifestFiles)
            foreach (var file in manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)))
            {
                using var stream = File.OpenRead(Path.Combine(pack, file.Path));
                if (stream.Length != file.Size || Convert.ToHexStringLower(SHA256.HashData(stream)) != file.Sha256)
                    throw new InvalidDataException($"render items: manifest file size/hash mismatch {file.Path}");
            }
        var descriptors = (manifest.RenderMetadata ?? []).Where(d => d.Path == RenderMetadataFile.ItemsFileName).ToArray();
        var inventory = manifest.Files.Where(f => f.Path == RenderMetadataFile.ItemsFileName).ToArray();
        if (!File.Exists(path))
        {
            if (descriptors.Length != 0 || inventory.Length != 0 || expected != null) throw new InvalidDataException("render items: declared/expected file is missing");
            return;
        }
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render items: length cap");
        byte[] bytes = File.ReadAllBytes(path);
        var table = RenderMetadataFile.DecodeItems(bytes);
        RenderMetadataFile.ReadItems(table, resolve);
        if (descriptors.Length != 1) throw new InvalidDataException("render items: missing/duplicate manifest descriptor");
        var descriptor = descriptors[0];
        if (inventory.Length != 1 || inventory[0].Size != bytes.Length || inventory[0].Sha256 != descriptor.Sha256)
            throw new InvalidDataException("render items: manifest file inventory mismatch");
        if (descriptor.Schema != table.Schema || descriptor.Policy != RenderMetadataFile.PolicyVersion ||
            descriptor.SourceSetSha256 != table.SourceSetSha256 || descriptor.Sha256 != Convert.ToHexStringLower(SHA256.HashData(bytes)) ||
            !descriptor.Dependencies.SequenceEqual(table.Dependencies.ToArray()))
            throw new InvalidDataException("render items: manifest descriptor mismatch");
        if (expected != null && !bytes.AsSpan().SequenceEqual(RenderMetadataFile.Encode(expected)))
            throw new InvalidDataException("render items: input JSON differs from compiled table");
    }
}
