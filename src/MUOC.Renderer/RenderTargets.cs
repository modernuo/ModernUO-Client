// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Graphics.Fna;
using Microsoft.Xna.Framework;
using MUOC.Graphics;
using System;


namespace MUOC.Renderer
{
    public class RenderTargets : IDisposable
    {
        private GfxTarget _uiRenderTarget;
        private GfxTarget _lightRenderTarget;
        private GfxTarget _worldRenderTarget;
        private GfxTarget _uiCacheRenderTarget;
        private GfxTarget _candidateWorld, _candidateLight, _savedWorld, _savedLight;
        private Func<Vector3> _savedLightsHue;
        private Func<GfxBlend> _savedLightsBlend;
        private bool _candidateBound, _candidateOnly;
        private bool _savedComplete;
        private bool _savedLightLayer;
        private bool _savedLoading;
        private float _savedFade;
        public bool HasCompleteWorld { get; set; }
        /// <summary>The world and its light were drawn on these targets, complete or not.</summary>
        public bool WorldDrawn { get; set; }
        public bool WorldLoading { get; set; }
        public bool HasLightLayer { get; set; }
        public Action<UltimaBatcher2D, Rectangle> WorldCover { get; set; }
        public int WorldTargetsVersion { get; private set; }
        public string LastCandidateError { get; private set; }
        public long WorldCandidateBytes { get; private set; }
#if MUOC_DEVTOOLS
        private static readonly bool CandidateTelemetry = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MUOC_TRANSITION_TELEMETRY"));
        public long DiagnosticCandidateGeneration { get; private set; }
        public int DiagnosticCandidateWidth { get; private set; }
        public int DiagnosticCandidateHeight { get; private set; }
        public Action<int, int, int, int> DiagnosticCandidateResize { get; set; }
        public Action<string, long, long> DiagnosticCandidateEvent { get; set; }
#endif

        private RenderGeometry _geometry;

        private Func<Vector3> _lightsHue;
        private Func<GfxBlend> _lightsBlendState;

        private GfxTexture _background;
        private Func<GfxTexture> _loadBackground;
        private int _losses; // of the device, when the targets were made
        private GfxSampler _defaultSamplerState;

        public GfxTarget UiRenderTarget { get => _uiRenderTarget; }
        public GfxTarget LightRenderTarget { get => _lightRenderTarget; }
        public GfxTarget LightLayer => HasLightLayer ? _lightRenderTarget : null;
        public GfxTarget WorldRenderTarget { get => _worldRenderTarget; }

        /// <summary>Where the world and light targets are drawn in the back buffer (window pixels).</summary>
        public Rectangle WorldSceneOnScreen => _geometry.WorldOnScreen;

        /// <summary>B8: the scene UI and gumps without the cursor, kept between frames (null until the first <see cref="EnsureSizes"/>).</summary>
        public GfxTarget UiCacheRenderTarget { get => _uiCacheRenderTarget; }

        /// <summary>Changes whenever the UI target or the UI cache target is (re)created: their old pixels are gone.</summary>
        public int UiTargetsVersion { get; private set; }

        // The GPU world pass draws into the world target outside the graphics interface: the next pass on it must keep that.
        public bool PreserveWorldContents { get; set; }

        // The world area's opacity over black (1 = normal): 0 while there is no world frame to show yet (first entry),
        // then a short fade-in. Covers the world and its lights, not the UI.
        public float WorldFade { get; set; } = 1f;

        public void SetLightsConfiguration(Func<GfxBlend> lightsBlendState, Func<Vector3> lightsHue)
        {
            _lightsBlendState = lightsBlendState;
            _lightsHue = lightsHue;
        }

        /// <summary>The geometry the targets were sized for, and the composite draws with.</summary>
        public RenderGeometry Geometry => _geometry;

