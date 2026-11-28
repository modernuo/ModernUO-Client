// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Uo.Pack;

namespace ClassicUO.Assets;

/// <summary>Independent, atomic session admission of the static and season families.</summary>
internal static class RenderStaticAdmission
{
    internal static RenderMetadata Load(string root, Manifest manifest, RenderMetadata items,
        out bool hasStatics, out bool hasSeasons, out string reason)
    {
        string staticReason = null, seasonReason = null;
        var s = Read(root, manifest, RenderStaticFile.FileName, RenderMetadataFamily.Statics,
            RenderStaticFile.Stride, RenderStaticTable.Empty, t => RenderStaticFile.Read(t), out hasStatics, out staticReason);
        var seasons = Read(root, manifest, RenderSeasonFile.FileName, RenderMetadataFamily.Seasons,
            RenderSeasonFile.Stride, RenderSeasonTable.Empty, t => RenderSeasonFile.Read(t), out hasSeasons, out seasonReason);
        reason = staticReason == null ? seasonReason : seasonReason == null ? staticReason : staticReason + "; " + seasonReason;
        if (!hasStatics && !hasSeasons) return items;
        return new RenderMetadata(items.Items.ToArray(), s.Rows.ToArray(), seasons.Rows.ToArray());
    }

    private static T Read<T>(string root, Manifest manifest, string path, RenderMetadataFamily family,
        uint stride, T empty, Func<RenderMetadataTable, T> admit, out bool present, out string reason)
    {
        present = false;
        reason = null;
        try
        {
            var descriptors = manifest.RenderMetadata?.Where(d => d != null && Same(d.Path, path)).ToArray() ?? [];
            if (descriptors.Length == 0) return empty;
            if (descriptors.Length != 1) throw new InvalidDataException("duplicate capability");
            var descriptor = descriptors[0];
            if ((descriptor.Schema != 1 && !(family == RenderMetadataFamily.Statics && descriptor.Schema == 2)) ||
                descriptor.Policy != RenderMetadataFile.PolicyVersion)
                throw new InvalidDataException("unsupported schema/policy");
            var files = manifest.Files?.Where(f => f != null && Same(f.Path, path)).ToArray() ?? [];
            if (files.Length != 1) throw new InvalidDataException("missing/duplicate inventory");
            using var stream = File.OpenRead(Path.Combine(root, path));
            if (stream.Length > RenderMetadataFile.MaxBytes || stream.Length != files[0].Size)
                throw new InvalidDataException("length mismatch/cap");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!Same(hash, descriptor.Sha256) || !Same(hash, files[0].Sha256))
                throw new InvalidDataException("hash mismatch");
            var table = family == RenderMetadataFamily.Statics ? RenderStaticFile.Decode(bytes) :
                RenderMetadataFile.Decode(bytes, family, 1, stride);
            if (table.Schema != descriptor.Schema) throw new InvalidDataException("schema descriptor mismatch");
            if (!Same(table.SourceSetSha256, descriptor.SourceSetSha256))
                throw new InvalidDataException("source-set mismatch");
            if (descriptor.Dependencies == null || descriptor.Dependencies.Count != table.Dependencies.Length)
                throw new InvalidDataException("dependency descriptor mismatch");
            for (int i = 0; i < table.Dependencies.Length; i++)
            {
                var actual = table.Dependencies[i];
                var declared = descriptor.Dependencies[i];
                if (actual.Kind != declared.Kind || actual.Id != declared.Id || !Same(actual.Sha256, declared.Sha256))
                    throw new InvalidDataException("dependency descriptor mismatch");
            }
            T result = admit(table); // Unknown content binders fail closed in the family reader.
            present = true;
            return result;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            reason = path + ": " + e.Message;
            return empty;
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
