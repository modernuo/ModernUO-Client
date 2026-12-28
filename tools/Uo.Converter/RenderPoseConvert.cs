using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderPoseConvert
{
    public static string ReadJson(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        if (new FileInfo(path).Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render poses: JSON length cap");
        return File.ReadAllText(path);
    }

    public static void ExportTemplates(string directory)
    {
        ReplacingFile.WriteAllText(Path.Combine(directory, "poses.json"), RenderPoseJson.EmptyPoses);
        ReplacingFile.WriteAllText(Path.Combine(directory, "profiles.json"), RenderPoseJson.EmptyProfiles);
    }

    public static void Build(string pack, RenderPoseBundle bundle, IRenderPoseSource source)
    {
        RenderPoseFile.Read(bundle.Poses, bundle.Profiles, source);
        string manifestPath = Path.Combine(pack, "manifest.json");
        var manifest = File.Exists(manifestPath) ? ManifestFileIo.Read(manifestPath) : new Manifest();
        RenderMetadataConvert.ValidateManifest(manifest);
        VerifyInventory(pack, manifest);
        RenderEnclosureConvert.ValidateProfiles(pack,manifest,bundle.Profiles);
        string profileHash = RenderPoseFile.ProfileHash(bundle.Profiles);
        foreach (var d in manifest.RenderMetadata ?? [])
            if (d.Path != RenderPoseFile.PosesPath && d.Path != RenderPoseFile.ProfilesPath &&
                d.Dependencies.Any(dep => dep.Kind == RenderDependencyKind.Profiles && (dep.Id != 0 || dep.Sha256 != profileHash)))
                throw new InvalidDataException($"render profiles: rebuild dependent {d.Path} in the same dependency set");
        byte[] poses = RenderMetadataFile.Encode(bundle.Poses), profiles = RenderMetadataFile.Encode(bundle.Profiles);
        manifest.RenderMetadata ??= [];
        manifest.RenderMetadata.RemoveAll(d => d.Path is RenderPoseFile.PosesPath or RenderPoseFile.ProfilesPath);
        manifest.Files.RemoveAll(f => f.Path is RenderPoseFile.PosesPath or RenderPoseFile.ProfilesPath);
        Add(bundle.Poses, poses, RenderPoseFile.PosesPath); Add(bundle.Profiles, profiles, RenderPoseFile.ProfilesPath);
        manifest.RenderMetadata.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        manifest.Files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
        PublishedPacks.EnsureOutputDir(pack);
        // Stage both encoded members before replacing either. The profile hash makes an interrupted pair inadmissible.
        PackOutputFiles.DeleteSignature(pack);
        using var profileFile = ReplacingFile.Create(Path.Combine(pack, RenderPoseFile.ProfilesPath));
        using var poseFile = ReplacingFile.Create(Path.Combine(pack, RenderPoseFile.PosesPath));
        profileFile.Write(profiles); poseFile.Write(poses);
        profileFile.Commit(); poseFile.Commit(); ManifestFileIo.Write(manifestPath, manifest);

        void Add(RenderMetadataTable table, byte[] bytes, string path)
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            manifest.Files.Add(new() { Path = path, Size = bytes.Length, Sha256 = hash });
            manifest.RenderMetadata.Add(new() { Path = path, Schema = table.Schema, Policy = RenderMetadataFile.PolicyVersion,
                SourceSetSha256 = table.SourceSetSha256, Sha256 = hash, Dependencies = table.Dependencies.ToArray().ToList() });
        }
    }

    private static void VerifyInventory(string pack, Manifest manifest, bool verifyFiles = true)
    {
        foreach (var f in verifyFiles ? manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)) : [])
        {
            using var stream = File.OpenRead(Path.Combine(pack, f.Path));
            if (stream.Length != f.Size || Convert.ToHexStringLower(SHA256.HashData(stream)) != f.Sha256)
                throw new InvalidDataException($"render poses: manifest file mismatch {f.Path}");
        }
        foreach (var d in manifest.RenderMetadata ?? [])
        {
            var f = manifest.Files.SingleOrDefault(f => f.Path == d.Path);
            if (f == null || f.Sha256 != d.Sha256) throw new InvalidDataException("render poses: descriptor inventory mismatch");
        }
    }

    public static RenderPoseBundle? Verify(string pack, IRenderPoseSource? source = null, RenderPoseBundle? expected = null, bool verifyManifestFiles = true)
    {
        var manifest = ManifestFileIo.Read(Path.Combine(pack, "manifest.json"));
        RenderMetadataConvert.ValidateManifest(manifest); VerifyInventory(pack, manifest, verifyManifestFiles);
        bool posesExist = File.Exists(Path.Combine(pack, RenderPoseFile.PosesPath)), profilesExist = File.Exists(Path.Combine(pack, RenderPoseFile.ProfilesPath));
        if (!posesExist && !profilesExist)
        {
            if (expected != null || (manifest.RenderMetadata ?? []).Any(d => d.Path is RenderPoseFile.PosesPath or RenderPoseFile.ProfilesPath))
                throw new InvalidDataException("render poses: declared/expected dependency set is absent");
            return null;
        }
        var poses = Read(RenderPoseFile.PosesPath, b => RenderPoseFile.DecodePoses(b));
        var profiles = Read(RenderPoseFile.ProfilesPath, b => RenderPoseFile.DecodeProfiles(b));
        var bodyIds = poses.Dependencies.ToArray().Where(d => d.Kind == RenderDependencyKind.BodyContent).Select(d => d.Id).ToArray();
        if (bodyIds.Any(id => id >= AnimConst.NoBody)) throw new InvalidDataException("render poses: invalid body dependency id");
        source ??= RenderPoseContent.FromPack(pack, bodyIds.Select(id => (ushort)id));
        RenderPoseFile.Read(poses, profiles, source);
        RenderEnclosureConvert.ValidateProfiles(pack,manifest,profiles);
        if (expected is { } e && (!RenderMetadataFile.Encode(poses).AsSpan().SequenceEqual(RenderMetadataFile.Encode(e.Poses)) ||
            !RenderMetadataFile.Encode(profiles).AsSpan().SequenceEqual(RenderMetadataFile.Encode(e.Profiles))))
            throw new InvalidDataException("render poses: JSON differs from compiled dependency set");
        return new(poses, profiles);

        RenderMetadataTable Read(string path, Func<byte[], RenderMetadataTable> decode)
        {
            using var stream = File.OpenRead(Path.Combine(pack, path));
            if (stream.Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render poses: length cap");
            var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
            var table = decode(bytes);
            var descriptor = (manifest.RenderMetadata ?? []).SingleOrDefault(d => d.Path == path);
            if (descriptor == null || descriptor.Schema != table.Schema || descriptor.SourceSetSha256 != table.SourceSetSha256 ||
                !descriptor.Dependencies.SequenceEqual(table.Dependencies.ToArray()) || descriptor.Sha256 != Convert.ToHexStringLower(SHA256.HashData(bytes)))
                throw new InvalidDataException("render poses: descriptor mismatch");
            return table;
        }
    }
}
