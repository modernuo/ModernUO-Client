using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

public static class RenderClipConvert
{
    public static RenderMetadataTable? ReadProfiles(string pack, Manifest manifest)
    {
        if (!(manifest.RenderMetadata ?? []).Any(d => d.Path == RenderPoseFile.ProfilesPath)) return null;
        return RenderClipCapability.Read(pack, manifest, RenderPoseFile.ProfilesPath, RenderMetadataFamily.Profiles, RenderPoseFile.ProfileStride);
    }

    public static void Build(string pack, RenderMetadataTable clips)
    {
        string path = Path.Combine(pack,"manifest.json");
        var manifest = File.Exists(path) ? ManifestFileIo.Read(path) : new Manifest();
        RenderMetadataConvert.ValidateManifest(manifest);
        RenderClipSupport.Validate(RenderClipFile.Read(clips, clips.Dependencies.IsEmpty ? null : ReadProfiles(pack, manifest)));
        VerifyFiles(pack,manifest);
        byte[] bytes = RenderMetadataFile.Encode(clips);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        manifest.Files.RemoveAll(f => f.Path == RenderClipFile.FileName);
        manifest.Files.Add(new() { Path=RenderClipFile.FileName, Size=bytes.Length, Sha256=hash });
        manifest.Files.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Path,b.Path));
        manifest.RenderMetadata ??= [];
        manifest.RenderMetadata.RemoveAll(d=>d.Path==RenderClipFile.FileName);
        manifest.RenderMetadata.Add(new() { Path=RenderClipFile.FileName, Schema=1, Policy=RenderMetadataFile.PolicyVersion,
            Sha256=hash, SourceSetSha256=clips.SourceSetSha256, Dependencies=clips.Dependencies.ToArray().ToList() });
        manifest.RenderMetadata.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Path,b.Path));
        PublishedPacks.EnsureOutputDir(pack);
        PackOutputFiles.DeleteSignature(pack);
        ReplacingFile.WriteAllBytes(Path.Combine(pack,RenderClipFile.FileName),bytes);
        ManifestFileIo.Write(path,manifest);
    }

    public static void Verify(string pack, RenderMetadataTable? expected = null, bool verifyManifestFiles = true)
    {
        var manifest = ManifestFileIo.Read(Path.Combine(pack,"manifest.json"));
        RenderMetadataConvert.ValidateManifest(manifest);
        if (verifyManifestFiles) VerifyFiles(pack,manifest);
        bool exists = File.Exists(Path.Combine(pack,RenderClipFile.FileName));
        bool declared = (manifest.RenderMetadata ?? []).Any(d=>d.Path==RenderClipFile.FileName) || manifest.Files.Any(f=>f.Path==RenderClipFile.FileName);
        if (!exists && !declared && expected == null) return;
        var clips = RenderClipCapability.Read(pack,manifest,RenderClipFile.FileName,RenderMetadataFamily.Clips,RenderClipFile.Stride);
        RenderClipSupport.Validate(RenderClipFile.Read(clips,clips.Dependencies.IsEmpty ? null : ReadProfiles(pack,manifest)));
        if (expected != null && !RenderMetadataFile.Encode(clips).AsSpan().SequenceEqual(RenderMetadataFile.Encode(expected)))
            throw new InvalidDataException("render clips: JSON differs from compiled family");
    }
    private static void VerifyFiles(string pack, Manifest manifest)
    {
        foreach (var file in manifest.Files.Where(f => !PackOutputFiles.IsNoPartOfAPack(f.Path)))
        {
            using var stream = File.OpenRead(Path.Combine(pack,file.Path));
            if (stream.Length != file.Size || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)),file.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("render clips: preserved inventory mismatch");
        }
    }
}
