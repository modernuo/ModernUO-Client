#if CUO_DEVTOOLS
// GPU fragment/readback half of the temporary CUO_COT_GRADIENT_SHADER_CHECK; delete with its switch.
using System;
using ClassicUO.Configuration;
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

            private void ReadProbe(int count, long generation)
            {
                    for (int n = 0; n < count; n++)
                    {
                        if (_fragmentControl[n])
                        {
                            // UNORM rounding of exact half bytes can choose either neighbour.
                            int tolerance = _expectedAlpha[n] == 0 ? 0 : 1;
                            for (int channel = 0; channel < 4; channel++)
                                if (Math.Abs(_rgba[n * 4 + channel] - _expectedAlpha[n]) > tolerance)
                                {
                                    _failures.Observe(false, false, 0, 0, true);
                                    if (_failures.TakeFragmentLog()) Log.Warn($"[cot-gradient-check] switch={Settings.GlobalSettings.CotGradientShader} fragment {_ids[n]} channel={channel} GPU={_rgba[n * 4 + channel]} expected={_expectedAlpha[n]}");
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
                            if (_failures.TakePassLog()) Log.Warn($"[cot-gradient-check] switch={Settings.GlobalSettings.CotGradientShader} passes {_ids[n]} generation={generation} GPU={actualMask} intrinsic={_rgba[n * 4 + 2]} submitted={_submittedPassMask[n]} expected={_expectedMask[n]}");
                        }
                        if (flag != _expected[n])
                        {
                            if (flag ? _failures.TakeExtraLog() : _failures.TakeMissingLog())
                                Log.Warn($"[cot-gradient-check] switch={Settings.GlobalSettings.CotGradientShader} RAW {(flag ? "extra" : "missing")} {_ids[n]} generation={generation}");
                        }
                        if (_expected[n] && _rgba[n * 4] != _expectedAlpha[n])
                        {
                            int delta = _rgba[n * 4] - _expectedAlpha[n];
                            if (Math.Abs(delta) == 1 && _nearBoundary[n]) _rounding++; else _alphaErrors++;
                            if (_rounding + _alphaErrors <= 20)
                                Log.Warn($"[cot-gradient-check] switch={Settings.GlobalSettings.CotGradientShader} anchor {_ids[n]} generation={generation} GPU={_rgba[n * 4]} old={_expectedAlpha[n]} delta={delta}");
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
            private static bool CotReferenceVisible(GameObject obj, float sx, float sy, Matrix matrix, WorldCamera cam, FrameUniforms uniforms, out bool disk)
            {
                disk = false;
                // Derive the old draw geometry from pack art, never from the submitted instance.
                if (obj is Multi ignored && ignored.IgnoredInRender) return false;
                var arts = Client.Game.UO.FileManager.Arts;
                ushort graphic = obj.Graphic;
                if (obj is Static) graphic = Static.DrawnGraphic(graphic, StaticFilters.IsTree(graphic, out _));
                ref var entry = ref arts.GetEntry(graphic + 0x4000);
                int index = graphic + entry.AnimOffset + 0x4000;
                if (!arts.Exists(index)) return false;
                ref readonly var art = ref arts.PackSpriteEntries[index];
                var trim = PackSprites.Trim(in art);
                int x = (int)sx, y = (int)sy;
                if (obj is Multi multi) multi.DrawPosition(ref x, ref y);
                Vector2 tl = Vector2.Transform(new Vector2(x - ((art.OrigW >> 1) - 22) + trim.X,
                    y - (art.OrigH - 44) + trim.Y), matrix);
                Vector2 br = Vector2.Transform(new Vector2(x - ((art.OrigW >> 1) - 22) + trim.X + trim.W,
                    y - (art.OrigH - 44) + trim.Y + trim.H), matrix);
                disk = tl.X <= uniforms.CotCenterX + uniforms.CotRadius && br.X >= uniforms.CotCenterX - uniforms.CotRadius
                    && tl.Y <= uniforms.CotCenterY + uniforms.CotRadius && br.Y >= uniforms.CotCenterY - uniforms.CotRadius;
                return trim.W > 0 && trim.H > 0 && tl.X < cam.ViewportX + cam.ViewportWidth
                    && tl.Y < cam.ViewportY + cam.ViewportHeight && br.X > cam.ViewportX && br.Y > cam.ViewportY;
            }
        }
    }
}
#endif
