using System;
using MUOC.Game.Data;

namespace MUOC.Game.Scenes;

internal partial class GameScene
{
    private object _staticMetadataIdentity;
    private bool _staticMetadataEnabled;

    private void RefreshStaticMetadata()
    {
        var resolver = RenderFactResolver.Current;
        if (ReferenceEquals(_staticMetadataIdentity, resolver.Identity) && _staticMetadataEnabled == resolver.Enabled) return;
        _staticMetadataIdentity = resolver.Identity;
        _staticMetadataEnabled = resolver.Enabled;
        _world.UpdateSeasonGraphics(_world.Season, force: true);
        _gpuMaskGeneration++;
        _gpuItemGeneration++;
        _legacyGeneration++;
    }
}
