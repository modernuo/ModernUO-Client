// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private GpuWorldRenderer _gpuWorld;
        private readonly RecordedPass _worldOverlay = new();
        private uint _drawFrame;
        private readonly List<GameObject> _gpuMeshMultis = new List<GameObject>();
        private readonly List<Static> _gpuStatics = new List<Static>();
        private readonly List<bool> _gpuStaticsShadowOnly = new List<bool>();
        private readonly List<Static> _gpuFoliage = new List<Static>();
        private Rectangle _gpuView;
        private Uo.Pack.SpriteEntry[] _gpuArt;
        private static Uo.Pack.StaticTileData[] _gpuStaticData = Array.Empty<Uo.Pack.StaticTileData>();
        private bool _gpuStaticShadows, _gpuStumps, _gpuWaterWobble;
        private bool _gpuTintAll;
        // half the widest static art past its tile: tiles further beside the view can't reach into it
        private const int GPU_WIDE_ART = 320;

        public bool IsGpuWorldActive => _gpuWorld != null;

#if CUO_DEVTOOLS
        // FrameBurst's per-frame line: the settle gate and the Gpu world's missing pages
        internal string BurstState()
        {
            var w = Client.Game.GetGpuWorld()?.World;

            string state = (w == null
                ? $"gpu off hold {_settle.Holding}"
                : $"gpu hold {_settle.Holding} ep {_settle.Episode} pagesMiss {w.Pages.MissingVisible} animMiss {w.AnimPages?.MissingVisible ?? 0} animEvict {w.AnimPages?.Evictions ?? 0}")
                + BurstLights();
            RoofTransitionCheck.Append(this, ref state);
            return state;
        }

        // the frame's light list: count and the sources that hold more than one entry (one emitter lit twice)
        private string BurstLights()
        {
            int dup = 0;
            string first = "";

            for (int i = 0; i < _frameLights.Count; i++)
            {
                GameObject src = _frameLights[i].Source;

                for (int j = 0; j < i; j++)
                {
                    if (src != null && ReferenceEquals(_frameLights[j].Source, src))
                    {
                        if (dup++ == 0)
                        {
                            first = $" dup0 0x{src.Graphic:X4}@{src.X},{src.Y},{src.Z} id {_frameLights[i].ID} " +
                                $"animOff {Client.Game.UO.FileManager.Arts.GetEntry(src.Graphic + 0x4000).AnimOffset}";
                        }

                        break;
                    }
                }
            }

            return $" lights {_frameLights.Count} dupSrc {dup}{first}";
        }