        public void EnsureSizes(GfxDevice device, in RenderGeometry geometry)
        {
            _geometry = geometry;

            if (_losses != device.Losses)
            {
                _losses = device.Losses;
                DisposeTargets(); // new ones: who keeps a picture goes by the target or by its version
                _background?.Dispose();
                _background = _loadBackground?.Invoke();
            }

            GfxTarget ui = _uiRenderTarget, uiCache = _uiCacheRenderTarget;
            EnsureSize(device, ref _uiRenderTarget, geometry.UiWidth, geometry.UiHeight, true);
            // B8, the UI render cache: the UI target keeps its contents between frames and a second UI-sized target holds the
            // UI without the cursor
            EnsureSize(device, ref _uiCacheRenderTarget, geometry.UiWidth, geometry.UiHeight, true);

            if (ui != _uiRenderTarget || uiCache != _uiCacheRenderTarget)
            {
                UiTargetsVersion++;
            }

            if (!_candidateOnly && !_candidateBound)
            {
                var world = _worldRenderTarget;
                var light = _lightRenderTarget;
                EnsureSize(device, ref _lightRenderTarget, geometry.WorldWidth, geometry.WorldHeight, false,
                    _lightRenderTarget?.DepthBuffer ?? GfxDepthBuffer.None);
                EnsureSize(device, ref _worldRenderTarget, geometry.WorldWidth, geometry.WorldHeight, PreserveWorldContents);
                if (world != _worldRenderTarget || light != _lightRenderTarget) HasLightLayer = false;
                if (world != _worldRenderTarget) { HasCompleteWorld = WorldDrawn = false; WorldTargetsVersion++; }
            }
            if (_candidateWorld != null && (_candidateWorld.Width != geometry.WorldWidth || _candidateWorld.Height != geometry.WorldHeight))
            {
#if MUOC_DEVTOOLS
                DiagnosticCandidateResize?.Invoke(_candidateWorld.Width, _candidateWorld.Height, geometry.WorldWidth, geometry.WorldHeight);
#endif
                CancelWorldCandidate();
                HasCompleteWorld = false;
                WorldLoading = true;
            }

            // point sampling keeps an integer scale sharp; a fractional one is filtered
            _defaultSamplerState = geometry.IntegerScale ? GfxSampler.PointClamp : GfxSampler.LinearClamp;
        }

        private static void EnsureSize(GfxDevice device, ref GfxTarget target, int width, int height, bool preserve, GfxDepthBuffer depth = GfxDepthBuffer.DepthStencil)
        {
            if (width <= 0 || height <= 0)
                return;

            if (target == null || target.IsDisposed || target.Width != width || target.Height != height || target.Preserves != preserve || target.DepthBuffer != depth)
            {
                target?.Dispose();
                target = device.CreateTarget(width, height, GfxFormat.BackBuffer, depth, preserve)
                    ?? throw new OutOfMemoryException(device.TargetError);
            }
        }

        public void EnsureLightStencil(GfxDevice device, bool stencil)
        {
            if (_candidateBound) return;
            var previous = _lightRenderTarget;
            EnsureSize(device, ref _lightRenderTarget, previous?.Width ?? _geometry.WorldWidth, previous?.Height ?? _geometry.WorldHeight, false,
                stencil ? GfxDepthBuffer.DepthStencil : GfxDepthBuffer.None);
            if (previous != _lightRenderTarget)
            {
                HasLightLayer = false;
            }
        }

        /// <summary>Temporary candidate pair; failure leaves displayed pixels untouched. The host bounds allocation retries.</summary>
        /// <param name="host">Whose device it is: it knows the native textures.</param>
        public bool TryBeginWorldCandidate(GfxDevice device, GfxHost host, bool lightStencil = false)
        {
            if (_candidateBound) throw new InvalidOperationException("world candidate already bound");
#if MUOC_DEVTOOLS
            if (CandidateTelemetry)
            {
                if (_candidateWorld == null || _candidateLight == null) DiagnosticCandidateGeneration++;
                DiagnosticCandidateWidth = _geometry.WorldWidth;
                DiagnosticCandidateHeight = _geometry.WorldHeight;
            }
#endif
#if MUOC_DEVTOOLS
            using var nativeFault = NativeAttachmentFault.BeginAttempt();
#endif
            try
            {
                EnsureSize(device, ref _candidateWorld, _geometry.WorldWidth, _geometry.WorldHeight, true);
                EnsureSize(device, ref _candidateLight, _geometry.WorldWidth, _geometry.WorldHeight, false,
                    lightStencil ? GfxDepthBuffer.DepthStencil : GfxDepthBuffer.None);
                // the GPU renderer draws into them through their SDL_GPU textures, which not every backend has
                if (host.SdlGpuTextureOf(_candidateWorld) == IntPtr.Zero || host.SdlGpuTextureOf(_candidateLight) == IntPtr.Zero)
                    throw new OutOfMemoryException("Incomplete world/light native allocation");
            }
            catch (Exception ex)
            {
#if MUOC_DEVTOOLS
                DiagnosticCandidateEvent?.Invoke("candidate-allocation-failed", DiagnosticCandidateGeneration,
                    ((long)_geometry.WorldWidth << 32) | (uint)_geometry.WorldHeight);
#endif
                LastCandidateError = ex.Message;
                _candidateWorld?.Dispose(); _candidateLight?.Dispose();
                _candidateWorld = _candidateLight = null;
                WorldCandidateBytes = 0;
                return false;
            }
            LastCandidateError = null;
            WorldCandidateBytes = TargetBytes(_candidateWorld) + TargetBytes(_candidateLight);
            _savedWorld = _worldRenderTarget; _savedLight = _lightRenderTarget;
            _savedComplete = HasCompleteWorld;
            _savedLightLayer = HasLightLayer;
            HasLightLayer = false;
            _savedLoading = WorldLoading; _savedFade = WorldFade;
            _savedLightsHue = _lightsHue; _savedLightsBlend = _lightsBlendState;
            _worldRenderTarget = _candidateWorld; _lightRenderTarget = _candidateLight;
            _candidateWorld = _candidateLight = null;
            _candidateBound = true;
#if MUOC_DEVTOOLS
            DiagnosticCandidateEvent?.Invoke("candidate-begin", DiagnosticCandidateGeneration,
                ((long)_worldRenderTarget.Width << 32) | (uint)_worldRenderTarget.Height);
#endif
            return true;
        }

