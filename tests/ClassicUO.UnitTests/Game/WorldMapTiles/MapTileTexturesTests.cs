// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Graphics;
using ClassicUO.UnitTests.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    public sealed class MapTileTexturesTests
    {
        // the store hands over a pooled uint buffer: in RGB565 the tile is only its first half
        [Theory]
        [InlineData(true, GfxFormat.Bgr565, 2)]
        [InlineData(false, GfxFormat.Rgba8, 4)]
        public void A_Tile_Is_Uploaded_Whole_In_The_Format_Of_The_Device(bool use565, GfxFormat format, int pixelSize)
        {
            bool before = MapTileTextures.Use565;
            MapTileTextures.Use565 = use565;

            try
            {
                var textures = new MapTileTextures(new RecordingGfxDevice());
                uint[] pixels = Enumerable.Range(1, MapTileStore.TilePixels * MapTileStore.TilePixels + 100).Select(i => (uint)i * 2654435761u).ToArray();

                GfxTexture texture = textures.Create();
                textures.Write(texture, pixels);

                Assert.Equal(format, texture.Format);
                Assert.Equal((MapTileStore.TilePixels, MapTileStore.TilePixels), (texture.Width, texture.Height));
                Assert.True(MemoryMarshal.AsBytes<uint>(pixels).Slice(0, MapTileStore.TilePixels * MapTileStore.TilePixels * pixelSize)
                    .SequenceEqual(((RecordingGfxDevice.Texture)texture).Pixels));

                textures.Release(texture);
                Assert.True(texture.IsDisposed);
            }
            finally
            {
                MapTileTextures.Use565 = before;
            }
        }
    }
}
