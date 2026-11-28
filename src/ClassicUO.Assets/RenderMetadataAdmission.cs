// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Security.Cryptography;
using Uo.Pack;

namespace ClassicUO.Assets
{
    /// <summary>Session-only admission of optional item facts. Unknown semantic dependencies fail closed until their
    /// family supplies a canonical content validator; manifest assertions alone are never proof of current art.</summary>
    internal static class RenderMetadataAdmission
    {
        internal static RenderMetadata LoadItems(string root, Manifest manifest, out string reason)
        {
            reason = null;
            try
            {
                RenderMetadataDescriptor descriptor = null;
                if (manifest.RenderMetadata != null)
                {
                    foreach (var candidate in manifest.RenderMetadata)
                    {
                        if (candidate == null || !string.Equals(candidate.Path, RenderMetadataFile.ItemsFileName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (descriptor != null) throw new InvalidDataException("duplicate items capability");
                        descriptor = candidate;
                    }
                }
                if (descriptor == null) return RenderMetadata.Empty;
                if (descriptor.Schema is not (1 or 2) || descriptor.Policy != RenderMetadataFile.PolicyVersion)
                    throw new InvalidDataException("unsupported items schema/policy");

                ManifestFile inventory = null;
                if (manifest.Files != null)
                {
                    foreach (var file in manifest.Files)
                    {
                        if (file == null || !string.Equals(file.Path, RenderMetadataFile.ItemsFileName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (inventory != null) throw new InvalidDataException("duplicate items inventory entry");
                        inventory = file;
                    }
                }
                if (inventory == null) throw new InvalidDataException("items inventory missing");
                using var stream = File.OpenRead(Path.Combine(root, RenderMetadataFile.ItemsFileName));
                if (stream.Length > RenderMetadataFile.MaxBytes || stream.Length != inventory.Size)
                    throw new InvalidDataException("items length mismatch/cap");
                var bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (!SameHash(hash, descriptor.Sha256) || !SameHash(hash, inventory.Sha256))
                    throw new InvalidDataException("items hash mismatch");
                var table = RenderMetadataFile.DecodeItems(bytes);
                if (table.Schema != descriptor.Schema || !SameHash(table.SourceSetSha256, descriptor.SourceSetSha256))
                    throw new InvalidDataException("items source-set mismatch");
                if (descriptor.Dependencies == null || descriptor.Dependencies.Count != table.Dependencies.Length)
                    throw new InvalidDataException("items dependency descriptor mismatch");
                for (int i = 0; i < table.Dependencies.Length; i++)
                {
                    var actual = table.Dependencies[i];
                    var declared = descriptor.Dependencies[i];
                    if (actual.Kind != declared.Kind || actual.Id != declared.Id || !SameHash(actual.Sha256, declared.Sha256))
                        throw new InvalidDataException("items dependency descriptor mismatch");
                }
                return RenderMetadataFile.ReadItems(table);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                reason = e.Message;
                return RenderMetadata.Empty;
            }
        }

        private static bool SameHash(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
