using System;
using MUOC.Game.Data;

namespace MUOC.Game.Scenes;

internal partial class GameScene
{
    private object _staticMetadataIdentity;
    private bool _staticMetadataEnabled, _staticAlternateSeasonArt;

    private void RefreshStaticMetadata()
    {
        var resolver = RenderFactResolver.Current;
        bool alternate = _world.SeasonArt.Alternate;
        if (ReferenceEquals(_staticMetadataIdentity, resolver.Identity) && _staticMetadataEnabled == resolver.Enabled &&
            _staticAlternateSeasonArt == alternate) return;
        _staticMetadataIdentity = resolver.Identity;
        _staticMetadataEnabled = resolver.Enabled;
        _staticAlternateSeasonArt = alternate;
        _world.UpdateSeasonGraphics(_world.Season, force: true);
        _gpuMaskGeneration++;
        _gpuItemGeneration++;
        _legacyGeneration++;
    }
}
