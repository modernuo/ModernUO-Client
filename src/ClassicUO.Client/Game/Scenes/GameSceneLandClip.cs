using ClassicUO.Graphics;
using System;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private GfxTarget _landSurface;
        private GfxTarget _landWorld;
        private int _landLosses; // of the device, when it was prepared
        private bool _landClipActive;
        private bool _gpuLandClipActive;
        private string _landAllocationFailure;
        private string _landClipInactiveReason;
        private bool _landClipPrepared;
        private bool _landPreparedGpu, _landPreparedGeo, _landPreparedSupported;
        private string _landPreparedExternalReason;
        internal bool LandClipActive => _landClipActive;

        private void PrepareLandClip(RenderTargets targets, UltimaBatcher2D batcher, bool requested, bool gpu = false, bool surfaceSupported = true, string externalReason = null)
        {
            if (!requested)
            {
                if (_landClipPrepared) DeactivateLandClip(gpu);
                return;
            }
            if (_landLosses != batcher.Gfx.Losses)
            {
                _landLosses = batcher.Gfx.Losses;
                DisposeLandSurface();
                _landClipPrepared = false;
                _landAllocationFailure = null;
            }

            var world = targets.WorldRenderTarget;
            bool geo = DepthModel.On;
            if (_landClipPrepared && ReferenceEquals(world, _landWorld) && _landPreparedGpu == gpu &&
                _landPreparedGeo == geo && _landPreparedSupported == surfaceSupported && _landPreparedExternalReason == externalReason &&
                (_landSurface == null || !_landSurface.IsDisposed)) return;
            _landClipPrepared = true;
            _landPreparedGpu = gpu;
            _landPreparedGeo = geo;
            _landPreparedSupported = surfaceSupported;
            _landPreparedExternalReason = externalReason;
            _landWorld = world;
            string reason = LandSurface.InactiveReason(true, geo,
                world.SampleCount, world.Format == GfxFormat.Rgba8 && surfaceSupported);
            if (reason == null && _landAllocationFailure != null) reason = _landAllocationFailure;
            // Refuse before native allocation on Legacy backends without validated attachments.
            if (reason == null && !gpu) reason = LandSurfaceClip.LegacyBackendReason(Client.Game.GraphicsHost?.DriverName);
            if (reason == null && externalReason != null) reason = externalReason;
            // With the GPU renderer too: what lies over the world is clipped by the batcher's program, on a device of ours.
            if (reason == null) reason = batcher.Gfx.PrepareLandClip();
            if (reason == null && _landAllocationFailure == null)
            {
                try
                {
                    if (_landSurface == null || _landSurface.IsDisposed || _landSurface.Width != world.Width || _landSurface.Height != world.Height ||
                        _landSurface.DepthBuffer != (gpu ? GfxDepthBuffer.None : GfxDepthBuffer.Depth))
                    {
                        DisposeLandSurface();
                        _landSurface = batcher.Gfx.CreateTarget(world.Width, world.Height, GfxFormat.R32F, gpu ? GfxDepthBuffer.None : GfxDepthBuffer.Depth, true)
                            ?? throw new InvalidOperationException(batcher.Gfx.TargetError);
                    }
                }
                catch (Exception ex)
                {
                    DisposeLandSurface();
                    _landAllocationFailure = "target format/allocation: " + ex.Message;
                }
            }
            if (reason == null && _landAllocationFailure != null) reason = _landAllocationFailure;
            _landClipInactiveReason = reason;
            SetLegacyLandClipActive(reason == null && !gpu);
            _gpuLandClipActive = reason == null && gpu;
            if (reason != null) DisposeLandSurface();
            if (!gpu) LandSurfaceClip.Report(false, reason, requested);
        }

        private void DeactivateLandClip(bool gpu)
        {
            DisposeLandSurface();
            _landWorld = null;
            SetLegacyLandClipActive(false);
            _gpuLandClipActive = _landClipPrepared = false;
            _landAllocationFailure = null;
            _landClipInactiveReason = "disabled";
            LandSurfaceClip.Report(gpu, "disabled", false);
        }

        private void DisposeLandSurface()
        {
            _landSurface?.Dispose();
            _landSurface = null;
        }

        private void SetLegacyLandClipActive(bool active)
        {
            if (_landClipActive == active) return;
            // Invalidate all loaded meshes at a mode transition, including those outside this view.
            // The ordinary chunk walk then needs no land-mode comparison.
            if (_world?.Map != null)
                foreach (var chunk in _world.Map.GetUsedChunks()) chunk.Mesh.IsDirty = true;
            _landClipActive = active;
        }

        // Called at the existing land/object boundary, after normal land color and before any object draw.
        internal void RecordLandSurface(UltimaBatcher2D batcher, RenderLists lists)
        {
            GfxDevice device = batcher.Gfx;
            batcher.EndLandClip();
            bool completed = false;
            try
            {
                device.BeginPass(_landSurface, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(LandSurface.Empty, 0, 0, 0)));
#if CUO_DEVTOOLS
                UltimaBatcher2D.LandQueueCheck.Surface();
#endif
                batcher.Begin(Camera.ViewTransformMatrix);
                batcher.SetStencil(GfxDepth.ReadWrite);
                batcher.SetBlendState(GfxBlend.Opaque);
                batcher.SetLandClip(null, _offset.Y / 22f, recording: true);
                lists.DrawLandSurface(batcher, _maxGroundZ, _visibleChunks, _offset.X, _offset.Y);
                batcher.EndLandClip();
                completed = true;
            }
            finally
            {
                if (!completed) batcher.AbortLandSurface();
                // World color is preserved; only the land's old key/depth is removed.
                device.BeginPass(_landWorld, GfxLoad.Keep, GfxLoad.Clear, new GfxClear(Vector4.Zero));
                batcher.SetBlendState(GfxBlend.AlphaBlend);
                batcher.SetStencil(completed ? GfxDepth.ReadWrite : GfxDepth.Off);
                if (completed)
                {
#if CUO_DEVTOOLS
                    UltimaBatcher2D.LandQueueCheck.Objects();
#endif
                    batcher.Begin(Camera.ViewTransformMatrix);
                    batcher.SetLandClip(_landSurface, _offset.Y / 22f);
                }
            }
        }
    }
}
