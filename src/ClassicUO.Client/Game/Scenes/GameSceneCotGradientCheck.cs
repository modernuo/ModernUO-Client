// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private CotShadowCheck _cotShadow;

        private Action<WorldRenderer> _cotCheckSubmitted;
        private Matrix _cotCheckMatrix;
        private WorldCamera _cotCheckCamera;
        private bool _cotCheckHolding;

        private void OnCotGradientSubmitted(WorldRenderer world)
        {
            if (!ReferenceEquals(_gpuWorld?.World, world)) throw new InvalidOperationException("CoT checker world changed during submit");
            _cotShadow ??= new CotShadowCheck();
            _cotShadow.Run(this, _gpuWorld, _cotCheckMatrix, _cotCheckCamera, _cotCheckHolding);
        }

        // The oracle owns its alpha history. In particular it never reads the new path's AlphaHue as old state.
        private sealed class CotShadowCheck
        {
            private struct History { public uint Incarnation, Last; public byte Alpha; public int Id; }
            private readonly Dictionary<GameObject, History> _old = new();
            private readonly Dictionary<uint, int> _disk = new();
            private readonly Dictionary<uint, int> _occurrences = new();
            private readonly List<GameObject> _retired = new();
            private readonly CotProbeInput[] _inputs = new CotProbeInput[Uo.Render.Renderer.CotProbeCapacity];
            private readonly byte[] _rgba = new byte[Uo.Render.Renderer.CotProbeCapacity * 4];
            private readonly byte[] _expectedAlpha = new byte[Uo.Render.Renderer.CotProbeCapacity];
            private readonly byte[] _expectedMask = new byte[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _nearBoundary = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _fragmentControl = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _expected = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly bool[] _overlap = new bool[Uo.Render.Renderer.CotProbeCapacity];
            private readonly string[] _ids = new string[Uo.Render.Renderer.CotProbeCapacity];
            private readonly Dictionary<int, string> _names = new();
            private int _nextId, _count, _frames, _missing, _extra, _alphaErrors, _rounding, _overflow, _duplicates, _dropped;
            private long _generation, _reportAt;
            private bool _pending;
            private Uo.Render.Renderer _renderer;
            private int _passErrors;
            private int _candidates, _flags, _faded, _flagFaded, _overlaps, _baked, _dynamic;

            private static readonly string[] FragmentControlNames = MakeFragmentControlNames();
            private static string[] MakeFragmentControlNames()
            {
                var names = new string[36];
                for (int n = 0; n < names.Length; n++) names[n] = $"fragment-control kind={n / 12} pass={n / 6 % 2} point={n % 6}";
                return names;
            }

            private void AddFragmentControls(FrameUniforms u)
            {
                // Independent known cubic values: centre, quantized zero, low end, half radius, edge, exterior.
                ReadOnlySpan<float> ratios = [0, 0.125f, 0.25f, 0.5f, 1, 1.125f];
                ReadOnlySpan<byte> scalars = [0, 0, 3, 31, 255, 255];
                for (int kind = 0; kind < 3; kind++)
                for (int pass = 0; pass < 2; pass++)
                for (int point = 0; point < ratios.Length; point++)
                {
                    if (_count == _inputs.Length) { _overflow++; return; }
                    var instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 80, 0), Light = SpriteInstance.LightCot };
                    instance.Alpha = kind == 0 ? (byte)255 : kind == 1 ? (byte)128 : (byte)192;
                    if (kind == 1) instance.Light |= SpriteInstance.LightCotPreview;
                    if (kind == 2) instance.Light |= SpriteInstance.LightCotOverride;
                    _inputs[_count] = new CotProbeInput { Instance = instance,
                        AnchorX = u.CotCenterX + u.CotRadius * ratios[point], AnchorY = u.CotCenterY,
                        PadX = 1, PadY = 2 + pass };
                    int alpha = kind == 2 ? 192 : kind == 1 ? (scalars[point] + 1) / 2 : scalars[point];
                    bool covered = kind == 0 ? (pass == 0 ? ratios[point] >= 1 : ratios[point] < 1) : pass == 1;
                    _expectedAlpha[_count] = covered ? (byte)alpha : (byte)0;
                    _fragmentControl[_count] = true;
                    _ids[_count++] = FragmentControlNames[(kind * 2 + pass) * 6 + point];
                }
            }

            public void Run(GameScene scene, GpuWorldRenderer gpu, Matrix matrix, WorldCamera cam, bool holding)
            {
                var world = gpu.World;
                if (world == null) return;
                if (_renderer != world.Renderer)
                {
                    _renderer = world.Renderer;
                    _pending = false;
                    _old.Clear();
                    _names.Clear();
                }
                bool collect = !_pending && !holding;
                if (_pending && world.Renderer.TryReadCotProbe(_rgba, out long generation, out int count))
                {
                    if (generation != _generation) throw new InvalidOperationException("CoT checker generation lost");
                    for (int n = 0; n < count; n++)
                    {
                        if (_fragmentControl[n])
                        {
                            // UNORM rounding of exact half bytes can choose either neighbour.
                            int tolerance = _expectedAlpha[n] == 0 ? 0 : 1;
                            for (int channel = 0; channel < 4; channel++)
                                if (Math.Abs(_rgba[n * 4 + channel] - _expectedAlpha[n]) > tolerance)
                                {
                                    _passErrors++;
                                    if (_passErrors <= 20) Log.Warn($"[cot-gradient-check] fragment {_ids[n]} channel={channel} GPU={_rgba[n * 4 + channel]} expected={_expectedAlpha[n]}");
                                }
                            continue;
                        }
                        bool flag = _rgba[n * 4 + 1] == 255;
                        if (flag) { _flags++; if (_rgba[n * 4] < 255) _flagFaded++; if (_overlap[n]) _overlaps++; }
                        if (_rgba[n * 4 + 2] != _expectedMask[n])
                        {
                            _passErrors++;
                            if (_passErrors <= 20) Log.Warn($"[cot-gradient-check] passes {_ids[n]} generation={generation} GPU={_rgba[n * 4 + 2]} expected={_expectedMask[n]}");
                        }
                        if (flag != _expected[n])
                        {
                            if (flag) _extra++; else _missing++;
                            if (_missing + _extra <= 20)
                                Log.Warn($"[cot-gradient-check] RAW {(flag ? "extra" : "missing")} {_ids[n]} generation={generation}");
                        }
                        if (_expected[n] && _rgba[n * 4] != _expectedAlpha[n])
                        {
                            int delta = _rgba[n * 4] - _expectedAlpha[n];
                            if (Math.Abs(delta) == 1 && _nearBoundary[n]) _rounding++; else _alphaErrors++;
                            if (_rounding + _alphaErrors <= 20)
                                Log.Warn($"[cot-gradient-check] anchor {_ids[n]} generation={generation} GPU={_rgba[n * 4]} old={_expectedAlpha[n]} delta={delta}");
                        }
                    }
                    collect = !holding;
                    _pending = false;
                }
                if (collect) _count = 0;
                _disk.Clear();
                foreach (uint gi in world.CotCheckTranslucent)
                {
                    if (_disk.TryGetValue(gi, out int copies)) { _disk[gi] = copies + 1; _duplicates++; }
                    else _disk.Add(gi, 1);
                }

                var profile = ProfileManager.CurrentProfile;
                bool gradient = profile.UseCircleOfTransparency && profile.CircleOfTransparencyType == 1;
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
                            h = new History { Id = ++_nextId, Incarnation = obj.Incarnation };
                            // Reference + incarnation distinguishes coincident statics and reused chunks; Id persists across frames.
                            string stable = obj is Static identity ? $"chunkgen={chunk.CotLoadGeneration}/original={identity.MapStaticOrdinal}" : $"component={h.Id}/inc={h.Incarnation}";
                            _names[h.Id] = $"{stable} {obj.GetType().Name}#{h.Id}/inc{h.Incarnation} chunk={chunk.X},{chunk.Y} at={obj.X},{obj.Y},{obj.Z} g={obj.Graphic:X4}";
                        }
                        h.Last = scene._drawFrame;
                        bool hidden = obj.Z >= scene._maxZ || scene._noDrawRoofs && data.IsRoof;
                        if (scene._alphaChanged || obj.AlphaSnap)
                        {
                            byte target = hidden ? (byte)0 : data.IsTranslucent ? (byte)178 : (byte)255;
                            if (_snapAlphas || !profile.UseObjectsFading || obj.AlphaSnap) h.Alpha = target;
                            else if (h.Alpha < target) h.Alpha = (byte)Math.Min(target, h.Alpha + _alphaStepSize);
                            else if (h.Alpha > target) h.Alpha = (byte)Math.Max(target, h.Alpha - _alphaStepSize);
                        }
                        float sx = (obj.X - obj.Y) * 22 - scene._offset.X - 22;
                        float sy = (obj.X + obj.Y) * 22 - obj.Z * 4 - scene._offset.Y - 22;
                        int maxZ = obj.PriorityZ;
                        CalculateObjectHeight(ref maxZ, ref data);
                        bool accepted = obj.AllowedToDraw && !obj.IsDestroyed && !data.IsInternal
                            && sx >= scene._minPixel.X && sx <= scene._maxPixel.X && sy >= scene._minPixel.Y && sy <= scene._maxPixel.Y
                            && maxZ <= GPU_WALK_MAX_Z && !hidden;
                        if (obj is Static stat && !obj.InChunkMesh)
                            accepted &= IsFoliageVisibleAtSeason(ref data, scene._world.Season)
                                && StaticLikeOptionsVisible(false, data.IsMultiMovable, data.IsFoliage,
                                    stat.IsVegetation, profile.TreeToStumps, profile.HideVegetation);
                        else if (obj is Multi multi)
                            accepted &= StaticLikeOptionsVisible(true, data.IsMultiMovable, data.IsFoliage,
                                multi.IsVegetation, profile.TreeToStumps, profile.HideVegetation);
                        if (scene._vmRing && scene._vmWalk && !ViewMargin.InView((int)sx, (int)sy,
                            scene._viewMinPixel.X, scene._viewMinPixel.Y, scene._viewMaxPixel.X, scene._viewMaxPixel.Y))
                        {
                            // RingSkipsAt needs a current anchor, while skipped baked objects keep old positions.
                            accepted &= !scene.RingSkipsAt(obj, (int)sx, (int)sy);
                        }
                        if (obj.InChunkMesh && h.Alpha == 0) accepted = false;
                        bool oldCandidate = accepted && gradient && obj.TransparentTest(scene._world.Player.Z + 5);
                        byte scalar = oldCandidate ? scene.GetGradientCotAlphaAt(sx, sy - 44) : (byte)255;
                        if (oldCandidate) h.Alpha = scalar;
                        _old[obj] = h;
                        if (!collect) continue;
                        bool expected = oldCandidate && scene.GpuGradientActive && profile.CircleOfTransparencyRadius > 0;
                        if (oldCandidate) { _candidates++; if (scalar < 255) _faded++; }

                        SpriteInstance instance = default;
                        bool emitted = false, force = false;
                        uint gi = uint.MaxValue;
                        if (gpu.CotCheckDraws.TryGetValue(obj, out var range))
                        {
                            var dynamic = gpu.DynamicInstances;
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
                        Vector2 anchor = Vector2.Transform(new Vector2(sx, sy - 44), matrix);
                        var u = world.CotCheckUniforms;
                        // Rectangle overlap is intentionally wider than the old centre-faded set.
                        float cx = u.CotCenterX, cy = u.CotCenterY, r = u.CotRadius;
                        float left = (float)((instance.X - cam.CenterX) * cam.Zoom + cam.ViewportWidth * 0.5);
                        float top = (float)((instance.Y - cam.CenterY) * cam.Zoom + cam.ViewportHeight * 0.5);
                        bool overlap = emitted && left <= cx + r && left + instance.Width * cam.Zoom >= cx - r
                            && top <= cy + r && top + instance.Height * cam.Zoom >= cy - r;
                        bool listed = emitted && left <= cx + r && left + instance.Width * cam.Zoom >= cx - r
                            && top <= cy + r && top + instance.Height * cam.Zoom >= cy - r;
                        double nearestX = Math.Clamp(cx, left, left + instance.Width * cam.Zoom);
                        double nearestY = Math.Clamp(cy, top, top + instance.Height * cam.Zoom);
                        overlap = emitted && (nearestX - cx) * (nearestX - cx) + (nearestY - cy) * (nearestY - cy) < r * r;
                        if (expected && listed && emitted && !_disk.ContainsKey(gi)) _dropped++;
                        if (_count == _inputs.Length) { _overflow++; continue; }
                        _inputs[_count] = new CotProbeInput { Instance = instance, AnchorX = anchor.X, AnchorY = anchor.Y, PadX = force ? 1 : 0, PadY = emitted ? 1 : 0 };
                        _fragmentControl[_count] = false;
                        _expected[_count] = expected;
                        _expectedAlpha[_count] = scalar;
                        _expectedMask[_count] = emitted && instance.Alpha != 0 && !world.ZHidden(instance, force) ? (byte)CotGradient.PassMask(instance, expected) : (byte)0;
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
                    _expected[_count] = false;
                    _expectedMask[_count] = 1;
                    _expectedAlpha[_count] = 255;
                    _ids[_count++] = "lit-land-control";
                }
                if (collect && world.CotCheckUniforms.CotGradient != 0 && world.CotCheckUniforms.CotRadius > 0)
                    AddFragmentControls(world.CotCheckUniforms);
                if (collect && _count > 0)
                {
                    _generation = scene._drawFrame;
                    _pending = world.Renderer.SubmitCotProbe(_inputs.AsSpan(0, _count), world.CotCheckUniforms, _generation);
                }
                _frames++;
                long now = Time.Ticks;
                if (_reportAt == 0) _reportAt = now;
                if (now - _reportAt < 5000) return;
                Log.Info($"[cot-gradient-check] renderer=Gpu switch={Settings.GlobalSettings.CotGradientShader} active={scene.GpuGradientActive} cot={profile.UseCircleOfTransparency} type={profile.CircleOfTransparencyType} radius={profile.CircleOfTransparencyRadius} " +
                    $"frames={_frames} candidates={_candidates} flags={_flags} old_faded={_faded} flag_faded={_flagFaded} overlap={_overlaps} baked={_baked} dynamic={_dynamic} " +
                    $"raw_missing={_missing} raw_extra={_extra} policy_missing={_missing} policy_extra={_extra} alpha_errors={_alphaErrors} boundary_rounding={_rounding} " +
                    $"pass_errors={_passErrors} duplicates={_duplicates} dropped={_dropped} overflow={_overflow} pending_generation={_generation}");
                _frames = _candidates = _flags = _faded = _flagFaded = _overlaps = _baked = _dynamic = 0;
                _passErrors = _missing = _extra = _alphaErrors = _rounding = _duplicates = _dropped = _overflow = 0;
                _reportAt = now;
                // Bound history to recently visible identities; strings allocate only when a new incarnation enters.
                _retired.Clear();
                foreach (var pair in _old) if (scene._drawFrame - pair.Value.Last > 600) _retired.Add(pair.Key);
                foreach (var obj in _retired) { _names.Remove(_old[obj].Id); _old.Remove(obj); }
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
