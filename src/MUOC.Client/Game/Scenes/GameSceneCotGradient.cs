using System;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace MUOC.Game.Scenes
{
    internal partial class GameScene
    {
        /// <summary>cot_gradient_shader: this frame's Gradient circle is drawn pixel by pixel in the shader (both renderers), not as
        /// one alpha per object.</summary>
        internal bool ShaderGradientActive { get; private set; }
        private bool _gradientWasActive, _gradientWasCpu, _gradientRefresh, _gradientAlphaTransition;
        private int _gradientMaxZ, _gradientPlayerZ5;
        private bool _gradientHideRoofs;
        private Vector2 _gradientCentre;
        private Point _gradientOffset;
        private float _gradientRadius;

        // floors inside the circle stay faint (not with the old per-object Gradient), and the floor under the player's feet fades too
        private bool _floorsFaint, _standingFloorFades;

        private static bool IsFloor(GameObject obj) => obj switch
        {
            Static st => Uo.Render.CotGradient.IsFloor((ulong)st.ItemData.Flags, st.ItemData.Height),
            Multi m => Uo.Render.CotGradient.IsFloor((ulong)m.ItemData.Flags, m.ItemData.Height),
            _ => false
        };

        /// <summary>The circle fades the piece: <see cref="GameObject.TransparentTest"/>, or the floor under the player's feet
        /// (profile CircleOfTransparencyFloor).</summary>
        internal bool CircleFades(GameObject obj) => obj.TransparentTest(_world.Player.Z + 5) || _standingFloorFades && StandingFloor(obj);

        internal bool StandingFloor(GameObject obj) => _standingFloorFades && Uo.Render.CotGradient.StandingFloor(obj.Z, _world.Player.Z + 5)
            && IsFloor(obj) && RenderRoofFacts.CotAllowed(obj, true);

        /// <summary>Of a piece the circle fades: a floor that stays faint inside it, and is clicked after the things on and under it.</summary>
        internal bool FaintFloor(GameObject obj) => _floorsFaint && Uo.Render.CotGradient.FaintFloor(obj.Z, _world.Player.Z + 5) && IsFloor(obj);

        /// <summary>A view's hue vector with the circle's mark (alpha above 1) gets the floor's mark (above 2).</summary>
        internal void MarkFloor(GameObject obj, ref Vector3 hue)
        {
            if (hue.Z > 1f && FaintFloor(obj)) hue.Z += 1f;
        }

        // Compatibility, type Full: a faint floor leaves the mesh, which is drawn before the things under it and writes depth. The
        // margin covers the circle's centre (the view's, not the player's) and the piece's size.
        private bool FaintFloorInCircle(GameObject obj)
        {
            if (!FaintFloor(obj)) return false;
            float dx = obj.RealScreenPosition.X + 22 - _cotPlayerScreenPos.X, dy = obj.RealScreenPosition.Y + 22 - _cotPlayerScreenPos.Y;
            float radius = ProfileManager.CurrentProfile.CircleOfTransparencyRadius + 96f;

            return dx * dx + dy * dy < radius * radius;
        }

        private void BeginCotGradient()
        {
            ShaderGradientActive = Uo.Render.CotGradient.Active(Settings.GlobalSettings.CotGradientShader,
                ProfileManager.CurrentProfile.UseCircleOfTransparency,
                ProfileManager.CurrentProfile.CircleOfTransparencyType);
            Profile profile = ProfileManager.CurrentProfile;
            _floorsFaint = profile.UseCircleOfTransparency && profile.CircleOfTransparencyRadius > 0
                && (profile.CircleOfTransparencyType != 1 || ShaderGradientActive);
            _standingFloorFades = _floorsFaint && profile.CircleOfTransparencyFloor;
            _gradientRefresh = ShaderGradientActive != _gradientWasActive || _gradientWasCpu && ShaderGradientActive;
            _gradientAlphaTransition = _gradientRefresh || _gradientWasActive &&
                (_maxZ != _gradientMaxZ || _noDrawRoofs != _gradientHideRoofs);
            if (_gradientRefresh)
            {
                UpdateDrawPosition = true;
                _gpuMaskGeneration++;
                _gpuSkipWasEnabled = false; // one transition warmup, then baked skipping resumes
            }
        }

        internal bool ShaderGradientEligible(GameObject obj)
        {
            if (!ShaderGradientActive || ProfileManager.CurrentProfile.CircleOfTransparencyRadius <= 0 || obj.Z >= _maxZ) return false;
            bool roof = obj is Static st ? st.ItemData.IsRoof : obj is Multi m && m.ItemData.IsRoof;
            return obj is Static or Multi && !(_noDrawRoofs && RenderRoofFacts.IsRoof(obj, roof)) && CircleFades(obj);
        }

        /// <summary>The circle as a view puts it into its hue vector: with the shader's Gradient an eligible piece (trees and
        /// foliage too) has the circle's alpha instead of its own.</summary>
        internal void GradientSprite(GameObject obj, ref byte alpha, ref bool circle)
        {
            if (ShaderGradientActive)
            {
                circle = ShaderGradientEligible(obj);
                if (circle) alpha = byte.MaxValue;
            }
        }

        /// <summary>The batcher's circle for the Gradient (<see cref="MUOC.Graphics.GfxUniforms.CircleOfTransparencyRadius"/>): the
        /// centre and the scale the GPU renderer has.</summary>
        internal static float GradientCircle(Vector2 player, int radius, in Matrix matrix, int width, int height, out Vector2 centre)
        {
            Vector2 at = Vector2.Transform(player, matrix);
            centre = new Vector2(at.X - width * 0.5f, height * 0.5f - at.Y);

            return -radius * (float)Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
        }

        /// <summary>The rectangle has a pixel inside the circle, or within a pixel of it.</summary>
        internal static bool CircleTouches(Vector2 centre, float radius, float left, float top, float right, float bottom)
        {
            float dx = centre.X - Math.Clamp(centre.X, left, right), dy = centre.Y - Math.Clamp(centre.Y, top, bottom);
            radius += 1f;

            return dx * dx + dy * dy < radius * radius;
        }

        private bool GradientTouchesMesh(GameObject obj, MUOC.Renderer.MeshLayer layer)
        {
            layer.QuadBounds(obj.MeshSpriteIndex, out float left, out float top, out float right, out float bottom);

            return CircleTouches(_cotPlayerScreenPos, ProfileManager.CurrentProfile.CircleOfTransparencyRadius,
                left - _offset.X, top - _offset.Y, right - _offset.X, bottom - _offset.Y);
        }

        private void CotGradientBeforeAlpha(GameObject obj, in StaticTiles data)
        {
            if (obj is not (Static or Multi)) return;
            bool hidden = obj.Z >= _maxZ || _noDrawRoofs && RenderRoofFacts.IsRoof(obj, data.IsRoof);
            bool oldHidden = obj.Z >= _gradientMaxZ || _gradientHideRoofs && RenderRoofFacts.IsRoof(obj, data.IsRoof);
            if (_gradientWasActive && !oldHidden && hidden && obj.TransparentTest(_gradientPlayerZ5))
            {
                // Seed only on entry; retained AlphaHue is the normal fade state, never a continuously updated Gradient.
                float x = (obj.X - obj.Y) * 22 - _gradientOffset.X - 22;
                float y = (obj.X + obj.Y) * 22 - obj.Z * 4 - _gradientOffset.Y - 66;
                obj.AlphaHue = Uo.Render.CotGradient.Alpha(x, y, _gradientCentre.X, _gradientCentre.Y, _gradientRadius, true);
            }
            else if (_gradientRefresh && !hidden)
            {
                obj.AlphaHue = data.IsTranslucent ? (byte)178 : (byte)255;
            }
        }

        private void EndCotGradient()
        {
            _gradientWasActive = ShaderGradientActive;
            _gradientWasCpu = _cotGradientMode && !ShaderGradientActive;
            _gradientMaxZ = _maxZ;
            _gradientHideRoofs = _noDrawRoofs;
            _gradientPlayerZ5 = _world.Player.Z + 5;
            _gradientCentre = _cotPlayerScreenPos;
            _gradientOffset = _offset;
            _gradientRadius = ProfileManager.CurrentProfile.CircleOfTransparencyRadius;
        }
    }
}
