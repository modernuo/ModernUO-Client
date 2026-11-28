// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        internal bool GpuGradientActive { get; private set; }
        private bool _gradientWasActive, _gradientWasCpu, _gradientRefresh, _gradientAlphaTransition;
        private int _gradientMaxZ, _gradientPlayerZ5;
        private bool _gradientHideRoofs;
        private Vector2 _gradientCentre;
        private Point _gradientOffset;
        private float _gradientRadius;

        private void BeginCotGradient()
        {
            // Stage 1: cot_gradient_shader has no effect on Legacy, which retains CPU Gradient.
            GpuGradientActive = Uo.Render.CotGradient.Active(Settings.GlobalSettings.CotGradientShader,
                _gpuWorld != null, ProfileManager.CurrentProfile.UseCircleOfTransparency,
                ProfileManager.CurrentProfile.CircleOfTransparencyType);
            _gradientRefresh = GpuGradientActive != _gradientWasActive || _gradientWasCpu && GpuGradientActive;
            _gradientAlphaTransition = _gradientRefresh || _gradientWasActive &&
                (_maxZ != _gradientMaxZ || _noDrawRoofs != _gradientHideRoofs);
            if (_gradientRefresh)
            {
                UpdateDrawPosition = true;
                _gpuMaskGeneration++;
                _gpuSkipWasEnabled = false; // one transition warmup, then baked skipping resumes
            }
        }

        internal bool GpuGradientEligible(GameObject obj)
        {
            if (!GpuGradientActive || ProfileManager.CurrentProfile.CircleOfTransparencyRadius <= 0 || obj.Z >= _maxZ) return false;
            bool roof = obj is Static st ? st.ItemData.IsRoof : obj is Multi m && m.ItemData.IsRoof;
            return obj is Static or Multi && !(_noDrawRoofs && RenderRoofFacts.IsRoof(obj, roof)) && obj.TransparentTest(_world.Player.Z + 5);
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
            _gradientWasActive = GpuGradientActive;
            _gradientWasCpu = _cotGradientMode && !GpuGradientActive;
            _gradientMaxZ = _maxZ;
            _gradientHideRoofs = _noDrawRoofs;
            _gradientPlayerZ5 = _world.Player.Z + 5;
            _gradientCentre = _cotPlayerScreenPos;
            _gradientOffset = _offset;
            _gradientRadius = ProfileManager.CurrentProfile.CircleOfTransparencyRadius;
        }
    }
}
