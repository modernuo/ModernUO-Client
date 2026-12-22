// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Graphics;
using ClassicUO.Input;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Runtime.InteropServices;

namespace ClassicUO.Game.Managers
{
    sealed class Aura : IDisposable
    {
        internal static readonly Lazy<BlendState> _blend = new Lazy<BlendState>
        (
            () => new BlendState
            {
                ColorSourceBlend = Blend.SourceAlpha,
                AlphaSourceBlend = Blend.SourceAlpha,
                ColorDestinationBlend = Blend.InverseSourceAlpha,
                AlphaDestinationBlend = Blend.InverseSourceAlpha
            }
        );

        private GfxTexture _texture;
        private readonly int _radius;

        public Aura(int radius)
        {
            _radius = radius;
        }

        public void Draw(UltimaBatcher2D batcher, int x, int y, ushort hue, float depth)
            => Draw<global::Uo.Render.OrdinarySubmission>(batcher, x, y, hue, depth);

        internal void Draw<TSubmission>(UltimaBatcher2D batcher, int x, int y, ushort hue, float depth) where TSubmission : struct
        {
            int yBump = -5;

            if (_texture == null || _texture.IsDisposed)
            {
                var w = _radius * 2;
                var h = _radius * 2;
                var data = GenerateBlendedCircleColors(_radius);

                _texture?.Dispose();
                _texture = Client.Game.Gfx.CreateTexture(w, h, GfxFormat.Rgba8);
                Client.Game.Gfx.Update(_texture, _texture.Bounds, MemoryMarshal.AsBytes<Color>(data));
                ClassicUO.Renderer.TextureUploads.Changed();
            }

            x -= (_texture.Width >> 1);
            y -= (_texture.Height >> 1);

            Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, false, 1);

#if CUO_DEVTOOLS
            if (typeof(TSubmission) != typeof(global::Uo.Render.OrdinarySubmission)) UltimaBatcher2D.LandQueueCheck.AuraBlend(_blend.Value);
#endif
            batcher.SetBlendState(_blend.Value);
            batcher.Draw(_texture, new Rectangle(x, y + yBump, _radius * 2, _radius - yBump), new Rectangle(0, 0, _radius * 2, _radius - yBump), hueVec, depth + 1f);
            batcher.Draw(_texture, new Rectangle(x, y + _radius, _radius * 2, _radius + yBump), new Rectangle(0, _radius - yBump, _radius * 2, _radius + yBump), hueVec, depth + 1.49f);
#if CUO_DEVTOOLS
            if (typeof(TSubmission) != typeof(global::Uo.Render.OrdinarySubmission)) UltimaBatcher2D.LandQueueCheck.AuraBlend(BlendState.AlphaBlend);
#endif
            batcher.SetBlendState(BlendState.AlphaBlend);
        }

        private Color[] GenerateBlendedCircleColors(int radius)
        {
            var width = radius * 2;
            var height = radius * 2;

            var blendedColors = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var distance = (int)Math.Sqrt(Math.Pow(x - radius, 2) + Math.Pow(y - radius, 2));

                    if (distance > radius)
                    {
                        blendedColors[x + y * width] = Color.Transparent;
                        continue;
                    }

                    var opacityFactor = 1f - distance / (float)radius;

                    blendedColors[x + y * width] = Color.White * opacityFactor;
                }
            }

            return blendedColors;
        }

        public void Dispose()
        {
            if (_texture != null && !_texture.IsDisposed)
            {
                _texture.Dispose();
            }
        }
    }

    internal sealed class AuraManager
    {
        private readonly World _world;
        private readonly Aura _aura;
        private int _saveAuraUnderFeetType;

        public AuraManager(World world)
        {
            _world = world;
            _aura = new Aura(40);
        }

        public bool IsEnabled
        {
            get
            {
                if (ProfileManager.CurrentProfile == null)
                {
                    return false;
                }

                switch (ProfileManager.CurrentProfile.AuraUnderFeetType)
                {
                    default:
                    case 0: return false;

                    case 1 when _world.Player != null && _world.Player.InWarMode: return true;
                    case 2 when Keyboard.Ctrl && Keyboard.Shift: return true;
                    case 3: return true;
                }
            }
        }

        public void ToggleVisibility()
        {
            Profile currentProfile = ProfileManager.CurrentProfile;

            if (!IsEnabled)
            {
                _saveAuraUnderFeetType = currentProfile.AuraUnderFeetType;
                currentProfile.AuraUnderFeetType = 3;
            }
            else
            {
                currentProfile.AuraUnderFeetType = _saveAuraUnderFeetType;
            }
        }

        public void Draw(UltimaBatcher2D batcher, int x, int y, ushort hue, float depth)
            => Draw<global::Uo.Render.OrdinarySubmission>(batcher, x, y, hue, depth);

        internal void Draw<TSubmission>(UltimaBatcher2D batcher, int x, int y, ushort hue, float depth) where TSubmission : struct
        {
            _aura.Draw<TSubmission>(batcher, x, y, hue, depth);
        }
    }
}