#endif

        // Holds the last presented world frame across discontinuities (WorldSettleGate). CUO_WORLD_HOLD=0: observe only.
        private readonly WorldSettleGate _settle = CreateSettleGate();
        private GfxTarget _settleTarget;

        internal WorldSettleGate Settle => _settle;

        // CUO_WORLD_SETTLE_LOG=1: log every presented frame whose view wasn't ready (what was missing)
        private static readonly bool SettleLog = Environment.GetEnvironmentVariable("CUO_WORLD_SETTLE_LOG") == "1";

        private void LogUnsettledFrame(GpuWorldRenderer gpu)
        {
            var w = gpu.World;
            Utility.Logging.Log.Trace(
                $"[settle] unsettled frame presented at {Time.Ticks}: chunks missing near view {w.Chunks.MissingNear} (in view {w.Chunks.MissingVisible}), " +
                $"pages missing {w.Pages.MissingVisible}, anim pages missing {w.AnimPages?.MissingVisible ?? 0}, client chunks queued in view {_world.Map.DrawPending}, " +
                $"camera {_world.Player.X},{_world.Player.Y}");
        }

        private static WorldSettleGate CreateSettleGate()
        {
            var gate = new WorldSettleGate { HoldEnabled = Environment.GetEnvironmentVariable("CUO_WORLD_HOLD") != "0" };

            if (double.TryParse(Environment.GetEnvironmentVariable("CUO_WORLD_HOLD_TIMEOUT"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double timeout))
            {
                gate.TimeoutMs = timeout;
            }

            gate.EpisodeEnded += (kind, ms, held, unsettled, timedOut) =>
                Utility.Logging.Log.Trace($"[settle] {kind}: {(timedOut ? "timed out" : "ready")} after {ms:0} ms, {held} frames held, {unsettled} unsettled frames presented");

            return gate;
        }

        // The list fill decided to draw obj (called where it stamps DrawnFrame): report what differs from the baked sprite.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void GpuOnDrawn(GameObject obj)
        {
            // the common case: an opaque meshed land tile the shader's max-Z test keeps (the out-of-range and death tints
            // are uniforms)
            if (obj.AlphaHue == 0xFF && obj.InChunkMesh && obj.AllowedToDraw && obj.Z <= _maxGroundZ && obj is Land)
            {
                return;
            }

            GpuOnDrawnSlow(obj);
        }

        private void GpuOnDrawnSlow(GameObject obj)
        {
            FrameStats.Inc(FrameCounter.OverrideCalls);
            FramePhase bucket = FrameStats.Enter(FramePhase.WalkOverride);
            GpuOnDrawnSlowCore(obj);
            FrameStats.Enter(bucket);
        }

        private void GpuOnDrawnSlowCore(GameObject obj)
        {
            if (Map.MapObjectRecycler.Check && obj.InRecycler)
            {
                Map.MapObjectRecycler.Touched(obj, Map.MapObjectRecycler.Site.GpuCapture);
            }

            switch (obj)
            {
                case Land land:
                    if (!land.AllowedToDraw)
                    {
                        _gpuWorld.LandOverride(land.X, land.Y, 255, true, 0);
                    }
                    else
                    {
                        // drawn although the shader's max-Z test hides it: fading out, or not meshed (Legacy draws those regardless)
                        bool force = land.Z > _maxGroundZ;

                        if (land.AlphaHue != 0xFF || force)
                        {
                            _gpuWorld.LandOverride(land.X, land.Y, land.AlphaHue, false, 0, force);
                        }
                    }

                    break;

                case Static st:
                    if (!st.AllowedToDraw)
                    {
                        _gpuWorld.StaticOverride(st, 255, true, 0);
                    }
                    else if (st.InChunkMesh)
                    {
                        // Authored casters still need their shadow-only view beside the baked opaque quad.
                        if (st.Graphic != GpuBakedGraphic(st) || GpuNeedsStaticView(st))
                        {
                            GpuReplaceStatic(st);
                        }
                        else
                        {
                            CollectGpuStaticShadow(st, false);
                            GpuStaticOverride(st);
                        }
                    }
                    else if (st.ItemData.IsFoliage)
                    {
                        // foliage alpha is updated after the walk (FillGameObjectList's foliage pass)
                        _gpuFoliage.Add(st);
                    }
                    else
                    {
                        CollectGpuStatic(st);
                    }

                    break;

                case Multi multi when multi.InChunkMesh:
                    _gpuMeshMultis.Add(multi);

                    break;
            }
        }

        // After the fill walked a tile: baked land and statics it skipped are hidden where the world pass would draw them.
        private void CollectGpuHidden(TileListObject obj, bool skipBaked)
        {
            // tiles far beside the view: nothing of theirs reaches it (and the fill never touched them)
            int sx = (obj.X - obj.Y) * 22 - _offset.X - 22;

            if (sx < _gpuView.Left - GPU_WIDE_ART - _staticShadowMargin || sx > _gpuView.Right + GPU_WIDE_ART + _staticShadowMargin)
            {
                return;
            }

            FrameStats.Inc(FrameCounter.HiddenTiles);

            for (; obj != null; obj = obj.TNext)
            {
                // skipBaked: the walk left this tile's baked objects to the GPU (GameSceneGpuPrepare)
                if (obj.DrawnFrame == _drawFrame || skipBaked && IsGpuBaked(obj))
                {
                    continue;
                }

                // the shader already hides roofs and everything above the max Z: only the fill's other skips need overrides
                if (obj is Land land)
                {
                    if (land.Z <= _maxGroundZ && GpuLandVisible(land))
                    {
                        _gpuWorld.LandOverride(land.X, land.Y, 255, true, 0);
                    }
                }
                else if (obj is Static st && (RenderRoofFacts.RequiresView(st) || !GpuStaticZHidden(st)) && GpuStaticVisible(st)
                         // a hidden plant has no baked sprite to override (and overrides per frame are limited)
                         && !(_gpuHiddenPlants is { } plants && plants[st.OriginalGraphic]))
                {
                    _gpuWorld.StaticOverride(st, 255, true, 0);
                }
            }
        }

        // Statics the list fill draws itself (not meshed): trees, foliage, animated and wet statics.
        private void CollectGpuStatic(Static st)
        {
            ushort graphic = st.Graphic;
            byte kind = GpuGraphicKind(st.OriginalGraphic, graphic);

            // The baked sprite is the pack's original graphic: seasons, animated statics and stumps draw another one.
            if (
                graphic != st.OriginalGraphic
                || (st.Hue & 0x4000) != 0 && GpuGradientEligible(st)
                // drawn but not baked (gargoyle-only statics such as 0x5683): every frame, including offset 0
                || GpuNeedsStaticView(st)
                || st.ItemData.IsAnimated && RenderAnimationPhase.For(st, graphic).NeedsGpuReplacement
                || _gpuStumps && (kind & GPU_KIND_TREE) != 0
                // animated water: Legacy keeps animated statics out of its chunk mesh, so their view draws the scaled
                // water copy on every frame, including frames whose animation offset is 0 (the baked graphic)
                || _gpuWaterWobble && st.ItemData.IsAnimated && st.ItemData.IsWet
            )
            {
                GpuReplaceStatic(st);

                return;
            }

            CollectGpuStaticShadow(st, (kind & (GPU_KIND_TREE | GPU_KIND_ROCK)) != 0 || st.ItemData.IsFoliage);
            GpuStaticOverride(st);
        }

        private void CollectGpuStaticShadow(Static st, bool canonical)
        {
            if (_gpuStaticShadows && RenderProfileGeometry.CastsClassicShadow(StaticRenderFacts.For(st).ShadowCaster, canonical))
            {
                if (GpuDepthKey.Collect) _renderLists?.RecordTieMeshShadow(st);
                _gpuStatics.Add(st);
                _gpuStaticsShadowOnly.Add(true);
            }
        }

        private void GpuReplaceStatic(Static st)
        {
            _gpuWorld.StaticOverride(st, 255, true, 0);
            _gpuStatics.Add(st);
            _gpuStaticsShadowOnly.Add(false);
        }

        private void GpuStaticOverride(Static st)
        {
            // drawn although the shader hides it: a roof or above-max-Z static still fading out
            bool force = GpuStaticZHidden(st);

            // the bake holds the settled alpha (tiledata Translucent: 178), so only a fade needs an override; its alpha
            // replaces the baked one
            bool gradient = GpuGradientEligible(st);
            byte alpha = (byte)Uo.Render.CotGradient.BaseAlpha(st.AlphaHue, gradient);
            byte bakedAlpha = (byte)Uo.Render.CotGradient.BaseAlpha(GpuBakedAlpha(st), gradient);
            if (alpha != bakedAlpha || force)
            {
                _gpuWorld.StaticOverride(st, alpha, false, 0, force);
            }
        }

        // The alpha baked into a static's sprite (ChunkBaker: the pack's tiledata Translucent flag of the baked graphic).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte GpuBakedAlpha(Static st)
        {
            int g = GpuBakedGraphic(st);

            return (uint)g < (uint)_gpuStaticData.Length && (_gpuStaticData[g].Flags & Uo.Render.TileFlags.Translucent) != 0
                ? Uo.Render.BakeJob.TranslucentAlpha
                : (byte)0xFF;
        }

        // The shader's max-Z / roof test (sprite.hlsl, FLAG_ZTEST) for the baked sprite of a static.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool GpuStaticZHidden(Static st)
        {
            return st.Z >= _maxZ || _noDrawRoofs && RenderRoofFacts.IsRoof(st, Client.Game.UO.FileManager.TileData.StaticData[GpuBakedGraphic(st)].IsRoof);
        }

        private const byte GPU_KIND_KNOWN = 1, GPU_KIND_TREE = 2, GPU_KIND_ROCK = 4;
        private static byte GpuGraphicKind(ushort original, ushort graphic) => (byte)(GPU_KIND_KNOWN |
            (StaticFilters.IsTree(original, graphic, out _) ? GPU_KIND_TREE : 0) |
            (StaticFilters.IsRock(original, graphic) ? GPU_KIND_ROCK : 0));

        private void FinishGpuCollect()
        {
            for (int i = 0; i < _gpuFoliage.Count; i++)
            {
                if (_gpuFoliage[i].AlphaHue == 0 && !GpuGradientEligible(_gpuFoliage[i]))
                {
                    _gpuWorld.StaticOverride(_gpuFoliage[i], 255, true, 0);
                }
                else
                {
                    CollectGpuStatic(_gpuFoliage[i]);
                }
            }

            if (ProfileManager.CurrentProfile.HighlightGameObjects && SelectedObject.Object is GameObject sel && sel.DrawnFrame == _drawFrame)
            {
                if (sel is Land land)
                {
                    _gpuWorld.LandOverride(land.X, land.Y, land.AlphaHue, false, Constants.HIGHLIGHT_CURRENT_OBJECT_HUE, land.Z > _maxGroundZ);
                }
                else if (sel is Static st && (_gpuStatics.IndexOf(st) is int i && (i < 0 || _gpuStaticsShadowOnly[i])))
                {
                    _gpuWorld.StaticOverride(st, (byte)Uo.Render.CotGradient.BaseAlpha(st.AlphaHue, GpuGradientEligible(st)), false, Constants.HIGHLIGHT_CURRENT_OBJECT_HUE, GpuStaticZHidden(st));
                }
            }
        }

        // Baked sprites the fill skipped need a hidden override only where the world pass would actually draw them.
        private bool GpuLandVisible(Land land)
        {
            // the 44x44 diamond's box; stretched corners can rise above the tile's z (up to 32 here) and drop to MinZ
            int sx = (land.X - land.Y) * 22 - _offset.X - 22;
            int sy = (land.X + land.Y) * 22 - (land.Z << 2) - _offset.Y - 22;
            int top = sy, bottom = sy + 44;

            if (land.IsStretched)
            {
                top -= 128;
                bottom += Math.Max(0, land.Z - land.MinZ) << 2;
            }

            return sx + 44 > _gpuView.Left && sx < _gpuView.Right && bottom > _gpuView.Top && top < _gpuView.Bottom;
        }

        private bool GpuStaticVisible(Static st)
        {
            int ax = (st.X - st.Y) * 22 - _offset.X - 22;
            int ay = (st.X + st.Y) * 22 - (st.Z << 2) - _offset.Y - 22;
            if (StaticShadowCulling.ReachesView(st, ax, ay, _gpuView.Left, _gpuView.Top, _gpuView.Right, _gpuView.Bottom)) return true;
            int g = GpuBakedGraphic(st) + 0x4000;

            if ((uint)g >= (uint)_gpuArt.Length)
            {
                return false;
            }

            ref readonly var sp = ref _gpuArt[g];
            int x0 = (st.X - st.Y) * 22 - _offset.X - 22 - ((sp.OrigW >> 1) - 22);
            int y1 = (st.X + st.Y) * 22 - (st.Z << 2) - _offset.Y + 22;

            return x0 + sp.OrigW > _gpuView.Left && x0 < _gpuView.Right && y1 > _gpuView.Top && y1 - sp.OrigH < _gpuView.Bottom;
        }

        /// <summary><paramref name="hold"/>: the frame is prepared and streamed as usual, but nothing is drawn into the world
        /// target, which keeps the last presented frame (the batcher's world-space draws go to the back buffer, which the
        /// composite covers).</summary>
        private void DrawWorldGpu(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets, GpuWorldRenderer gpu, ref bool hold)
        {
            FrameStats.Begin(FramePhase.WorldPrepare);
            bool requested = LandSurfaceClip.Requested;
            bool landActive = false;
            if (requested || _landClipPrepared || gpu.LandFrameConfigured)
            {
                var target = renderTargets.WorldRenderTarget;
                gpu.World.Renderer.UpdateLandClipRequest(requested, (uint)target.Width, (uint)target.Height,
                    gpu.World.Renderer.ColorFormat, DepthModel.On, target.SampleCount);
                PrepareLandClip(renderTargets, batcher, requested, gpu: true,
                    surfaceSupported: !requested || gpu.World.Renderer.SupportsLandSurface,
                    externalReason: gpu.World.Renderer.LandClipFailureReason);
                landActive = _gpuLandClipActive;
                gpu.SetLandFrame(requested, landActive ? _landSurface : null, _landClipInactiveReason);
                if (requested && !landActive) LandSurfaceClip.Report(true, _landClipInactiveReason, requested);
            }
            if (landActive) SelectGpuTraversal<Uo.Render.LandSubmission>(batcher, ref matrix, renderTargets, gpu, ref hold, requested);
#if CUO_DEVTOOLS
            else if (LandClipCheck.Enabled) SelectGpuTraversal<Uo.Render.CheckedSubmission>(batcher, ref matrix, renderTargets, gpu, ref hold, requested);
#endif
            else SelectGpuTraversal<Uo.Render.OrdinarySubmission>(batcher, ref matrix, renderTargets, gpu, ref hold, requested);
        }

        private void SelectGpuTraversal<TSubmission>(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets, GpuWorldRenderer gpu, ref bool hold, bool requested) where TSubmission : struct
        {
#if CUO_DEVTOOLS
            if (DeviceFixture.Active)
            {
                DrawWorldGpu<TSubmission, DiagnosticTraversal>(batcher, ref matrix, renderTargets, gpu, ref hold, requested);
                return;
            }
#endif
            DrawWorldGpu<TSubmission, NormalTraversal>(batcher, ref matrix, renderTargets, gpu, ref hold, requested);
        }

        // On a device of ours the world runs where it is recorded, so what lies over it must come later.
        internal static bool DefersOverlay(GfxHost host, bool landClip) =>
            host.SharesFrame || LandReady || GpuDepthKey.On || Settings.GlobalSettings.GpuArtStarvation || landClip;

        private void DrawWorldGpu<TSubmission, TTraversal>(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets, GpuWorldRenderer gpu, ref bool hold, bool requested)
            where TSubmission : struct where TTraversal : struct
        {
            long stamp = FrameStats.Stamp();
            GfxDevice device = batcher.Gfx;
            bool defer = DefersOverlay(Client.Game.GraphicsHost, typeof(TSubmission) == typeof(Uo.Render.LandSubmission));
            // deferred, the batcher's world-space draws are recorded, and replayed in a pass on the world target below
            if (!defer)
            {
                // the world target keeps what the GPU pass drew into it; the batcher's draws get a fresh depth buffer
                device.BeginPass(hold ? null : renderTargets.WorldRenderTarget, hold ? GfxLoad.Discard : GfxLoad.Keep, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            }
            SelectedObject.Object = null;
            Profiler.EnterContext(Profiler.ProfilerContext.RENDER_FRAME_WORLD_PREPARE);

            _gpuWorld = gpu;
#if CUO_DEVTOOLS
            _legacyItemCheck?.Deactivate();
#endif
            _gpuMeshMultis.Clear();
            _gpuStatics.Clear();
            _gpuStaticsShadowOnly.Clear();
            _gpuFoliage.Clear();
            _gpuArt = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
            _gpuStaticData = gpu.World?.Pack is { BakeTranslucentAlpha: true } pack ? pack.Statics : Array.Empty<Uo.Pack.StaticTileData>();
            var profile = ProfileManager.CurrentProfile;
            _gpuTintAll = _world.Player.IsDead && profile.EnableBlackWhiteEffect;
            _gpuStaticShadows = profile.ShadowsEnabled && profile.ShadowsStatics;
            _gpuStumps = ShardRules.StumpsTrees(profile);
            _gpuWaterWobble = profile.AnimatedWaterEffect;
            gpu.BeginFrame<TSubmission>();
#if CUO_DEVTOOLS
            ClipOrderCheck.BeginFrame(_world);
#endif
            FrameStats.AddSince(FramePhase.PrepSetup, stamp);

            // E12: a check frame's probe pass (the frame served from the cache) comes before the frame's own fill
            if (!_gpuItemCheckSame || GpuItemProbeRun<TSubmission>(batcher, gpu) != 2)
            {
                FillGameObjectList();
            }

            _landReadyHeld = KeepWorldUntilChunksReady();
            hold |= _landReadyHeld;

            GpuItemCheckLists();
            // the fill moved the draw offset: the matrix snaps the world origin for it (Camera.SetWorldOffset)
            matrix = Camera.ViewTransformMatrix;
            stamp = FrameStats.Stamp();
            FinishGpuCollect();
            gpu.SetOffset(_offset.X, _offset.Y);
            gpu.SetZHiding(_maxZ, _maxGroundZ, _noDrawRoofs);

            if (_gpuTintAll)
            {
                gpu.SetTint(Constants.DEAD_RANGE_COLOR);
            }

            if (profile.NoColorObjectsOutOfRange)
            {
                // ApplyMeshHue / LandView / StaticView: GameObject.Distance = Chebyshev distance to World.RangeSize
                gpu.SetRangeTint(Constants.OUT_RANGE_COLOR, _world.RangeSize.X, _world.RangeSize.Y, _world.ClientViewRange);
            }

            var target = renderTargets.WorldRenderTarget;

            if (GpuGradientActive)
            {
                Vector2 centre = Vector2.Transform(_cotPlayerScreenPos, matrix);
                float scale = (float)Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
                gpu.SetCircleOfTransparency(centre.X, centre.Y, profile.CircleOfTransparencyRadius * scale, _world.Player.Z + 5, true);
            }
            else if (profile.UseCircleOfTransparency && profile.CircleOfTransparencyType != 1)
            {
                // IsometricWorld.fx: distance from the target's centre in target pixels, radius / zoom (gradient mode is CPU alpha)
                gpu.SetCircleOfTransparency(target.Width * 0.5f, target.Height * 0.5f, profile.CircleOfTransparencyRadius / Camera.Zoom, _world.Player.Z + 5);
            }

            batcher.SetSampler(GfxSampler.PointClamp);
            if (defer) batcher.BeginDeferredWorld(_worldOverlay, target.Bounds);
            batcher.Begin(Camera.ForPointSampling(in matrix));
            batcher.SetBrightlight(ProfileManager.CurrentProfile.TerrainShadowsLevel * 0.1f);
            batcher.SetCircleOfTransparencyRadius(0f);
            batcher.SetStencil(GfxDepth.ReadWrite);
            if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission)) batcher.SetLandClip(_landSurface, _offset.Y / 22f, colorOnly: true);
            stamp = FrameStats.AddSince(FramePhase.PrepFoliageFinish, stamp);

            int CaptureObjects()
            {
#if CUO_DEVTOOLS
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.Begin(_world, _visibleChunks, _offset.X, _offset.Y, gpu.World, EffectOrderCameraKey(target.Width, target.Height), requested, _maxZ, _maxGroundZ, _noDrawRoofs);
#endif
                _renderLists.BuildTieReference();
                // dynamic sprites, in the legacy draw order: meshed multis, statics drawn by their view, then the lists
                int count = 0;

                foreach (var multi in _gpuMeshMultis)
                {
                    if (multi.Z <= _maxGroundZ && gpu.DrawObjectForTraversal<TSubmission, TTraversal>(batcher, multi, multi.CalculateDepthZ()))
                    {
                        count++;
                    }
                }

                stamp = FrameStats.AddSince(FramePhase.PrepCaptureMulti, stamp);

                for (int i = 0; i < _gpuStatics.Count; i++)
                {
                    var st = _gpuStatics[i];

                    if (st.Z <= _maxGroundZ && gpu.DrawObjectForTraversal<TSubmission, TTraversal>(batcher, st, st.CalculateDepthZ(), _gpuStaticsShadowOnly[i]))
                    {
                        count++;
                    }
                }

                FrameStats.AddSince(FramePhase.PrepCaptureStatic, stamp);

                FrameStats.Set(FrameCounter.CaptureMultis, _gpuMeshMultis.Count);
                FrameStats.Set(FrameCounter.CaptureStatics, _gpuStatics.Count);

                if (EffectMobileFrame.Needed)
                    _renderLists.PrepareEffectMobileOrder(_visibleChunks, _maxGroundZ, _offset.X, _offset.Y, gpu,
                        EffectOrderCameraKey(target.Width, target.Height));
                count += _renderLists.CaptureRenderLists<TSubmission>(batcher, _maxGroundZ, gpu, _gpuItemRunCount > 0 ? this : null);
                return count;
            }
            int captured = CaptureObjects();
            GpuItemCheckEnd();
            // T7b part 2b: the mobiles and items drawn from the extract are what the next frame's fill picks from
            SpritePickTable.Commit();

            // the multi placement preview is depth-tested against the world, as in Legacy
            gpu.TieStage = LegacyTieStage.Preview;
            if (
                _multi != null
                && _world.TargetManager.IsTargeting
                && _world.TargetManager.TargetingState == CursorTarget.MultiPlacement
                && gpu.DrawObjectForTraversal<TSubmission, TTraversal>(batcher, _multi, _multi.CalculateDepthZ())
            )
            {
                captured++;
            }

            Profiler.ExitContext(Profiler.ProfilerContext.RENDER_FRAME_WORLD_PREPARE);
            FrameStats.End(FramePhase.WorldPrepare);
            FrameStats.Begin(FramePhase.WorldDraw);
            Profiler.EnterContext(Profiler.ProfilerContext.RENDER_FRAME_WORLD);

            // Effects go to the world pass (depth-tested like Legacy) when it can reproduce their blend; FNA draws the rest,
            // the object handles, weather and the selection over the world.
            if (_gpuItemCheckSame)
            {
                _gpuProbeRefEffectsAt = gpu.DynamicInstances.Length;
            }

            int deferred = _renderLists.DrawDeferredRenderLists<TSubmission>(batcher, _maxGroundZ, gpu);
            EffectMobileFrame.End();

            if (_gpuItemCheckSame)
            {
                if (_gpuProbeValid)
                {
                    GpuItemProbeCompare(gpu);
                }

                GpuItemCheckReport();
            }

            _world.Weather.Draw(batcher, 0, 0, MAX_LAYER_DEPTH - 1);

            DrawSelection(batcher, MAX_LAYER_DEPTH);

            batcher.SetSampler(GfxSampler.PointClamp);
            batcher.SetStencil(GfxDepth.Off);
            if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission)) batcher.EndLandClip();
            else batcher.End();

            RecordingResult overlay = defer ? batcher.StopRecording() : RecordingResult.Changed;

            var gpuCam = GetGpuCamera(target);
