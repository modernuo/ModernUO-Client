using ClassicUO.Resources;
using Uo.Render;

namespace ClassicUO;

internal static class RendererMessages
{
    internal static string LoadingCompatibility => ResGeneral.ResourceManager.GetString("LoadingCompatibility");
    internal static string Notice(ArtFallbackReason reason) => ResGeneral.ResourceManager.GetString(reason switch
    {
        ArtFallbackReason.GrowthAllocationFailed => "ArtFallbackAllocation",
        ArtFallbackReason.GrowthRecoveryTimeout => "ArtFallbackTimeout",
        ArtFallbackReason.WorldRecordingUnsupported => "ArtFallbackUnsupported",
        _ => "ArtFallbackAllowance"
    });
    internal static string Status(ArtFallbackReason reason) => ResGeneral.ResourceManager.GetString(reason switch
    {
        ArtFallbackReason.GrowthAllocationFailed => "ArtStatusAllocation",
        ArtFallbackReason.GrowthRecoveryTimeout => "ArtStatusTimeout",
        ArtFallbackReason.WorldRecordingUnsupported => "ArtStatusUnsupported",
        _ => "ArtStatusAllowance"
    });
}
