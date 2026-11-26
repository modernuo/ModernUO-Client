using MUOC.Resources;
using Uo.Render;

namespace MUOC;

internal static class RendererMessages
{
    internal static string LoadingCompatibility => ResGeneral.ResourceManager.GetString("LoadingCompatibility");
    internal static string LoadingGpu => ResGeneral.ResourceManager.GetString("LoadingGpuArt");
    internal static string Notice(ArtFallbackReason reason) => ResGeneral.ResourceManager.GetString(reason switch
    {
        ArtFallbackReason.GrowthAllocationFailed => "ArtFallbackAllocation",
        ArtFallbackReason.GrowthRecoveryTimeout => "ArtFallbackTimeout",
        ArtFallbackReason.WorldRecordingUnsupported => "ArtFallbackUnsupported",
        ArtFallbackReason.AllowanceChanged => "ArtFallbackChanged",
        _ => "ArtFallbackAllowance"
    });
    internal static string Status(ArtFallbackReason reason) => ResGeneral.ResourceManager.GetString(reason switch
    {
        ArtFallbackReason.GrowthAllocationFailed => "ArtStatusAllocation",
        ArtFallbackReason.GrowthRecoveryTimeout => "ArtStatusTimeout",
        ArtFallbackReason.WorldRecordingUnsupported => "ArtStatusUnsupported",
        ArtFallbackReason.AllowanceChanged => "ArtStatusChanged",
        _ => "ArtStatusAllowance"
    });
}
