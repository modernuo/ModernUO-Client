using System;
using System.IO;
using System.Linq;
using Uo.Pack;

namespace ClassicUO.Assets;

internal static class PackClipMetadata
{
    internal static RenderClips Load(string root, Manifest manifest, out string reason)
    {
        reason=null;
        try
        {
            if (!(manifest.RenderMetadata ?? []).Any(d=>string.Equals(d?.Path,RenderClipFile.FileName,StringComparison.OrdinalIgnoreCase))) return RenderClips.Empty;
            var table=RenderClipCapability.Read(root,manifest,RenderClipFile.FileName,RenderMetadataFamily.Clips,RenderClipFile.Stride);
            RenderMetadataTable profiles=null;
            if (!table.Dependencies.IsEmpty)
                profiles=RenderClipCapability.Read(root,manifest,RenderPoseFile.ProfilesPath,RenderMetadataFamily.Profiles,RenderPoseFile.ProfileStride);
            var clips=RenderClipFile.Read(table,profiles);
            RenderClipSupport.Validate(clips);
            return clips;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException or NotSupportedException)
        { reason=e.Message; return RenderClips.Empty; }
    }
}