#if CUO_DEVTOOLS
            bool overlayPass = !defer || batcher.HasRecordedSprites;
            CotGradientCheckHooks.Begin(this, gpu, matrix, gpuCam, hold || overlay == RecordingResult.Aborted);
            if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.ReadyGpu(gpu.DynamicInstances.Length, !hold && overlay != RecordingResult.Aborted);
#endif
            bool rendered;
            try { rendered = gpu.Render<TSubmission>(target, gpuCam, requested, hold || overlay == RecordingResult.Aborted); }
            finally
            {
                // The GPU renderer has used the native device: ours in the same command buffer, whose state is gone. FNA3D should not
                // have lost anything; this is the one border between the two, and not depending on that costs one full set of states
                device.ForgetState();
#if CUO_DEVTOOLS
                CotGradientCheckHooks.End(gpu);
                if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.GpuWithoutReceipt();
#endif
            }
            hold |= gpu.TieFrameRejected;
            if (defer)
            {
                hold |= !rendered || gpu.World.Pages.ArtHeld || overlay == RecordingResult.Aborted;
                if (overlay == RecordingResult.Aborted)
                    Client.Game.RequestArtFallback(gpu.World.Pages.ArtOutcome with { Reason = ArtFallbackReason.WorldRecordingUnsupported });
                else if (gpu.World.Pages.ArtOutcome.State == ArtCapacityState.FallbackRequired)
                    Client.Game.RequestArtFallback(gpu.World.Pages.ArtOutcome);
                if (hold) batcher.DropRecording(_worldOverlay);
                else
                {
                    SubmitWorldOverlay<TSubmission>(batcher, target, gpu);
                }
            }

