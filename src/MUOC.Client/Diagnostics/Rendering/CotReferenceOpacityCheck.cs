#if MUOC_DEVTOOLS
// Owned opacity/queue replay for MUOC_COT_GRADIENT_SHADER_CHECK; delete with cot_gradient_shader.
using System.Collections.Generic;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Game.Map;
using Microsoft.Xna.Framework;

namespace MUOC.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private readonly List<GameObject> _referenceFoliage = new();
            private readonly List<Chunk> _referenceSettles = new();
            private bool _previousShader, _previousRoofs;
            private int _previousMaxZ, _previousPlayerZ5;
            private Point _previousOffset;
            private Vector2 _previousCentre;
            private float _previousRadius;

            // Replay the reference schedule before production mutates alpha. Geometry, options and owned
            // histories decide each update, never DrawnFrame, submitted masks, AlphaHue or the foliage list.
            private void WalkReferenceTile(GameScene scene, GameObject first, int maxZ, Chunk chunk, bool skipBaked, bool single, bool mergeTile)
            {
                ulong tiles = ReferenceWalkTiles(scene, chunk);

                bool active = (tiles & (1UL << first.TileCell)) != 0;
                GameObject obj = TileWalk.StartTile(first, chunk, mergeTile, single, out var walk, out var list);
                for (; obj != null; obj = mergeTile ? walk.Next() : list = list?.TNext)
                {
                    if (obj is not (Static or Multi or Item or Land or Mobile)) continue;
                    if (!_old.TryGetValue(obj, out History h) || h.Incarnation != obj.Incarnation)
                    {
                        if (h.Id != 0) _names.Remove(h.Id);
                        h = new History { Incarnation = obj.Incarnation };
                        if (obj is Land or Item { IsMulti: true }) h.Opacity.OldAlpha = h.Opacity.FadeAlpha = h.Opacity.Opacity = 255;
                    }
                    h.Last = scene._drawFrame;
                    h.Snap = obj.AlphaSnap;
                    _old[obj] = h;
                    if (skipBaked && obj.InChunkMesh && obj is Land or Static) continue;
                    if (!active) continue;
                    int sx = (obj.X - obj.Y) * 22 - scene._offset.X - 22;
                    int sy = (obj.X + obj.Y) * 22 - obj.Z * 4 - scene._offset.Y - 22;
                    if (sx < scene._minPixel.X || sx > scene._maxPixel.X) { active = false; continue; }
                    if (!single && scene._vmRing && scene._vmWalk && !ViewMargin.InView(sx, sy,
                        scene._viewMinPixel.X, scene._viewMinPixel.Y, scene._viewMaxPixel.X, scene._viewMaxPixel.Y)
                        && ReferenceRingSkips(scene, obj, sx, sy, h.Opacity.FadeAlpha)) continue;

                    if (obj is Mobile)
                    {
                        if (obj.PriorityZ + Constants.DEFAULT_CHARACTER_HEIGHT > maxZ && !WalkMaxZ.On) active = false;
                        continue;
                    }
                    if (obj is Land land)
                    {
                        int topY = land.IsStretched ? sy + (land.Z - land.MinZ) * 4 : sy;
                        bool outside = topY < scene._minPixel.Y || sy > scene._maxPixel.Y;
                        if (obj.InChunkMesh && outside) continue;
                        if (obj.PriorityZ > maxZ) { active = false; continue; }
                        if (outside || !obj.InChunkMesh) continue;
                        byte before = h.Opacity.FadeAlpha;
                        h.Opacity.Advance(obj.Z > scene._maxGroundZ ? (byte)0 : (byte)255, scene._alphaChanged,
                            _snapAlphas || !ProfileManager.CurrentProfile.UseObjectsFading, _alphaStepSize,
                            false, false, false, 255, seedHidden: false);
                        _old[obj] = h;
                        bool changed = scene._alphaChanged
                            ? !_snapAlphas && ProfileManager.CurrentProfile.UseObjectsFading && before != 0
                            : before != 0;
                        if (obj.Z > scene._maxGroundZ && !changed) active = false;
                        continue;
                    }

                    ref StaticTiles data = ref ReferenceTileData(obj);
                    var profile = ProfileManager.CurrentProfile;
                    bool mesh = obj.InChunkMesh;
                    bool outsideY = sy < scene._minPixel.Y || sy > scene._maxPixel.Y;
                    if (mesh && outsideY || !mesh && (data.IsInternal && obj is not Item { IsCorpse: true }
                        || obj is Static or Item { IsMulti: false } && !MUOC.Game.Managers.SeasonManager.IsVisible(Uo.Pack.GraphicKind.Static,
                            MUOC.Game.Data.StaticRenderFacts.Original(obj), scene._world.SeasonArt, IsFoliageVisibleAtSeason(ref data, scene._world.Season)))) continue;

                    bool hidden = obj.Z >= scene._maxZ || scene._noDrawRoofs && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRoof(obj, data.IsRoof);
                    bool eligible = obj is Static or Multi && !hidden && profile.UseCircleOfTransparency
                        && profile.CircleOfTransparencyType == 1 && profile.CircleOfTransparencyRadius > 0
                        && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(obj, scene._world.Player.Z + 5);
                    byte target = hidden ? (byte)0 : data.IsTranslucent ? (byte)178 : (byte)255;
                    if (obj is Static or Multi && _previousShader && obj.Z < _previousMaxZ
                        && !(_previousRoofs && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRoof(obj, data.IsRoof)) && hidden && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(obj, _previousPlayerZ5))
                    {
                        float px = (obj.X - obj.Y) * 22 - _previousOffset.X - 22;
                        float py = (obj.X + obj.Y) * 22 - obj.Z * 4 - _previousOffset.Y - 66;
                        h.Opacity.FadeAlpha = ReferenceScalar(px, py, _previousCentre, _previousRadius);
                    }
                    bool snap = !mesh && h.Snap;
                    bool step = (scene._alphaChanged || snap) && (mesh || hidden || data.IsTranslucent || !(data.IsFoliage || IsReferenceGroupFoliage(scene,obj)));
                    bool immediate = snap || _snapAlphas || !profile.UseObjectsFading;
                    if (obj is Static or Multi && _historyRefresh && !hidden) h.Opacity.FadeAlpha = target;
                    byte beforeAlpha = h.Opacity.FadeAlpha;
                    h.Opacity.Advance(target, step, immediate,
                        _alphaStepSize, hidden, false, _historyShader, 255,
                        seedHidden: false);
                    _old[obj] = h;
                    bool alphaAllows = obj.Z >= scene._maxZ
                        ? step ? !immediate && beforeAlpha != 0 : beforeAlpha != 0
                        : !(hidden && h.Opacity.FadeAlpha == 0);
                    if (!alphaAllows || mesh && h.Opacity.FadeAlpha == 0) continue;

                    bool vegetation = obj is Static st ? st.IsVegetation : obj is Multi mt && mt.IsVegetation;
                    if (!mesh && (obj is Item
                        ? !data.IsMultiMovable && data.IsFoliage && MUOC.Game.ShardRules.StumpsTrees(profile)
                        : !StaticLikeOptionsVisible(obj is Multi, data.IsMultiMovable, data.IsFoliage,
                            vegetation, MUOC.Game.ShardRules.StumpsTrees(profile), MUOC.Game.ShardRules.HidesVegetation(profile)))) continue;
                    int top = obj.PriorityZ;
                    if (obj.AllowedToDraw) CalculateObjectHeight(ref top, ref data);
                    if (top > maxZ)
                    {
                        if (!mesh && !WalkMaxZ.On) active = false;
                        continue;
                    }
                    if (outsideY) continue;
                    if (!mesh && obj.Z < scene._maxZ && (data.IsFoliage || IsReferenceGroupFoliage(scene,obj)) && obj is not Item { IsCorpse: true })
                        _referenceFoliage.Add(obj);
                    byte scalar = eligible ? scene.GetGradientCotAlphaAt(sx, sy - 44) : (byte)255;
                    h.Opacity.Advance(target, false, false, _alphaStepSize, hidden, eligible, _historyShader, scalar, seedHidden: false);
                    // PushToRenderQueue sees CPU Gradient's scalar, or the shader path's raw fade.
                    // Foliage is collected even when that queue gate rejects it; EndFill advances it later.
                    h.PrequeueFrame = scene._drawFrame;
                    h.PrequeueAlpha = h.Opacity.FadeAlpha;
                    h.PrequeueEligible = _historyShader && eligible;
                    if (h.PrequeueAlpha != 0 || h.PrequeueEligible) h.Admitted = scene._drawFrame;
                    _old[obj] = h;
                }
            }

            private static ref StaticTiles ReferenceTileData(GameObject obj)
            {
                if (obj is Static st) return ref st.ItemData;
                if (obj is Multi multi) return ref multi.ItemData;
                var item = (Item)obj;
                return ref Client.Game.UO.FileManager.TileData.StaticData[item.IsMulti ? item.MultiGraphic : item.Graphic];
            }

            private void FinishReferenceOpacity(GameScene scene)
            {
                foreach (var chunk in _referenceSettles)
                for (int cell = 0; cell < 64; cell++)
                for (var obj = chunk.HeadAt(cell); obj != null; obj = obj.TNext)
                {
                    if (!obj.InChunkMesh || obj is not (Static or Land)) continue;
                    var h = _old[obj];
                    h.Opacity.FadeAlpha = obj is Land ? obj.Z > scene._maxGroundZ ? (byte)0 : (byte)255
                        : obj.Z >= scene._maxZ || scene._noDrawRoofs && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRoof(obj, ((Static)obj).ItemData.IsRoof)
                            ? (byte)0 : ((Static)obj).ItemData.IsTranslucent ? (byte)178 : (byte)255;
                    h.Opacity.Opacity = _historyShader && ReferenceEligible(scene, obj) ? (byte)255 : h.Opacity.FadeAlpha;
                    _old[obj] = h;
                }
                CollectReferenceFoliage(scene);
                if (scene._alphaChanged)
                foreach (var obj in _referenceFoliage)
                {
                    var h = _old[obj];
                    bool eligible = _historyShader && ReferenceEligible(scene, obj);
                    h.Opacity.FadeFoliage(h.FoliageStamp == scene.FoliageIndex ? (byte)76 : (byte)255,
                        _snapAlphas || !ProfileManager.CurrentProfile.UseObjectsFading, _alphaStepSize, eligible);
                    _old[obj] = h;
                }
                _previousShader = _historyShader;
                _previousMaxZ = scene._maxZ;
                _previousRoofs = scene._noDrawRoofs;
                _previousPlayerZ5 = scene._world.Player.Z + 5;
                _previousOffset = scene._offset;
                _previousCentre = scene._cotPlayerScreenPos;
                _previousRadius = ProfileManager.CurrentProfile.CircleOfTransparencyRadius;
            }

            private static bool ReferenceEligible(GameScene scene, GameObject obj)
            {
                var profile = ProfileManager.CurrentProfile;
                if (obj is not (Static or Multi) || obj.Z >= scene._maxZ || !profile.UseCircleOfTransparency
                    || profile.CircleOfTransparencyType != 1 || profile.CircleOfTransparencyRadius <= 0) return false;
                ref StaticTiles data = ref ReferenceTileData(obj);
                return !(scene._noDrawRoofs && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceRoof(obj, data.IsRoof)) && global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(obj, scene._world.Player.Z + 5);
            }

            private static bool ReferenceRingSkips(GameScene scene, GameObject obj, int sx, int sy, byte alpha)
            {
                if (obj is not Item { IsMulti: false, IsCorpse: false } item) return scene.RingSkipsAt(obj, sx, sy);
                ushort graphic = item.WorldDisplayedGraphicOf(item.Graphic);
                if (!Client.Game.UO.FileManager.Arts.TrySize(graphic + 0x4000, out int w, out int h)) return false;
                return ViewMargin.RingSkips(ViewMargin.ItemRingKind(alpha), sx, sy, obj.Z,
                    false, 0, 0, 0, 0, w, h, ViewMargin.MovingSlack,
                    scene._viewMinPixel.X, scene._viewMinPixel.Y, scene._viewMaxPixel.X, scene._viewMaxPixel.Y);
            }

            private static byte ReferenceScalar(float x, float y, Vector2 centre, float radius)
            {
                float dx = x - centre.X, dy = y - centre.Y;
                float distance = dx * dx + dy * dy;
                if (radius <= 0 || distance >= radius * radius) return 255;
                float ratio = (float)System.Math.Sqrt(distance / (radius * radius));
                return (byte)(ratio * ratio * ratio * 255);
            }
        }
    }
}
#endif
