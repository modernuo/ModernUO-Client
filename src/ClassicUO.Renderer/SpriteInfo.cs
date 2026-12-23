using ClassicUO.Graphics;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    public struct SpriteInfo
    {
        public GfxTexture Texture;
        public Rectangle UV;
        public Point Center;

        public static readonly SpriteInfo Empty = new SpriteInfo { Texture = null };
    }
}
