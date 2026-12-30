// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using Uo.Pack;

namespace MUOC.Assets;

/// <summary>The paperdoll appearances from tileart.uop, as the pack's tileart.bin lists them.</summary>
public sealed class TileArtLoader : UOFileLoader
{
    private TileArtAppearance[] _appearances = Array.Empty<TileArtAppearance>();

    public TileArtLoader(UOFileManager fileManager) : base(fileManager)
    {
    }

    public int Count => _appearances.Length;

    public override void Load()
    {
        _appearances = PackAssets.ReadFile(FileManager.Pack.PathOf(TableConst.TileArtFile), TileArtFile.Read);
    }

    public bool TryGetAppearance(ushort graphic, ushort mobGraphic, out uint appearanceId)
        => TileArtFile.TryGetAppearance(_appearances, graphic, mobGraphic, out appearanceId);
}
