// SPDX-License-Identifier: BSD-2-Clause

using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Renderer;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    internal sealed class MapTileTextures : IMapTileTextures
    {
        /// <summary>The device samples Bgr565. Set once at device creation (GameController.LoadContent); false keeps
        /// RGBA8.</summary>
        public static volatile bool Use565;

        private readonly GfxDevice _device;

        public MapTileTextures(GfxDevice device)
        {
            _device = device;
            Is16Bit = Use565;
        }

        public bool Is16Bit { get; }

        public GfxTexture Create() => _device.CreateTexture
        (
            MapTileStore.TilePixels,
            MapTileStore.TilePixels,
            Is16Bit ? GfxFormat.Bgr565 : GfxFormat.Rgba8
        );

        public void Write(GfxTexture texture, uint[] pixels)
        {
            int bytes = MapTileStore.TilePixels * MapTileStore.TilePixels * (Is16Bit ? sizeof(ushort) : sizeof(uint));

            _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes<uint>(pixels).Slice(0, bytes));
            TextureUploads.Changed();
        }

        public void Release(GfxTexture texture) => texture.Dispose();
    }
}