        public void EndWorldCandidate(bool complete)
        {
            if (!_candidateBound) return;
            _candidateBound = false;
#if MUOC_DEVTOOLS
            DiagnosticCandidateEvent?.Invoke(complete ? "candidate-committed" : "candidate-rejected", DiagnosticCandidateGeneration,
                ((long)_worldRenderTarget.Width << 32) | (uint)_worldRenderTarget.Height);
#endif
            if (complete)
            {
                _savedWorld?.Dispose(); _savedLight?.Dispose();
                HasCompleteWorld = WorldDrawn = true;
                WorldLoading = _candidateOnly = false;
                WorldCandidateBytes = 0;
            }
            else
            {
                _candidateWorld = _worldRenderTarget; _candidateLight = _lightRenderTarget;
                _worldRenderTarget = _savedWorld; _lightRenderTarget = _savedLight;
                _lightsHue = _savedLightsHue; _lightsBlendState = _savedLightsBlend;
                HasCompleteWorld = _savedComplete;
                HasLightLayer = _savedLightLayer;
                WorldLoading = _savedLoading; WorldFade = _savedFade;
            }
            _savedWorld = _savedLight = null;
            _savedLightsHue = null; _savedLightsBlend = null;
        }

        public void ReleasePreservedWorld()
        {
            _worldRenderTarget?.Dispose(); _lightRenderTarget?.Dispose();
            _worldRenderTarget = _lightRenderTarget = null;
            _candidateOnly = WorldLoading = true;
            HasCompleteWorld = WorldDrawn = false;
            HasLightLayer = false;
        }

        public void CancelWorldCandidate()
        {
            if (_candidateBound) EndWorldCandidate(false);
            _candidateWorld?.Dispose(); _candidateLight?.Dispose();
            _candidateWorld = _candidateLight = null;
            WorldCandidateBytes = 0;
        }

        /// <summary>All targets and the background. None of them may be the current target. Can be called twice.</summary>
        public void Dispose()
        {
            DisposeTargets();
            _background?.Dispose();
            _background = null;
        }

        private void DisposeTargets()
        {
            CancelWorldCandidate();
            _uiRenderTarget?.Dispose(); _uiCacheRenderTarget?.Dispose();
            _worldRenderTarget?.Dispose(); _lightRenderTarget?.Dispose();
            _borderRenderTarget?.Dispose();
            _uiRenderTarget = _uiCacheRenderTarget = _worldRenderTarget = _lightRenderTarget = _borderRenderTarget = null;
            HasCompleteWorld = WorldDrawn = false;
            HasLightLayer = false;
        }

        private static long TargetBytes(GfxTarget target)
        {
            int samples = Math.Max(1, target.SampleCount);
            int depth = target.DepthBuffer == GfxDepthBuffer.None ? 0 : 4; // conservative for promoted depth formats
            int color = target.Format is GfxFormat.Bgr565 or GfxFormat.Bgra5551 ? 2 : 4;
            return checked((long)target.Width * target.Height * (color * (samples > 1 ? samples + 1 : 1) + depth * samples));
        }

        public void EndWorldRecovery()
        {
            CancelWorldCandidate();
            _candidateOnly = WorldLoading = false;
        }

        /// <param name="load">Also called after a new device.</param>
        public void InitializeBackground(Func<GfxTexture> load)
        {
            _loadBackground = load ?? throw new ArgumentNullException(nameof(load));
            _background = load() ?? throw new ArgumentNullException(nameof(load));
        }

