using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Renderer
{
    public sealed unsafe partial class UltimaBatcher2D
    {
        private RecordedPass _landRecording;

        public void EndLandClip()
        {
            End();
            SetLandClip(null, 0);
        }

        // Active groups reuse the existing recorder so ordinary Flush retains their vertices.
        // GPU overlays already have a recorder; callers finish only recordings they own.
        public bool BeginLandBatch()
        {
            if (_recordPass != null) return false;
            BeginRecording(_landRecording ??= new RecordedPass(), Microsoft.Xna.Framework.Color.Black);
#if MUOC_DEVTOOLS
            LandQueueCheck.BeginBatch(this);
#endif
            return true;
        }

        public void EndLandBatch(bool owned, bool completed)
        {
            if (!owned) return;
            if (!completed)
            {
                DropLandBatch();
                return;
            }
            try
            {
#if MUOC_DEVTOOLS
                LandQueueCheck.CapturePending(this);
#endif
                RecordSegment();
                _recordPass = null;
                SubmitLandBatchRecording(_landRecording);
            }
            catch
            {
                DropLandBatch();
                throw;
            }
        }

        private void DropLandBatch(RecordedPass failedPass = null)
        {
            _recordPass = null;
            _recSegments.Clear();
            System.Array.Clear(_textureInfo, 0, _numSprites);
            _numSprites = 0;
            _landMark = -1;
            (failedPass ?? _landRecording)?.Invalidate();
            _effectDirty = true;
        }

        private bool _landClip;
        private int _landMark = -1;
        private float _landQ, _landZ, _landOffsetY;
        private bool _landPlane, _landCorners;
        private Texture _landSavedTexture;
        private SamplerState _landSavedSampler;

        public bool LandClipOn => _landClip;

        /// <summary>Unwinds an incomplete land replay before the caller restores its world target.</summary>
        public void AbortLandSurface()
        {
            _numSprites = _numInstances = 0;
            _landMark = _geoMark = -1;
            _started = false;
            _worldOffsetActive = false;
            _appliedWorldIdentity = false;
            _landClip = false;
#if MUOC_DEVTOOLS
            LandBatchCheck.Clip(null, false, false);
#endif
            _basicUOEffect.SetLandClip(false, false, false);
            GraphicsDevice.Textures[3] = _landSavedTexture;
            GraphicsDevice.SamplerStates[3] = _landSavedSampler;
            _landSavedTexture = null;
            _landSavedSampler = null;
            _effectDirty = true;
        }

        // The surface is detached before sampling. No binding survives the world's End.
        public void SetLandClip(Texture2D surface, float cameraQ, bool recording = false, bool colorOnly = false)
        {
            Flush();
            EndLandAnchor();
            bool wasOn = _landClip;
            _landClip = surface != null || recording;
#if MUOC_DEVTOOLS
            LandBatchCheck.Clip(surface, recording, colorOnly);
#endif
            if (_landClip && !wasOn)
            {
                InstancedSprites = false;
                _landSavedTexture = GraphicsDevice.Textures[3];
                _landSavedSampler = GraphicsDevice.SamplerStates[3];
            }
            _basicUOEffect.SetLandClip(_landClip, recording, colorOnly);
            _basicUOEffect.Parameters["LandCameraQ"].SetValue(cameraQ);
            GraphicsDevice.Textures[3] = _landClip ? surface : _landSavedTexture;
            GraphicsDevice.SamplerStates[3] = _landClip ? SamplerState.PointClamp : _landSavedSampler;
            if (!_landClip)
            {
                _landSavedTexture = null;
                _landSavedSampler = null;
            }
            _effectDirty = true;
        }

        /// <summary>GPU world's recorded FNA effects sample the same completed land image after GPU submission.</summary>
        public void SubmitLandRecording(RecordedPass pass, Texture2D surface, float cameraQ)
        {
            var texture = GraphicsDevice.Textures[3];
            var sampler = GraphicsDevice.SamplerStates[3];
            try
            {
#if MUOC_DEVTOOLS
                LandBatchCheck.Clip(surface, false, false);
#endif
                _basicUOEffect.SetLandClip(true, false, false);
                _basicUOEffect.Parameters["LandCameraQ"].SetValue(cameraQ);
                GraphicsDevice.Textures[3] = surface;
                GraphicsDevice.SamplerStates[3] = SamplerState.PointClamp;
                _effectDirty = true;
                SubmitLandBatchRecording(pass);
            }
            finally
            {
#if MUOC_DEVTOOLS
                LandBatchCheck.Clip(null, false, false);
#endif
                _basicUOEffect.SetLandClip(false, false, false);
                GraphicsDevice.Textures[3] = texture;
                GraphicsDevice.SamplerStates[3] = sampler;
                _effectDirty = true;
            }
        }

        public void BeginLandAnchor(float q)
        {
            if (!_landClip) return;
            EndLandAnchor();
            _landQ = q;
            _landPlane = _landCorners = false;
            _landMark = _numSprites;
        }

        public void BeginLandTile(float q, float z, int offsetY, bool corners)
        {
            BeginLandAnchor(q);
            if (!_landClip) return;
            _landZ = z;
            _landOffsetY = offsetY;
            _landCorners = corners;
            _landPlane = !corners;
        }

        public void EndLandAnchor()
        {
            if (!_landClip || _landMark < 0) return;
#if MUOC_DEVTOOLS
            LandQueueCheck.CapturePending(this);
#endif
            PatchLandAnchor();
            _landMark = -1;
        }

        private void PatchLandAnchor()
        {
            for (int i = _landMark; i < _numSprites; i++)
            {
                ref var v = ref _vertexInfo[i];
                if (_landPlane)
                    LandClipVertex.Apply(ref v,
                        (v.Position0.Y + _landOffsetY + 22 + 4 * _landZ) / 22,
                        (v.Position1.Y + _landOffsetY + 22 + 4 * _landZ) / 22,
                        (v.Position2.Y + _landOffsetY + 22 + 4 * _landZ) / 22,
                        (v.Position3.Y + _landOffsetY + 22 + 4 * _landZ) / 22);
                else
                    LandClipVertex.Apply(ref v, _landQ, _landQ + (_landCorners ? 1 : 0),
                        _landQ + (_landCorners ? 1 : 0), _landQ + (_landCorners ? 2 : 0));
            }
        }
    }
}