#if CUO_DEVTOOLS
            if (!hold && GeometryProbe.Active)
            {
                GeometryProbe.OnWorldPass(batcher, target, matrix, true, gpuCam.CenterX - _offset.X, gpuCam.CenterY - _offset.Y,
                    gpuCam.ViewportWidth, gpuCam.ViewportHeight, _offset.X, _offset.Y, overlayPass);
            }
#endif
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);
            _gpuWorld = null;

            RenderedObjectsCount = captured + deferred;
            Profiler.ExitContext(Profiler.ProfilerContext.RENDER_FRAME_WORLD);
            FrameStats.End(FramePhase.WorldDraw);
            FrameStats.Set(FrameCounter.RenderListEntries, RenderedObjectsCount);

            if (gpu.World != null)
            {
#if CUO_DEVTOOLS
                FrameStats.ArtDemandSample(gpu.World.Pages.Demand.Count, gpu.World.Pages.Demand.Count * gpu.World.Pages.ChainBytes, gpu.World.Pages.VramBytes + gpu.World.Pages.RetiringBytes, gpu.World.Pages.RetiringBytes, gpu.World.Pages.Allowance?.SteadyBytes ?? gpu.World.Pages.VramBytes, gpu.World.Pages.ArtHeld);
#endif
                FrameStats.Set(FrameCounter.GpuInstances, gpu.World.Instances + gpu.World.DynamicDrawn);
                FrameStats.Set(FrameCounter.GpuDynamic, gpu.World.DynamicDrawn);
                FrameStats.Set(FrameCounter.GpuOverrides, gpu.World.OverridesApplied);
                FrameStats.Set(FrameCounter.GpuDrawCalls, gpu.World.Renderer.DrawCalls);
            }
        }

        private void SubmitWorldOverlay<TSubmission>(UltimaBatcher2D batcher, GfxTarget target, GpuWorldRenderer gpu) where TSubmission : struct
        {
            if (!batcher.HasRecordedSprites)
            {
                batcher.DropRecording(_worldOverlay);
                return;
            }

            batcher.Gfx.BeginPass(target, GfxLoad.Keep, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
                SubmitLandOverlay(batcher, gpu);
            else
                batcher.SubmitRecording(_worldOverlay);
        }

        private void SubmitLandOverlay(UltimaBatcher2D batcher, GpuWorldRenderer gpu)
        {
            // GPU resource preparation can refuse after capture; replay must follow that outcome.
            if (gpu.World.Renderer.LandClipActive)
                batcher.SubmitLandRecording(_worldOverlay, _landSurface, gpu.World.Renderer.LandSurfaceCameraQ);
            else batcher.SubmitRecording(_worldOverlay);
        }

        // the camera matrix's centre (Camera.GpuCenter): the Gpu world draws every world pixel where the FNA passes (lights,
        // Legacy, the world-space sprites) do
        private uint EffectOrderCameraKey(int width, int height)
        {
            if (!EffectMobileFrame.Needed) return 0;
            var center = Camera.GpuCenter(width, height);
            return GpuDepthKey.Camera((float)(WorldRenderer.SnapCenter(center.Y, height, center.Scale) / 22.0));
        }

        private WorldCamera GetGpuCamera(GfxTarget target)
        {
            var (cx, cy, scale) = Camera.GpuCenter(target.Width, target.Height);

            return new WorldCamera
            {
                CenterX = cx,
                CenterY = cy,
                Zoom = scale,
                ViewportWidth = target.Width,
                ViewportHeight = target.Height
            };
        }
    }
}