        // ui_border_bake (G11a; always on since quiet-1123): the composite copies a baked border texture instead of clearing
        // the back buffer, drawing the background pattern over the whole window and blending the whole UI target. The border
        // holds black, the pattern and, outside the world viewport, the UI target over them: those pixels change only with
        // the UI target or the geometry, so they are baked on such a change (BorderBakeState) and copied opaque each frame.
        // Then the world, lights and fade go into the viewport, and the UI target is blended only inside the viewport (a
        // scissor, so each pixel gets the same blend as the full composite). Costs one back-buffer-sized target (8 MB at 1080p, 33 MB at 4K).

        /// <summary>ui_border_bake: where the border texture is stale. The caller reports UI target changes here.</summary>
        public UiBorderBake BorderBakeState { get; } = new();

        /// <summary>ui_border_bake: the baked border (back-buffer sized; null until the first baked composite).</summary>
        public GfxTarget BorderRenderTarget => _borderRenderTarget;

        private GfxTarget _borderRenderTarget;

        private static readonly Vector3 BackgroundHue = new Vector3(0, 0, 0.1f);

        /// <summary>The composite: a pass on the back buffer, after one on the border if that has to be baked.</summary>
        public void Draw(UltimaBatcher2D batcher)
        {
            // the full composite when there is nothing to bake into (a zero-sized back buffer, no UI target)
            if (EnsureBorder(batcher))
            {
                DrawBaked(batcher);
            }
            else
            {
                DrawFull(batcher);
            }
        }

        private void DrawFull(UltimaBatcher2D batcher)
        {
            batcher.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(new Vector4(0, 0, 0, 1)));
            batcher.Begin();

            Rectangle rect = _geometry.BackBufferBounds;
            batcher.DrawTiled(
                _background,
                rect,
                _background.Bounds,
                BackgroundHue,
                0f
            );

            batcher.SetSampler(_defaultSamplerState);

            DrawWorldLayers(batcher);

            // the UI target covers the back buffer exactly (RenderGeometry's per-axis scales)
            batcher.Draw(
                UiRenderTarget,
                rect,
                Vector3.UnitZ,
                0f
            );

            // Reset sampler to default
            batcher.SetSampler(GfxSampler.PointClamp);
            batcher.End();
        }

        private void DrawBaked(UltimaBatcher2D batcher)
        {
            Rectangle rect = _geometry.BackBufferBounds;

            // the border texture covers every pixel, opaque
            batcher.Gfx.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            batcher.Begin();
            batcher.SetBlendState(GfxBlend.Opaque);
            batcher.SetSampler(GfxSampler.PointClamp);
            batcher.Draw(_borderRenderTarget, new Rectangle(0, 0, _borderRenderTarget.Width, _borderRenderTarget.Height), Vector3.UnitZ, 0f);
            batcher.SetBlendState(GfxBlend.AlphaBlend);
            batcher.SetSampler(_defaultSamplerState);

            DrawWorldLayers(batcher);

            Rectangle world = UiBorderBake.Intersect(_geometry.WorldOnScreen, rect);

            if (world.Width > 0 && world.Height > 0 && batcher.ClipBegin(world.X, world.Y, world.Width, world.Height))
            {
                batcher.Draw(UiRenderTarget, rect, Vector3.UnitZ, 0f);
                batcher.ClipEnd();
            }

            batcher.SetSampler(GfxSampler.PointClamp);
            batcher.End();
        }

        private void DrawWorldLayers(UltimaBatcher2D batcher)
        {
            Rectangle world = _geometry.WorldOnScreen;

            if (WorldCover != null)
            {
                batcher.Draw(SolidColorTextureCache.GetTexture(Color.Black), world, Vector3.UnitZ, 0f);
                if (batcher.ClipBegin(world.X, world.Y, world.Width, world.Height))
                {
                    WorldCover(batcher, world);
                    batcher.ClipEnd();
                }
                return;
            }

            if (WorldLoading || _worldRenderTarget == null || _lightRenderTarget == null)
            {
                batcher.Draw(SolidColorTextureCache.GetTexture(Color.Black), world, Vector3.UnitZ, 0f);
                return;
            }

            batcher.Draw(
                WorldRenderTarget,
                world,
                Vector3.UnitZ,
                0f
            );

            if (HasLightLayer)
            {
                batcher.SetBlendState(_lightsBlendState?.Invoke() ?? GfxBlend.AlphaBlend);
                batcher.Draw(LightRenderTarget, world, _lightsHue?.Invoke() ?? Vector3.Up, 0f);
                batcher.SetBlendState(GfxBlend.AlphaBlend);
            }

            if (WorldFade < 1f)
            {
                batcher.Draw(
                    SolidColorTextureCache.GetTexture(Color.Black),
                    world,
                    new Vector3(0, 0, 1f - Math.Max(0f, WorldFade)),
                    0f
                );
            }
        }

