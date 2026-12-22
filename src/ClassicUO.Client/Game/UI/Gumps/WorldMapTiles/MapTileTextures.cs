// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Renderer;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    internal sealed class MapTileTextures : IMapTileTextures
    {
        /// <summary>The device samples Bgr565. Set once at device creation (GameController.LoadContent); false keeps
        /// RGBA8.</summary>
        public static volatile bool Use565;

        private readonly GraphicsDevice _device;

        public MapTileTextures(GraphicsDevice device)
        {
            _device = device;
            Is16Bit = Use565;
        }

        public bool Is16Bit { get; }

        public Texture2D Create() => new Texture2D
        (
            _device,
            MapTileStore.TilePixels,
            MapTileStore.TilePixels,
            false,
            Is16Bit ? SurfaceFormat.Bgr565 : SurfaceFormat.Color
        );

        public unsafe void Write(Texture2D texture, uint[] pixels)
        {
            int bytes = MapTileStore.TilePixels * MapTileStore.TilePixels * (Is16Bit ? sizeof(ushort) : sizeof(uint));

            fixed (uint* data = pixels)
            {
                texture.SetDataPointerEXT(0, null, (System.IntPtr) data, bytes);
            }

            TextureUploads.Changed();
        }

        public void Release(Texture2D texture) => texture.Dispose();
    }
}
