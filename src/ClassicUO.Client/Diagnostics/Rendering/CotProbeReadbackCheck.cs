#if CUO_DEVTOOLS
// GPU fragment/readback half of the temporary CUO_COT_GRADIENT_SHADER_CHECK; delete with its switch.
using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Assets;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Render;
namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private const int FragmentPoints = 7;
            // Full-ulp float allowance over subtraction, length/division and the cubic's arithmetic.
            // Inputs are the uploaded floats: construction error is already in their coordinates.
            private const double FragmentError = 12 * (1.0 / 8388608) / (1 - 12 * (1.0 / 8388608));
            private static readonly string[] FragmentControlNames = MakeFragmentControlNames();
            private static string[] MakeFragmentControlNames()
            {
                var names = new string[6 * FragmentPoints];
                for (int n = 0; n < names.Length; n++) names[n] = $"fragment-control kind={n / (2 * FragmentPoints)} pass={n / FragmentPoints % 2} point={n % FragmentPoints}";
                return names;
            }

            private void AddFragmentControls(FrameUniforms u)
            {
                // Boundary ownership needs both passes from the same snapshot.
                if (_inputs.Length - _count < FragmentControlNames.Length) { _overflow++; return; }
                // Separate bounded controls from the intentionally uncertain boundary (last point).
                ReadOnlySpan<float> ratios = [0, 0.125f, 0.25f, 0.5f, 0.875f, 1.125f, 1];
                for (int kind = 0; kind < 3; kind++)
                for (int pass = 0; pass < 2; pass++)
                for (int point = 0; point < ratios.Length; point++)
                {
                    var instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 80, 0), Light = SpriteInstance.LightCot };
                    instance.Alpha = kind == 0 ? (byte)255 : kind == 1 ? (byte)128 : (byte)192;
                    if (kind == 1) instance.Light |= SpriteInstance.LightCotPreview;
                    if (kind == 2) instance.Light |= SpriteInstance.LightCotOverride;
                    float x = u.CotCenterX + u.CotRadius * ratios[point];
                    double ratio = Math.Abs((double)x - u.CotCenterX) / u.CotRadius;
                    if (!double.IsFinite(ratio) || u.CotRadius <= 0
                        || point < 5 && ratio >= 1 - FragmentError || point == 5 && ratio <= 1 + FragmentError)
                        throw new InvalidOperationException("CoT fragment controls cannot bracket the uploaded radius");
                    _inputs[_count] = new CotProbeInput { Instance = instance,
                        AnchorX = x, AnchorY = u.CotCenterY,
                        PadX = 1, PadY = 2 + pass };
                    double r = Math.Min(1, ratio);
                    int scalar = (int)(r * r * r * 255);
                    int alpha = kind == 2 ? 192 : kind == 1 ? (scalar + 1) / 2 : scalar;
                    bool covered = kind == 0 ? (pass == 0 ? ratio >= 1 : ratio < 1) : pass == 1;
                    _expectedAlpha[_count] = covered ? (byte)alpha : (byte)0;
                    _fragmentControl[_count] = true;
                    _ids[_count++] = FragmentControlNames[(kind * 2 + pass) * FragmentPoints + point];
                }
            }

            private bool FragmentMatches(int n, int channel)
            {
                ref readonly var p = ref _inputs[n];
                double ratio = Math.Abs((double)p.AnchorX - _probeUniforms.CotCenterX) / _probeUniforms.CotRadius;
                if ((p.Instance.Light & (SpriteInstance.LightCotPreview | SpriteInstance.LightCotOverride)) == 0
                    && Math.Abs(ratio - 1) <= FragmentError * Math.Max(1, ratio))
                {
                    // Only boundary ownership is uncertain: exactly one pass must produce 254..255.
                    // Keep the alternatives disjoint; a broad byte interval would accept a broken fade.
                    int peer = n + (p.PadY == 2 ? FragmentPoints : -FragmentPoints);
                    if ((uint)peer >= (uint)_count || !_fragmentControl[peer]
                        || _inputs[peer].AnchorX != p.AnchorX || _inputs[peer].AnchorY != p.AnchorY) return false;
                    byte value = _rgba[n * 4 + channel], other = _rgba[peer * 4 + channel];
                    // Alpha fixes one owner for all channels, rather than a different owner per channel.
                    return _rgba[n * 4 + 3] >= 254 ? value >= 254 && other == 0 : value == 0 && other >= 254;
                }
                // Nonzero UNORM rounding can choose either neighbour; discarded controls stay exact zero.
                int tolerance = _expectedAlpha[n] == 0 ? 0 : 1;
                return Math.Abs(_rgba[n * 4 + channel] - _expectedAlpha[n]) <= tolerance;
            }

            private void ReadProbe(int count, long generation)
            {
                    if (count != _count) throw new InvalidOperationException("CoT checker sample snapshot lost");
                    for (int n = 0; n < count; n++)
                    {
                        if (_fragmentControl[n])
                        {
                            for (int channel = 0; channel < 4; channel++)
                                if (!FragmentMatches(n, channel))
                                {
                                    _failures.Observe(false, false, 0, 0, true);
                                    if (_failures.TakeFragmentLog()) Log.Warn($"[cot-gradient-check] switch={_probeSwitch} fragment {_ids[n]} channel={channel} GPU={_rgba[n * 4 + channel]} expected={_expectedAlpha[n]}");
                                }
                            continue;
                        }
                        bool intrinsic = _rgba[n * 4 + 1] == 255;
                        if (intrinsic) _intrinsicFlags++;
                        bool flag = CotSelectionCheck.VisibleSelection(intrinsic, _actualVisible[n], _rgba[n * 4 + 2], _submittedPassMask[n], out byte actualMask);
                        _failures.Observe(_expected[n], flag, _expectedMask[n], actualMask, false);
                        if (flag) { _flags++; if (_rgba[n * 4] < 255) _flagFaded++; if (_overlap[n]) _overlaps++; }
                        if (actualMask != _expectedMask[n])
                        {
                            if (_failures.TakePassLog()) Log.Warn($"[cot-gradient-check] switch={_probeSwitch} passes {Detail(n, generation)} GPU={actualMask} intrinsic={_rgba[n * 4 + 2]} submitted={_submittedPassMask[n]} expected={_expectedMask[n]}");
                        }
                        if (flag != _expected[n])
                        {
                            if (flag ? _failures.TakeExtraLog() : _failures.TakeMissingLog())
                                Log.Warn($"[cot-gradient-check] switch={_probeSwitch} RAW {(flag ? "extra" : "missing")} {Detail(n, generation)} GPU={actualMask} intrinsic={_rgba[n * 4 + 2]} submitted={_submittedPassMask[n]} expected={_expectedMask[n]}");
                        }
                        if (_compareAlpha[n] && _rgba[n * 4] != _expectedAlpha[n])
                        {
                            int delta = _rgba[n * 4] - _expectedAlpha[n];
                            if (Math.Abs(delta) == 1 && _nearBoundary[n]) _rounding++; else _alphaErrors++;
                            if (_rounding + _alphaErrors <= 20)
                                Log.Warn($"[cot-gradient-check] switch={_probeSwitch} anchor {Detail(n, generation)} GPU={_rgba[n * 4]} old={_expectedAlpha[n]} delta={delta}");
                        }
                    }
            }
            private static bool CotReferenceSpectral(GameObject obj, GameScene scene)
            {
                var profile = ProfileManager.CurrentProfile;
                var player = scene._world.Player;
                bool highlighted = profile.HighlightGameObjects && SelectedObject.Object == obj;
                int distance = Math.Max(Math.Abs(obj.X - player.X), Math.Abs(obj.Y - player.Y));
                bool rangeTint = profile.NoColorObjectsOutOfRange && distance > scene._world.ClientViewRange;
                bool deathTint = player.IsDead && profile.EnableBlackWhiteEffect;
                return !highlighted && !rangeTint && !deathTint && (obj.Hue & 0x4000) != 0;
            }
            private string Detail(int n, long generation)
            {
                ref readonly var c = ref _contexts[n];
                ref readonly var i = ref _inputs[n].Instance;
                var b = c.Bounds;
                var u = _probeUniforms;
                return $"{_ids[n]} generation={generation} emitted_generation={_emittedGeneration} fill_generation={_fillGeneration} " +
                    $"original_graphic={c.OriginalGraphic:X4} mapped_graphic={c.MappedGraphic:X4} scalar_alpha={_expectedAlpha[n]} opacity={c.Opacity} fade_alpha={c.FadeAlpha} " +
                    $"prequeue_reached={c.PrequeueReached} prequeue_alpha={c.PrequeueAlpha} prequeue_eligible={c.PrequeueEligible} after_fill_opacity={c.Opacity} " +
                    $"object_alpha={c.ObjectAlpha} instance_alpha={i.Alpha} centre_alpha={_rgba[n * 4]} admitted={c.Admitted} hidden={c.Hidden} " +
                    $"expected_force={c.Hidden && c.Opacity != 0} force={c.Force} emitted={c.Emitted} instance={c.Instance} baked={c.ReferenceBaked} available={c.Available} " +
                    $"bounds={b.Left:R},{b.Top:R},{b.Right:R},{b.Bottom:R} snapped_center={b.CenterX:R},{b.CenterY:R} " +
                    $"submission_rect={b.CircleLeft},{b.CircleTop},{b.CircleRight},{b.CircleBottom} rectangle={b.SubmissionRectangle} " +
                    $"active={_probeActive} camera={_probeCamera.CenterX:R},{_probeCamera.CenterY:R},{_probeCamera.Zoom:R} " +
                    $"viewport={_probeCamera.ViewportX},{_probeCamera.ViewportY},{_probeCamera.ViewportWidth},{_probeCamera.ViewportHeight} " +
                    $"uniforms=camera:{u.CamPxX},{u.CamPxY},{u.CamFracX:R},{u.CamFracY:R}/scale:{u.ScaleX:R},{u.ScaleY:R}/" +
                    $"cot:{u.CotCenterX:R},{u.CotCenterY:R},{u.CotRadius:R},{u.CotZ},{u.CotGradient}/z:{u.MaxZ},{u.MaxGroundZ},{u.ZFlags}/" +
                    $"tint:{u.TintRow},{u.RangeTintRow}/water:{u.WaterScaleX:R},{u.WaterScaleY:R} " +
                    $"instance_bounds={i.X},{i.Y},{i.Width},{i.Height} flags={i.Flags} page={i.Page} light={i.Light:X8} corners={i.Corners:X8} " +
                    $"masks={_rgba[n * 4 + 2]}/{_submittedPassMask[n]}/{_expectedMask[n]}";
            }

            private byte CotReferenceOpacity(GameObject obj, GameScene scene, bool baked, bool eligible)
            {
                var history = _old[obj];
                // A delegated bake did not consume the walk's raw fade history this fill.
                // Its declared settled opacity comes from tiledata, then Gradient normalizes it.
                if (baked && obj.InChunkMesh && history.Scheduled && history.ScheduleFrame == scene._drawFrame && history.Delegated)
                    return _historyShader && eligible ? (byte)255 : ((Static)obj).ItemData.IsTranslucent ? (byte)178 : (byte)255;
                return history.Opacity.Opacity;
            }

            private bool CotReferenceBakedAdmission(GameObject obj, GameScene scene, float sx, float sy)
            {
                // Only meshed statics can bypass the walk. Baked geometry reaching the viewport
                // still gets hidden when its anchor misses the walk (including settled edge tiles).
                if (obj is not Static st || !obj.InChunkMesh || sx < scene._minPixel.X || sx > scene._maxPixel.X
                    || sy < scene._minPixel.Y || sy > scene._maxPixel.Y) return false;
                // Only the independently replayed schedule grants delegation, even when the real walk is absent.
                if (!_old.TryGetValue(obj, out var history) || !history.Scheduled || history.ScheduleFrame != scene._drawFrame || !history.Delegated) return false;
                int top = obj.PriorityZ;
                ref var data = ref st.ItemData;
                if (obj.AllowedToDraw && data.Height != 255)
                {
                    int height = data.Height;
                    if (height == 0 && !data.IsBackground && !data.IsSurface) height = 10;
                    if (data.IsBridge) height /= 2;
                    top += height;
                }
                return top <= GPU_WALK_MAX_Z;
            }

            private static bool CotReferenceBaked(GameObject obj, GameScene scene, byte opacity)
            {
                if (obj is not Static st || (st.Hue & 0x4000) != 0) return false;
                if (global::ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRequiresView(st)) return false;
                var profile = ProfileManager.CurrentProfile;
                int playerZ5 = scene._world.Player.Z + 5;
                int graphic = SeasonManager.GetSeasonGraphic(scene._world.Season, st.OriginalGraphic);
                if (st.Graphic != graphic) return false;
                var tileData = Client.Game.UO.FileManager.TileData.StaticData;
                if ((uint)graphic >= (uint)tileData.Length || !Uo.Pack.TileDraw.Static(tileData[graphic].PackFlags, false)) return false;
                if (!st.InChunkMesh && !CotSelectionCheck.ReferenceOpaqueSprite(opacity, CotReferenceSpectral(obj, scene),
                    StaticFilters.IsTree(st.Graphic, out _), st.ItemData.IsFoliage, global::ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(st, playerZ5))) return false;
                if (ClassicUO.Game.ShardRules.StumpsTrees(profile) && StaticFilters.IsTree(st.Graphic, out _)) return false;
                if (st.ItemData.IsAnimated && (profile.AnimatedWaterEffect && st.ItemData.IsWet
                    || ClassicUO.Game.Data.RenderAnimationPhase.For(st, st.Graphic).NeedsGpuReplacement)) return false;
                return true;
            }

            private static bool CotReferenceVisible(GameObject obj, float sx, float sy, Point offset,
                WorldCamera cam, FrameUniforms uniforms, out CotSelectionCheck.ReferenceBounds bounds, out int mappedGraphic)
            {
                bounds = default;
                mappedGraphic = obj.Graphic;
                if (obj is Multi ignored && ignored.IgnoredInRender) return false;
                var arts = Client.Game.UO.FileManager.Arts;
                ushort graphic = obj.Graphic;
                if (obj is Static) graphic = Static.DrawnGraphic(graphic, StaticFilters.IsTree(graphic, out _));
                ref var entry = ref arts.GetEntry(graphic + 0x4000);
                mappedGraphic = graphic + ClassicUO.Game.Data.RenderAnimationPhase.For(obj, graphic).Offset;
                int index = mappedGraphic + 0x4000;
                if (!arts.Exists(index)) return false;
                ref readonly var art = ref arts.PackSpriteEntries[index];
                var trim = PackSprites.Trim(in art);
                int x = (int)sx, y = (int)sy;
                if (obj is Multi multi) multi.DrawPosition(ref x, ref y);
                // Pack geometry in world pixels; the reference applies centre snapping itself.
                bounds = new CotSelectionCheck.ReferenceBounds(x + offset.X - ((art.OrigW >> 1) - 22) + trim.X,
                    y + offset.Y - (art.OrigH - 44) + trim.Y, trim.W, trim.H, cam, uniforms);
                return bounds.Visible;
            }
        }
    }
}
#endif