        // ui_border_bake: brings the border texture up to date. False when there is nothing to bake
        // into (a zero-sized back buffer, no UI target): the full composite is drawn instead.
        private bool EnsureBorder(UltimaBatcher2D batcher)
        {
            GfxTarget ui = _uiRenderTarget;

            if (ui == null || ui.IsDisposed || _background == null || _geometry.BackBufferWidth <= 0 || _geometry.BackBufferHeight <= 0
                || Math.Max(_geometry.BackBufferWidth, _geometry.BackBufferHeight) > _geometry.MaxTarget)
            {
                return false;
            }

            EnsureSize(batcher.Gfx, ref _borderRenderTarget, _geometry.BackBufferWidth, _geometry.BackBufferHeight, true, GfxDepthBuffer.None);

            if (_borderRenderTarget == null || _borderRenderTarget.IsDisposed)
            {
                return false;
            }

            BorderBakeKind kind = BorderBakeState.Next(_geometry, UiTargetsVersion, _borderRenderTarget, _background, out Rectangle region);

            if (kind != BorderBakeKind.None)
            {
                // what is outside of the region stays
                batcher.Gfx.BeginPass(_borderRenderTarget, GfxLoad.Keep, GfxLoad.Discard, default);
                Bake(batcher, region);
            }

            return true;
        }

        // Bakes region (back-buffer pixels) of the border with the draws the full composite makes there, each clipped to
        // region: black, the background tiles, then the UI target clipped to the border rects outside the viewport.
        private void Bake(UltimaBatcher2D batcher, Rectangle region)
        {
            Rectangle rect = _geometry.BackBufferBounds;

            batcher.Begin();

            if (batcher.ClipBegin(region.X, region.Y, region.Width, region.Height))
            {
                batcher.SetBlendState(GfxBlend.Opaque);
                batcher.Draw(SolidColorTextureCache.GetTexture(Color.Black), region, Vector3.UnitZ, 0f);
                batcher.SetBlendState(GfxBlend.AlphaBlend);
                DrawBackgroundTiles(batcher, rect, region);
                batcher.ClipEnd();
            }

            batcher.SetSampler(_defaultSamplerState);

            Span<Rectangle> border = stackalloc Rectangle[4];
            int n = UiBorderBake.BorderRects(rect, _geometry.WorldOnScreen, border);

            for (int i = 0; i < n; i++)
            {
                Rectangle r = UiBorderBake.Intersect(border[i], region);

                if (r.Width > 0 && r.Height > 0 && batcher.ClipBegin(r.X, r.Y, r.Width, r.Height))
                {
                    batcher.Draw(UiRenderTarget, rect, Vector3.UnitZ, 0f);
                    batcher.ClipEnd();
                }
            }

            batcher.SetSampler(GfxSampler.PointClamp);
            batcher.End();
        }

        // UltimaBatcher2D.DrawTiled over rect, only the tiles that reach region: the same quads, so the same pixels
        private void DrawBackgroundTiles(UltimaBatcher2D batcher, Rectangle rect, Rectangle region)
        {
            Rectangle source = _background.Bounds;
            int tw = source.Width, th = source.Height;

            if (tw <= 0 || th <= 0)
            {
                return;
            }

            int i0 = Math.Max(0, (region.X - rect.X) / tw), i1 = (region.X + region.Width - 1 - rect.X) / tw;
            int j0 = Math.Max(0, (region.Y - rect.Y) / th), j1 = (region.Y + region.Height - 1 - rect.Y) / th;

            for (int j = j0; j <= j1; j++)
            {
                int h = rect.Height - j * th;

                if (h <= 0)
                {
                    break;
                }

                for (int i = i0; i <= i1; i++)
                {
                    int w = rect.Width - i * tw;

                    if (w <= 0)
                    {
                        break;
                    }

                    batcher.Draw(
                        _background,
                        new Vector2(rect.X + i * tw, rect.Y + j * th),
                        new Rectangle(source.X, source.Y, Math.Min(w, tw), Math.Min(h, th)),
                        BackgroundHue,
                        0f
                    );
                }
            }
        }
    }
}
