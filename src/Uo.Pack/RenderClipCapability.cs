using System.Security.Cryptography;

namespace Uo.Pack;

/// <summary>Session/converter admission of T08 files, using T01 capability and ordinary inventory proofs.</summary>
public static class RenderClipCapability
{
    public static RenderMetadataTable Read(string root, Manifest manifest, string path, RenderMetadataFamily family, uint stride)
    {
        var descriptors = (manifest.RenderMetadata ?? []).Where(d => string.Equals(d?.Path,path,StringComparison.OrdinalIgnoreCase)).ToArray();
        var inventory = (manifest.Files ?? []).Where(f => string.Equals(f?.Path,path,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (descriptors.Length != 1 || inventory.Length != 1) throw new InvalidDataException("render clips: capability/inventory missing or duplicate");
        var d = descriptors[0]; var file = inventory[0];
        if ((family == RenderMetadataFamily.Profiles ? d.Schema is not (1 or 2 or 3) : d.Schema != 1) || d.Policy != RenderMetadataFile.PolicyVersion) throw new InvalidDataException("render clips: unsupported schema/policy");
        using var stream = File.OpenRead(Path.Combine(root,path));
        if (stream.Length > RenderMetadataFile.MaxBytes || stream.Length != file.Size) throw new InvalidDataException("render clips: length mismatch/cap");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        bool Same(string? a,string? b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!Same(hash,d.Sha256) || !Same(hash,file.Sha256)) throw new InvalidDataException("render clips: hash mismatch");
        var table = family == RenderMetadataFamily.Profiles ? RenderPoseFile.DecodeProfiles(bytes) : RenderMetadataFile.Decode(bytes,family,1,stride);
        if (d.Schema != table.Schema) throw new InvalidDataException("render clips: schema descriptor mismatch");
        if (!Same(table.SourceSetSha256,d.SourceSetSha256) || d.Dependencies == null || d.Dependencies.Count != table.Dependencies.Length)
            throw new InvalidDataException("render clips: source/dependency descriptor mismatch");
        for (int i=0;i<table.Dependencies.Length;i++)
        {
            var a=table.Dependencies[i]; var b=d.Dependencies[i];
            if (a.Kind!=b.Kind || a.Id!=b.Id || !Same(a.Sha256,b.Sha256)) throw new InvalidDataException("render clips: dependency descriptor mismatch");
        }
        return table;
    }
}
