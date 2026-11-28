using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Uo.Pack;

namespace ClassicUO.Assets;

/// <summary>Admits both pose files and their actual decoded art once per immutable pack session.</summary>
internal static class PackPoseMetadata
{
    internal static RenderPoses Load(string root, Manifest manifest, out string reason)
    {
        reason = null;
        try
        {
            var descriptors = manifest.RenderMetadata;
            if (descriptors == null || !descriptors.Any(d => d?.Path == RenderPoseFile.PosesPath)) return RenderPoses.Empty;
            var poses = Read(RenderPoseFile.PosesPath, RenderMetadataFamily.Poses, RenderPoseFile.PoseStride);
            var profiles = Read(RenderPoseFile.ProfilesPath, RenderMetadataFamily.Profiles, RenderPoseFile.ProfileStride);
            var bodies = poses.Dependencies.ToArray().Where(d => d.Kind == RenderDependencyKind.BodyContent)
                .Select(d => checked((ushort)d.Id)).Distinct().ToArray();
            var source = PackRenderPoseSource.FromPack(root, bodies);
            var admitted = RenderPoseFile.Read(poses, profiles, source);
            foreach (var row in admitted.Records)
            {
                if (row.Pose == PoseKind.Seated && (row.Facts.Fields & PoseVisualFields.SliceProfile) != 0)
                    throw new InvalidDataException("seated slice profiles require the T11 deformation consumer; pose family disabled");
                if (row.Pose == PoseKind.Corpse && (row.Facts.Fields & PoseVisualFields.FootprintProfile) != 0)
                    throw new InvalidDataException("corpse footprint profiles require a physical occlusion consumer; pose family disabled");
            }
            foreach (var key in source.Keys)
            {
                var seated = key with { Pose = PoseKind.Seated };
                var facts = admitted.Resolve(in seated);
                if ((facts.Fields & PoseVisualFields.LandmarkProfile) == 0) continue;
                var points = admitted.Profiles.Find(facts.LandmarkProfile).Landmarks;
                var frame = source.Frame(seated);
                if (points.Length != 3 || points[0].X != 0 || points[1].X != 0 || points[2].X != 0 ||
                    points[0].Y < 0 || points[2].Y > frame.Height)
                    throw new InvalidDataException("unsupported seated landmarks: require three vertical waist/knees/feet breakpoints within every drawn frame; pose family disabled");
            }
            return admitted;

            RenderMetadataTable Read(string path, RenderMetadataFamily family, uint stride)
            {
                var capabilities = descriptors.Where(d => d?.Path == path).ToArray();
                var inventory = manifest.Files.Where(f => f?.Path == path).ToArray();
                if (capabilities.Length != 1 || inventory.Length != 1) throw new InvalidDataException("pose capability/inventory missing or duplicate");
                var d = capabilities[0]; var file = inventory[0];
                if ((family == RenderMetadataFamily.Profiles ? d.Schema is not (1 or 2 or 3) : d.Schema is not (1 or 2)) || d.Policy != RenderMetadataFile.PolicyVersion) throw new InvalidDataException("unsupported pose schema/policy");
                using var stream = File.OpenRead(Path.Combine(root, path));
                if (stream.Length != file.Size || stream.Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("pose length/cap");
                var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
                if (!Same(hash, d.Sha256) || !Same(hash, file.Sha256)) throw new InvalidDataException("pose hash mismatch");
                var table = family == RenderMetadataFamily.Poses ? RenderPoseFile.DecodePoses(bytes) : RenderPoseFile.DecodeProfiles(bytes);
                if (d.Schema != table.Schema) throw new InvalidDataException("pose schema descriptor mismatch");
                if (!Same(table.SourceSetSha256, d.SourceSetSha256) || d.Dependencies == null || d.Dependencies.Count != table.Dependencies.Length)
                    throw new InvalidDataException("pose source/dependency descriptor mismatch");
                for (int i = 0; i < table.Dependencies.Length; i++)
                {
                    var a = table.Dependencies[i]; var b = d.Dependencies[i];
                    if (a.Kind != b.Kind || a.Id != b.Id || !Same(a.Sha256, b.Sha256)) throw new InvalidDataException("pose dependency descriptor mismatch");
                }
                return table;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException or IndexOutOfRangeException or NotSupportedException)
        {
            reason = e.Message;
            return RenderPoses.Empty;
        }
    }
}
