using Uo.Pack;

namespace Uo.Converter;

internal static class RenderEnclosureConvert
{
    internal static void ValidateProfiles(string pack, Manifest manifest, RenderMetadataTable table)
    {
        var profiles=RenderPoseFile.ReadProfiles(table);
        if(!profiles.HasEnclosures) return;
        var groups=RenderGroupFile.Read(RenderClipCapability.Read(pack,manifest,RenderGroupFile.FileName,RenderMetadataFamily.Groups,12));
        RenderEnclosureBindings.Validate(profiles,groups);
    }

    internal static void ValidateGroups(string pack, Manifest manifest, RenderGroupCatalog groups)
    {
        if(!(manifest.RenderMetadata ?? []).Any(d => d.Path==RenderPoseFile.ProfilesPath && d.Schema==3)) return;
        var table=RenderClipCapability.Read(pack,manifest,RenderPoseFile.ProfilesPath,RenderMetadataFamily.Profiles,RenderPoseFile.ProfileStride);
        RenderEnclosureBindings.Validate(RenderPoseFile.ReadProfiles(table),groups);
    }
}
