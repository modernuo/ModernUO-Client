using System;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private RenderTarget2D _landSurface;
        private RenderTarget2D _landWorld;
        private bool _landClipActive;
        private bool _gpuLandClipActive;
        private string _landAllocationFailure;
        private string _landClipInactiveReason;
        private bool _landClipPrepared;
        private bool _landPreparedGpu, _landPreparedGeo, _landPreparedSupported;
        private string _landPreparedExternalReason;
        internal bool LandClipActive => _landClipActive;

        private void PrepareLandClip(RenderTargets targets, GraphicsDevice device, bool gpu = false, bool surfaceSupported = true, string externalReason = null)
        {
            if (!LandSurfaceClip.Requested)
            {
                if (_landClipPrepared) DeactivateLandClip();
                return;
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
                world.MultiSampleCount, world.Format == SurfaceFormat.Color && surfaceSupported);
            if (reason == null && _landAllocationFailure != null) reason = _landAllocationFailure;
            // Refuse before native allocation on Legacy backends without validated attachments.
            if (reason == null && !gpu) reason = LandSurfaceClip.LegacyBackendReason(GpuInterop.GetFna3dDriverName(device));
            if (reason == null && externalReason != null) reason = externalReason;
            if (reason == null && _landAllocationFailure == null)
            {
                try
                {
                    if (_landSurface == null || _landSurface.IsDisposed || _landSurface.Width != world.Width || _landSurface.Height != world.Height ||
                        _landSurface.DepthStencilFormat != (gpu ? DepthFormat.None : DepthFormat.Depth24))
                    {
                        DisposeLandSurface();
                        using var allocation = FnaResourceAllocation.Begin();
                        _landSurface = new RenderTarget2D(device, world.Width, world.Height, false, SurfaceFormat.Single,
                            gpu ? DepthFormat.None : DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
                        if (FnaResourceAllocation.Error != null || !GpuInterop.RenderTargetAllocationValid(_landSurface) ||
                            _landSurface.Format != SurfaceFormat.Single)
                            throw new InvalidOperationException(FnaResourceAllocation.Error ?? "unsupported R32F land target");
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
            _landClipActive = reason == null && !gpu;
            _gpuLandClipActive = reason == null && gpu;
            if (reason != null) DisposeLandSurface();
            if (!LandSurfaceClip.Requested) _landAllocationFailure = null;
            if (!gpu) LandSurfaceClip.Report(false, reason);
        }

        private void DeactivateLandClip()
        {
            DisposeLandSurface();
            _landWorld = null;
            _landClipActive = _gpuLandClipActive = _landClipPrepared = false;
            _landAllocationFailure = null;
            _landClipInactiveReason = "disabled";
            LandSurfaceClip.Report(false, "disabled");
        }

        private void DisposeLandSurface()
        {
            _landSurface?.Dispose();
            _landSurface = null;
        }

        // Called at the existing land/object boundary, after normal land color and before any object draw.
        internal void RecordLandSurface(UltimaBatcher2D batcher, RenderLists lists)
        {
            if (!_landClipActive) return;
            var device = batcher.GraphicsDevice;
            batcher.EndLandClip();
            bool completed = false;
            try
            {
                device.SetRenderTarget(_landSurface);
                device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, new Vector4(LandSurface.Empty, 0, 0, 0), 1, 0);
#if CUO_DEVTOOLS
                UltimaBatcher2D.LandQueueCheck.Surface();
#endif
                batcher.Begin(null, Camera.ViewTransformMatrix);
                batcher.SetStencil(DepthStencilState.Default);
                batcher.SetBlendState(BlendState.Opaque);
                batcher.SetLandClip(null, _offset.Y / 22f, recording: true);
                lists.DrawLandSurface(batcher, _maxGroundZ, _visibleChunks, _offset.X, _offset.Y);
                batcher.EndLandClip();
                completed = true;
            }
            finally
            {
                if (!completed) batcher.AbortLandSurface();
                // World color is preserved; only the land's old key/depth is removed.
                device.SetRenderTarget(_landWorld);
                device.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1, 0);
                batcher.SetBlendState(null);
                batcher.SetStencil(completed ? DepthStencilState.Default : null);
                if (completed)
                {
#if CUO_DEVTOOLS
                    UltimaBatcher2D.LandQueueCheck.Objects();
#endif
                    batcher.Begin(null, Camera.ViewTransformMatrix);
                    batcher.SetLandClip(_landSurface, _offset.Y / 22f);
                }
            }
        }
    }
}
