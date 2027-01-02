#if MUOC_DEVTOOLS
// Compares independent old draw selection with submitted visible Gradient instances.
// MUOC_COT_GRADIENT_SHADER_CHECK; TEMPORARY: remove with CPU Gradient and its switch.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace MUOC.Game.Scenes
{
    internal partial class GameScene
    {
        private CotShadowCheck _cotShadow;

        private Action<WorldRenderer> _cotCheckSubmitted;
        private Matrix _cotCheckMatrix;
        private WorldCamera _cotCheckCamera;
        private bool _cotCheckHolding;

        private static class CotGradientCheckHooks
        {
            [Conditional("MUOC_DEVTOOLS")]
            internal static void BeginFill(GameScene scene)
            {
                if (!GpuWorldRenderer.CotCheck) return;
                scene._cotShadow ??= new CotShadowCheck();
                scene._cotShadow.BeginFill(scene);
            }

            [Conditional("MUOC_DEVTOOLS")]
            internal static void EndFill(GameScene scene)
            {
                if (GpuWorldRenderer.CotCheck) scene._cotShadow?.EndFill(scene);
            }

            [Conditional("MUOC_DEVTOOLS")]
            internal static void CaptureChunk(GameScene scene, MUOC.Game.Map.Chunk chunk)
            {
                if (!GpuWorldRenderer.CotCheck) return;
                scene._cotShadow ??= new CotShadowCheck();
                scene._cotShadow.CaptureChunk(scene, chunk);
            }

            [Conditional("MUOC_DEVTOOLS")]
            internal static void WalkTile(GameScene scene, GameObject first, int maxZ, MUOC.Game.Map.Chunk chunk, bool skipBaked, bool single, bool mergeTile)
            {
                if (GpuWorldRenderer.CotCheck) scene._cotShadow?.WalkTile(scene, first, maxZ, chunk, skipBaked, single, mergeTile);
            }

            [Conditional("MUOC_DEVTOOLS")]
            internal static void Begin(GameScene scene, GpuWorldRenderer gpu, Matrix matrix, WorldCamera cam, bool holding)
            {
                if (!GpuWorldRenderer.CotCheck || gpu.World == null) return;
                scene._cotCheckMatrix = matrix;
                scene._cotCheckCamera = cam;
                scene._cotCheckHolding = holding;
                gpu.World.CotCheckSubmitted = scene._cotCheckSubmitted ??= scene.OnCotGradientSubmitted;
            }
            [Conditional("MUOC_DEVTOOLS")]
            internal static void End(GpuWorldRenderer gpu)
            {
                if (gpu.World != null) gpu.World.CotCheckSubmitted = null;
            }
        }

        private void OnCotGradientSubmitted(WorldRenderer world)
        {
            _cotShadow ??= new CotShadowCheck();
            try
            {
                if (!ReferenceEquals(_gpuWorld?.World, world)) throw new InvalidOperationException("CoT checker world changed during submit");
                _cotShadow.Run(this, _gpuWorld, _cotCheckMatrix, _cotCheckCamera, _cotCheckHolding || world.Pages.ArtHeld);
            }
            catch (Exception ex)
            {
                // A diagnostic failure must reject the check, never take down the client.
                _cotShadow.RecordFault(ex);
            }
        }

        // The oracle owns its alpha history. In particular it never reads the new path's AlphaHue as old state.
        private sealed partial class CotShadowCheck
        {
            private struct History
            {
                public uint Incarnation, Last, Admitted, Walked;
                public uint ScheduleFrame, ScheduleChecked;
                public uint PrequeueFrame;
                public byte PrequeueAlpha;
                public bool PrequeueEligible;
                public bool Scheduled, Delegated, WalkRequired;
                public bool Snap;
                public sbyte FoliageStamp;
                public CotSelectionCheck.OpacityHistory Opacity;
                public int Id;
            }
            private struct Context
            {
                public CotSelectionCheck.ReferenceBounds Bounds;
                public int OriginalGraphic, MappedGraphic;
                public byte Opacity, FadeAlpha, ObjectAlpha;
                public byte PrequeueAlpha;
                public bool PrequeueReached, PrequeueEligible;
                public bool Admitted, Hidden, Force, Emitted, ReferenceBaked, Available;
                public uint Instance;
            }
            // Entity hashes its mutable Serial. Pool reuse must not change a history key's hash;
            // Incarnation below distinguishes lifetimes of the same reference.
            private readonly Dictionary<GameObject, History> _old = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<uint, int> _disk = new();
            private readonly Dictionary<uint, int> _occurrences = new();
            private readonly List<GameObject> _retired = new();
            private readonly CotProbeInput[] _inputs = new CotProbeInput[Uo.Render.Renderer.CotProbeCapacity];
            private readonly byte[] _rgba = new byte[Uo.Render.Renderer.CotProbeCapacity * 4];
            private readonly byte[] _expectedAlpha = new byte[Uo.Render.Renderer.CotProbeCapacity];
            private readonly byte[] _expectedMask = new byte[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _nearBoundary = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _fragmentControl = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly Context[] _contexts = new Context[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _compareAlpha = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private bool _probeSwitch, _probeActive;
            private long _emittedGeneration;
            private uint _fillGeneration;
            private FrameUniforms _probeUniforms;
            private WorldCamera _probeCamera;
            private readonly bool[] _expected = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _overlap = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly string[] _ids = new string[Uo.Render.Renderer.CotProbeCapacity];
            private readonly Dictionary<int, string> _names = new();
            private int _nextId, _count, _frames, _alphaErrors, _rounding, _overflow, _duplicates, _dropped;
            private long _generation, _reportAt;
            private bool _pending, _historyShader, _historyCpu, _historyRefresh;
            private Uo.Render.Renderer _renderer;
            private readonly CotSelectionCheck.Counts _failures = new();
            private readonly byte[] _submittedPassMask = new byte[Uo.Render.Renderer.CotProbeCapacity];
            private int _intrinsicFlags;
            private readonly bool[] _actualVisible = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private int _candidates, _flags, _faded, _flagFaded, _overlaps, _baked, _dynamic;

            public void BeginFill(GameScene scene)
            {
                RetireHistory(scene._drawFrame);
                _referenceFoliage.Clear();
                _referenceSettles.Clear();
                var profile = ProfileManager.CurrentProfile;
                bool gradient = profile.UseCircleOfTransparency && profile.CircleOfTransparencyType == 1;
                bool shader = scene._gpuWorld != null && gradient && Settings.GlobalSettings.CotGradientShader;
                _historyRefresh = shader != _historyShader || _historyCpu && shader;
                _historyShader = shader;
                _historyCpu = gradient && !shader;
            }

            public void EndFill(GameScene scene)
            {
                FinishReferenceOpacity(scene);
            }

            public void CaptureChunk(GameScene scene, MUOC.Game.Map.Chunk chunk)
            {
                int fresh = chunk.GpuSeenFrame == scene._drawFrame - 1 ? chunk.GpuFreshSteps : GPU_FADE_STEPS;
                if (scene._gpuSkipEnabled && scene._alphaChanged &&
                    (scene._gpuFullSteps == 1 || scene._gpuFullSteps == 0 && fresh == 1))
                    _referenceSettles.Add(chunk);
                ulong mergeCells = MUOC.Game.Map.TileWalk.MergeCells(chunk);
                for (int cell = 0; cell < 64; cell++)
                for (GameObject obj = MUOC.Game.Map.TileWalk.Open(chunk, cell, mergeCells, out var walk, out bool merged, out var list);
                     obj != null; obj = merged ? walk.Next() : list = list?.TNext)
                {
                    if (obj is not (Static or Multi or Item or Land or Mobile)) continue;
                    if (!_old.TryGetValue(obj, out var h) || h.Incarnation != obj.Incarnation)
                    {
                        if (h.Id != 0) _names.Remove(h.Id);
                        h = new History { Incarnation = obj.Incarnation };
                        if (obj is Land or Item { IsMulti: true }) h.Opacity.OldAlpha = h.Opacity.FadeAlpha = h.Opacity.Opacity = 255;
                    }
                    h.Last = scene._drawFrame;
                    _old[obj] = h;
                }
                CaptureReferenceSchedule(scene, chunk, fresh);
            }

            public void WalkTile(GameScene scene, GameObject first, int maxZ, MUOC.Game.Map.Chunk chunk, bool skipBaked, bool single, bool mergeTile)
            {
                // Observation only: never use this invocation/skip decision to select a static's expectation.
                bool referencePrepared = false;
                for (var obj = MUOC.Game.Map.TileWalk.StartTile(first, chunk, mergeTile, single, out var walk, out var list);
                     obj != null; obj = mergeTile ? walk.Next() : list = list?.TNext)
                {
                    if (_old.TryGetValue(obj, out var h))
                    {
                        referencePrepared |= h.Scheduled && h.ScheduleFrame == scene._drawFrame;
                        if (skipBaked && obj.InChunkMesh && obj is Land or Static) continue;
                        h.Walked = scene._drawFrame;
                        _old[obj] = h;
                    }
                }
                if (!referencePrepared)
                    WalkReferenceTile(scene, first, maxZ, chunk, skipBaked, single, mergeTile);
            }

            public void RecordFault(Exception ex)
            {
                // A failed readback map can retire the fence before TryReadCotProbe returns.
                // Keep expected samples only while their renderer still owns a pending probe.
                if (_renderer != null) _pending = _renderer.CotProbePending;
                _overflow++;
                if (_overflow <= 20)
                    Log.Warn($"[cot-gradient-check] switch={Settings.GlobalSettings.CotGradientShader} RAW checker-fault overflow={_overflow} {ex}");
            }

            public void Run(GameScene scene, GpuWorldRenderer gpu, Matrix matrix, WorldCamera cam, bool holding)
            {
                var world = gpu.World;
                if (world == null) return;
                if (_renderer != world.Renderer)
                {
                    _renderer = world.Renderer;
                    _pending = false;
                }
                bool collect = !_pending && !holding;
                if (_pending && world.Renderer.TryReadCotProbe(_rgba, out long generation, out int count))
                {
                    // TryReadCotProbe retired the fence even if validation below faults.
                    _pending = false;
                    if (generation != _generation) throw new InvalidOperationException("CoT checker generation lost");
                    ReadProbe(count, generation);
                    collect = !holding;
                }
                if (collect)
                {
                    _count = 0;
                    _probeSwitch = Settings.GlobalSettings.CotGradientShader;
                    _probeActive = scene.ShaderGradientActive;
                    _probeCamera = cam;
                    _probeUniforms = world.CotCheckUniforms;
                    _emittedGeneration = world.Frame;
                    _fillGeneration = scene._drawFrame;
                }
                _disk.Clear();
                foreach (uint gi in world.CotCheckTranslucent)
                {
                    if (_disk.TryGetValue(gi, out int copies)) { _disk[gi] = copies + 1; _duplicates++; }
                    else _disk.Add(gi, 1);
                }

                var profile = ProfileManager.CurrentProfile;
                bool gradient = profile.UseCircleOfTransparency && profile.CircleOfTransparencyType == 1;
                bool shader = gradient && Settings.GlobalSettings.CotGradientShader;
                Span<int> locals = stackalloc int[64];
                foreach (var chunk in scene._visibleChunks)
                {
                    _occurrences.Clear();
                    for (int x = 0; x < 8; x++)
                    for (int y = 0; y < 8; y++)
                    for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                    {
                        if (obj is not (Static or Multi)) continue;
                        ref StaticTiles data = ref (obj is Static st ? ref st.ItemData : ref ((Multi)obj).ItemData);
                        _old.TryGetValue(obj, out History h);
                        if (h.Id == 0 || h.Incarnation != obj.Incarnation)
                        {
                            if (h.Id != 0) _names.Remove(h.Id);
                            h.Id = ++_nextId;
                            h.Incarnation = obj.Incarnation;
                            // Reference + incarnation distinguishes coincident statics and reused chunks; Id persists across frames.
                            string stable = obj is Static identity ? $"chunkgen={chunk.CotLoadGeneration}/original={identity.MapStaticOrdinal}" : $"component={h.Id}/inc={h.Incarnation}";
                            _names[h.Id] = $"{stable} {obj.GetType().Name}#{h.Id}/inc{h.Incarnation} chunk={chunk.X},{chunk.Y} at={obj.X},{obj.Y},{obj.Z} g={obj.Graphic:X4}";
                        }
                        h.Last = scene._drawFrame;
                        if (obj is Static && obj.InChunkMesh && h.Scheduled && h.ScheduleFrame == scene._drawFrame && h.ScheduleChecked != scene._drawFrame)
                        {
                            h.ScheduleChecked = scene._drawFrame;
                            if (h.WalkRequired != (h.Walked == scene._drawFrame))
                                RecordFault(new InvalidOperationException($"CoT static walk participation: required={h.WalkRequired} walked={h.Walked == scene._drawFrame} delegated={h.Delegated} at={obj.X},{obj.Y},{obj.Z}"));
                        }
                        bool hidden = obj.Z >= scene._maxZ || scene._noDrawRoofs && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRoof(obj, data.IsRoof);
                        float sx = (obj.X - obj.Y) * 22 - scene._offset.X - 22;
                        float sy = (obj.X + obj.Y) * 22 - obj.Z * 4 - scene._offset.Y - 22;
                        bool eligible = !hidden && gradient && profile.CircleOfTransparencyRadius > 0
                            && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(obj, scene._world.Player.Z + 5);
                        byte scalar = eligible ? scene.GetGradientCotAlphaAt(sx, sy - 44) : (byte)255;
                        bool referenceBaked = CotReferenceBaked(obj, scene, h.Opacity.FadeAlpha);
                        bool walkAdmitted = h.Admitted == scene._drawFrame;
                        bool accepted = obj.AllowedToDraw && !obj.IsDestroyed && !data.IsInternal
                            && (walkAdmitted || referenceBaked && !hidden && CotReferenceBakedAdmission(obj, scene, sx, sy));
                        if (obj is Static stat && !obj.InChunkMesh)
                            accepted &= SeasonManager.IsVisible(Uo.Pack.GraphicKind.Static, stat.OriginalGraphic, scene._world.SeasonArt,
                                    IsFoliageVisibleAtSeason(ref data, scene._world.Season))
                                && StaticLikeOptionsVisible(false, data.IsMultiMovable, data.IsFoliage,
                                    stat.IsVegetation, MUOC.Game.ShardRules.StumpsTrees(profile), MUOC.Game.ShardRules.HidesVegetation(profile));
                        else if (obj is Multi multi)
                            accepted &= StaticLikeOptionsVisible(true, data.IsMultiMovable, data.IsFoliage,
                                multi.IsVegetation, MUOC.Game.ShardRules.StumpsTrees(profile), MUOC.Game.ShardRules.HidesVegetation(profile));
                        if (scene._vmRing && scene._vmWalk && !ViewMargin.InView((int)sx, (int)sy,
                            scene._viewMinPixel.X, scene._viewMinPixel.Y, scene._viewMaxPixel.X, scene._viewMaxPixel.Y))
                        {
                            // RingSkipsAt needs a current anchor, while skipped baked objects keep old positions.
                            accepted &= !scene.RingSkipsAt(obj, (int)sx, (int)sy);
                        }
                        bool oldCandidate = accepted && eligible;
                        _old[obj] = h;
                        if (!collect) continue;
                        bool referenceVisible = CotReferenceVisible(obj, sx, sy, scene._offset, cam, world.CotCheckUniforms,
                            out var bounds, out int mappedGraphic);
                        bool available = referenceVisible && (!referenceBaked || world.CotCheckChunkReady(chunk.X, chunk.Y))
                            && world.Pages.IsResident(Client.Game.UO.FileManager.Arts.PackSpriteEntries[mappedGraphic + 0x4000].Page);
                        bool expected = oldCandidate && referenceVisible && available && shader;
                        if (oldCandidate) { _candidates++; if (scalar < 255) _faded++; }

                        SpriteInstance instance = default;
                        bool emitted = false, force = false;
                        uint gi = uint.MaxValue;
                        if (gpu.CotCheckDraws.TryGetValue(obj, out var range))
                        {
                            var dynamic = gpu.DynamicInstances;
                            if (range.Start < 0 || range.End < range.Start || range.End > dynamic.Length)
                            {
                                _overflow++;
                                continue;
                            }
                            for (int n = range.Start; n < range.End; n++)
                            {
                                if (dynamic[n].Mode == HueMode.Shadow) continue;
                                instance = dynamic[n];
                                gi = world.CotCheckDynamicFirst + (uint)(dynamic.Length - 1 - n);
                                emitted = true;
                                _dynamic++;
                                break;
                            }
                        }
                        else if (obj is Static baked && !GpuBakeOmits(baked))
                        {
                            // GPU bakes trees/foliage too. Legacy's InChunkMesh does not identify the GPU draw path.
                            int matches = world.Chunks.FindObject(obj.X, obj.Y, true, obj.Z, baked.OriginalGraphic, out int slot, locals);
                            if (matches > 0)
                            {
                                uint key = BakeJob.ObjectKey((obj.Y & 7) * 8 + (obj.X & 7), true, obj.Z, baked.OriginalGraphic);
                                _occurrences.TryGetValue(key, out int occurrence);
                                _occurrences[key] = occurrence + 1;
                                if (occurrence < matches)
                                {
                                    gi = (uint)(world.Chunks.FirstInstance(slot) + locals[occurrence]);
                                    instance = world.CotCheckInstance(gi, out force);
                                    emitted = true;
                                    _baked++;
                                }
                            }
                        }
                        // Membership is from this generation's submitted table/list, not chunk residency.
                        byte submissionMask = emitted ? world.CotCheckSubmissionMask(gi) : (byte)0;
                        bool actualVisible = CotSelectionCheck.Visible(instance, submissionMask != 0,
                            cam.CenterX, cam.CenterY, cam.Zoom, cam.ViewportWidth, cam.ViewportHeight);
                        Vector2 anchor = Vector2.Transform(new Vector2(sx, sy - 44), matrix);
                        // Expected membership uses pack geometry, independently of the emitted instance.
                        bool overlap = bounds.SubmissionRectangle;
                        if (expected && overlap && emitted && !_disk.ContainsKey(gi)) _dropped++;
                        if (_count == _inputs.Length) { _overflow++; continue; }
                        _inputs[_count] = new CotProbeInput { Instance = instance, AnchorX = anchor.X, AnchorY = anchor.Y, PadX = force ? 1 : 0, PadY = emitted ? 1 : 0 };
                        _fragmentControl[_count] = false;
                        _actualVisible[_count] = actualVisible;
                        _submittedPassMask[_count] = submissionMask;
                        _expected[_count] = expected;
                        _expectedAlpha[_count] = scalar;
                        bool customOpacity = obj is Multi custom && (custom.State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT) != 0;
                        bool preview = obj is Multi piece && piece.IsHousePreview;
                        bool opacityOverride = customOpacity || preview;
                        byte referenceAlpha = customOpacity ? (byte)192 : CotReferenceOpacity(obj, scene, referenceBaked, eligible);
                        if (preview) referenceAlpha = (byte)((referenceAlpha + 1) / 2);
                        _compareAlpha[_count] = oldCandidate && referenceVisible && available && shader && !opacityOverride && !CotReferenceSpectral(obj, scene);
                        _contexts[_count] = new Context { Bounds = bounds,
                            OriginalGraphic = obj is Static original ? original.OriginalGraphic : obj.Graphic,
                            MappedGraphic = mappedGraphic, Opacity = referenceAlpha, FadeAlpha = h.Opacity.FadeAlpha, ObjectAlpha = obj.AlphaHue,
                            PrequeueAlpha = h.PrequeueAlpha, PrequeueReached = h.PrequeueFrame == scene._drawFrame,
                            PrequeueEligible = h.PrequeueEligible,
                            Admitted = accepted, Hidden = hidden, Force = force, Emitted = emitted,
                            ReferenceBaked = referenceBaked, Available = available, Instance = gi };
                        bool classicCircle = profile.UseCircleOfTransparency && profile.CircleOfTransparencyType != 1
                            && profile.CircleOfTransparencyRadius > 0 && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(obj, scene._world.Player.Z + 5)
                            && (obj is not Static || !data.IsFoliage && !MUOC.Game.Data.StaticFilters.IsTree(obj.Graphic, out _));
                        _expectedMask[_count] = CotSelectionCheck.ReferencePassMask(accepted && referenceVisible && available,
                            expected, bounds.SubmissionRectangle, referenceAlpha, opacityOverride, CotReferenceSpectral(obj, scene), classicCircle,
                            referenceBaked && data.IsTranslucent);
                        float dx = sx - scene._cotPlayerScreenPos.X, dy = sy - 44 - scene._cotPlayerScreenPos.Y;
                        float ratio = scene._cotRadiusSq > 0 ? (float)Math.Sqrt((dx * dx + dy * dy) / scene._cotRadiusSq) : 1;
                        float value = ratio * ratio * ratio * 255f;
                        _nearBoundary[_count] = Math.Abs(value - MathF.Round(value)) < 0.002f;
                        _ids[_count] = _names[h.Id];
                        _overlap[_count++] = overlap;
                    }
                }
                if (collect && _count < _inputs.Length)
                {
                    // A lit-land control catches light bytes being decoded as opacity/blend flags (also with the switch off).
                    _inputs[_count] = new CotProbeInput
                    {
                        Instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 44,
                            SpriteInstance.FlagLit | SpriteInstance.FlagZTest | SpriteInstance.FlagStretch), Light = 0xAAAAAAAAu }, PadX = 1, PadY = 1
                    };
                    _fragmentControl[_count] = false;
                    _compareAlpha[_count] = false;
                    _contexts[_count] = default;
                    _expected[_count] = false;
                    _actualVisible[_count] = true;
                    _submittedPassMask[_count] = 1;
                    _expectedMask[_count] = 1;
                    _expectedAlpha[_count] = 255;
                    _ids[_count++] = "lit-land-control";
                }
                if (collect && world.CotCheckUniforms.CotGradient != 0 && world.CotCheckUniforms.CotRadius > 0)
                    AddFragmentControls(world.CotCheckUniforms);
                if (collect && _count > 0)
                {
                    _generation++;
                    _pending = world.Renderer.SubmitCotProbe(_inputs.AsSpan(0, _count), world.CotCheckUniforms, _generation);
                }
                _frames++;
                long now = Time.Ticks;
                if (_reportAt == 0) _reportAt = now;
                if (now - _reportAt < 5000) return;
                Log.Info($"[cot-gradient-check] renderer=Gpu switch={Settings.GlobalSettings.CotGradientShader} active={scene.ShaderGradientActive} cot={profile.UseCircleOfTransparency} type={profile.CircleOfTransparencyType} radius={profile.CircleOfTransparencyRadius} " +
                    $"frames={_frames} candidates={_candidates} flags={_flags} intrinsic_flags={_intrinsicFlags} old_faded={_faded} flag_faded={_flagFaded} overlap={_overlaps} baked={_baked} dynamic={_dynamic} " +
                    $"raw_missing={_failures.Missing} raw_extra={_failures.Extra} policy_missing={_failures.Missing} policy_extra={_failures.Extra} policy_alias=RAW observations=probe_samples alpha_errors={_alphaErrors} boundary_rounding={_rounding} " +
                    $"pass_errors={_failures.Pass} fragment_errors={_failures.Fragment} duplicates={_duplicates} dropped={_dropped} overflow={_overflow} pending_generation={_generation}");
                _frames = _candidates = _flags = _faded = _flagFaded = _overlaps = _baked = _dynamic = 0;
                _failures.Reset();
                _intrinsicFlags = 0;
                _alphaErrors = _rounding = _duplicates = _dropped = _overflow = 0;
                _reportAt = now;
                // Histories follow object lifetimes, not visibility: an off-screen static keeps its production alpha.
                RetireHistory(scene._drawFrame);
            }

            private void RetireHistory(uint frame)
            {
                _retired.Clear();
                foreach (var pair in _old)
                    if (pair.Key.IsDestroyed || pair.Key.Incarnation != pair.Value.Incarnation)
                        _retired.Add(pair.Key);
                foreach (var obj in _retired)
                {
                    _names.Remove(_old[obj].Id);
                    _old.Remove(obj);
                }
                _retired.Clear();
            }
        }

        private byte GetGradientCotAlphaAt(float x, float y)
        {
            float dx = x - _cotPlayerScreenPos.X, dy = y - _cotPlayerScreenPos.Y;
            float distSq = dx * dx + dy * dy;
            if (_cotRadiusSq <= 0 || distSq >= _cotRadiusSq) return 255;
            float ratio = (float)Math.Sqrt(distSq / _cotRadiusSq);
            return (byte)(ratio * ratio * ratio * 255f);
        }
    }
}
#endif
