using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Uo.Pack;

namespace ClassicUO.Assets;

/// <summary>Immutable static family admission for effect points and visual chairs.</summary>
internal static class PackStaticMetadata
{
    internal static RenderStaticTable Load(string root, Manifest manifest, out string reason)
    {
        reason = null;
        try
        {
            var descriptors = manifest.RenderMetadata?.Where(d => d?.Path == RenderStaticFile.FileName).ToArray();
            if (descriptors == null || descriptors.Length == 0) return RenderStaticTable.Empty;
            if (descriptors.Length != 1) throw new InvalidDataException("duplicate static capability");
            var descriptor = descriptors[0];
            var inventory = manifest.Files?.Where(f => f?.Path == RenderStaticFile.FileName).ToArray();
            if (inventory == null || inventory.Length != 1) throw new InvalidDataException("static inventory missing or duplicate");
            if (descriptor.Schema is not (1 or 2) || descriptor.Policy != RenderMetadataFile.PolicyVersion)
                throw new InvalidDataException("unsupported static schema/policy");
            using var stream = File.OpenRead(Path.Combine(root, RenderStaticFile.FileName));
            if (stream.Length != inventory[0].Size || stream.Length > RenderMetadataFile.MaxBytes)
                throw new InvalidDataException("static length/cap");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            if (!Same(hash, descriptor.Sha256) || !Same(hash, inventory[0].Sha256)) throw new InvalidDataException("static hash mismatch");
            var table = RenderStaticFile.Decode(bytes);
            if (table.Schema != descriptor.Schema || !Same(table.SourceSetSha256, descriptor.SourceSetSha256) ||
                descriptor.Dependencies == null || descriptor.Dependencies.Count != table.Dependencies.Length)
                throw new InvalidDataException("static descriptor mismatch");
            for (int i = 0; i < table.Dependencies.Length; i++)
            {
                var a = table.Dependencies[i]; var b = descriptor.Dependencies[i];
                if (a.Kind != b.Kind || a.Id != b.Id || !Same(a.Sha256, b.Sha256)) throw new InvalidDataException("static dependency descriptor mismatch");
            }
            // There is no canonical static art-content binder yet: dependencies fail closed.
            return RenderStaticFile.Read(table);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            reason = e.Message;
            return RenderStaticTable.Empty;
        }
    }
}
