// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System.Collections.Generic;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Renderer;
using MUOC.Utility;
using MUOC.Utility.Logging;
using Microsoft.Xna.Framework;
using System;
using System.Runtime.CompilerServices;

namespace MUOC.Game.Scenes
{
    internal partial class GameScene
    {
        private static GameObject[] _foliages = new GameObject[100];
        private static readonly TreeUnion[] _treeInfos =
        {
            new TreeUnion(0x0D45, 0x0D4C),
            new TreeUnion(0x0D5C, 0x0D62),
            new TreeUnion(0x0D73, 0x0D79),
            new TreeUnion(0x0D87, 0x0D8B),
            new TreeUnion(0x12BE, 0x12C7),
            new TreeUnion(0x0D4D, 0x0D53),
            new TreeUnion(0x0D63, 0x0D69),
            new TreeUnion(0x0D7A, 0x0D7F),
            new TreeUnion(0x0D8C, 0x0D90)
        };

        private sbyte _maxGroundZ;
        private int _maxZ;
        // view_margin: the walk's culling rectangle before the sprite margin grew it (_minPixel/_maxPixel are the grown one)
        private Vector2 _viewMinPixel, _viewMaxPixel;
        private bool _vmSprites;

        private Vector2 _minPixel,
            _maxPixel,
            _lastCamOffset;
        private bool _noDrawRoofs;
        private Point _offset,
            _maxTile,
            _minTile,
            _last_scaled_offset;
        private readonly MaxDrawZState _maxDrawZ = new MaxDrawZState();
        private uint _maxDrawZIncompleteSince;
        private int _foliageCount;
        private float _cotRadiusSq;
        private Vector2 _cotPlayerScreenPos;
        private bool _cotGradientMode;
        // cot_gradient_mesh_outside (Legacy only): meshed pieces outside the Gradient circle keep the chunk mesh
        private bool _cotMeshOutside;

        // The frame's circle of transparency inputs, read once before the walk.
        private void BeginCotFrame()
        {
            if (ProfileManager.CurrentProfile.UseCircleOfTransparency)
            {
                float r = ProfileManager.CurrentProfile.CircleOfTransparencyRadius;
                _cotRadiusSq = r * r;
                _cotPlayerScreenPos = _world.Player.GetScreenPosition();
                _cotGradientMode = ProfileManager.CurrentProfile.CircleOfTransparencyType == 1;
                _cotMeshOutside = _cotGradientMode && _gpuWorld == null && Settings.GlobalSettings.CotGradientMeshOutside;
            }
            else
            {
                _cotRadiusSq = 0;
                _cotGradientMode = false;
                _cotMeshOutside = false;
            }
        }

        private readonly RenderLists _renderLists = new();
        // bumped on every camera move (UpdateDrawPosition); a walked object whose GameObject.ScreenPositionGen equals it
        // was positioned with the current offset
        private int _screenPositionGen = 1;
        private readonly List<Map.Chunk> _visibleChunks = new();

        public sbyte FoliageIndex { get; private set; }

        public void UpdateMaxDrawZ(bool force = false)
        {
            Map.Map map = _world.Map;

            if (map == null)
            {
                return;
            }

            // kept while the player's x/y/z, DrawRoofs, the map and the chunks the decision read are unchanged
            // (MaxDrawZState): a teleport's first frame can come before the player's chunk loads, and that answer must not
            // be kept; a change in the decision's reach is recomputed once, here, before the draw
            bool wasIncomplete = _maxDrawZ.Missing > 0;
            int oldMaxZ = _maxDrawZ.MaxZ;

            if (!_maxDrawZ.Update(map, Client.Game.UO.FileManager.TileData.StaticData, _world.Player.X, _world.Player.Y,
                    _world.Player.Z, ProfileManager.CurrentProfile.DrawRoofs, force, Client.Game.UO.FileManager.Arts))
            {
                return;
            }

            _maxZ = _maxDrawZ.MaxZ;
            _maxGroundZ = _maxDrawZ.MaxGroundZ;
            _noDrawRoofs = _maxDrawZ.NoDrawRoofs;

            if (wasIncomplete)
            {
                if (_maxDrawZ.Missing == 0)
                {
                    Log.Trace($"[maxz] the chunks the decision reads loaded {Time.Ticks - _maxDrawZIncompleteSince} ms after it first ran without them: max Z {oldMaxZ} -> {_maxZ}, roofs {(_noDrawRoofs ? "hidden" : "drawn")}");
                }
            }
            else if (_maxDrawZ.Missing > 0)
            {
                _maxDrawZIncompleteSince = Time.Ticks;
            }
        }

        private void IsFoliageUnion(ushort graphic, int x, int y, int z)
        {
            for (int i = 0; i < _treeInfos.Length; i++)
            {
                ref TreeUnion info = ref _treeInfos[i];

                if (info.Start <= graphic && graphic <= info.End)
                {
                    while (graphic > info.Start)
                    {
                        graphic--;
                        x--;
                        y++;
                    }

                    for (graphic = info.Start; graphic <= info.End; graphic++, x++, y--)
                    {
                        ApplyFoliageTransparency(graphic, x, y, z);
                    }

                    break;
                }
            }
        }

        private void ApplyFoliageTransparency(ushort graphic, int x, int y, int z)
        {
            GameObject obj = _world.Map.OpenTile(x, y, true, out TileReader reader);

            for (; obj != null; obj = reader.Next())
            {
                ushort testGraphic = obj.Graphic;

                if (testGraphic == graphic && obj.Z == z)
                {
                    if (_gpuItemCheckSame && _gpuItemPass == 1)
                    {
                        GpuProbeFoliageStamp(obj);
                    }

                    obj.FoliageIndex = FoliageIndex;
                }
            }
        }

        private void UpdateObjectHandles(Entity obj, bool useObjectHandles)
        {
            if (useObjectHandles && NameOverHeadManager.IsAllowed(obj, _handlesTypeAllowed, _handlesPlayerIsGargoyle))
            {
                if (obj.ObjectHandlesStatus != ObjectHandlesStatus.CLOSED)
                {
                    if (obj.ObjectHandlesStatus == ObjectHandlesStatus.NONE)
                    {
                        obj.ObjectHandlesStatus = ObjectHandlesStatus.OPEN;

                        // W5: World.Update turns OPEN into the name gump; items are only updated when listed
                        if (obj is Item handleItem)
                        {
                            _world.QueueItemUpdate(handleItem);
                        }
                        else if (obj is Mobile handleMobile)
                        {
                            // E4: the mobile's clock must report the pending Update
                            _world.Ecs.PushClock(handleMobile);
                        }
                    }

                    obj.UpdateTextCoordsV();
                }
            }
            else if (obj.ObjectHandlesStatus != ObjectHandlesStatus.NONE)
            {
                obj.ObjectHandlesStatus = ObjectHandlesStatus.NONE;
                obj.UpdateTextCoordsV();
            }
        }

        private void CheckIfBehindATree(
            GameObject obj,
            ref StaticTiles itemData
        )
        {
            if (obj.Z < _maxZ && IsRenderFoliage(obj,itemData.IsFoliage))
            {
                FrameStats.Inc(FrameCounter.Foliage);
                FramePhase bucket = FrameStats.Enter(FramePhase.WalkFoliage);

                if (obj.FoliageIndex != FoliageIndex)
                {
                    sbyte index = 0;

                    bool check = _world.Player.X <= obj.X && _world.Player.Y <= obj.Y;

                    if (!check)
                    {
                        check = _world.Player.Y <= obj.Y && _world.Player.X <= obj.X + 1;

                        if (!check)
                        {
                            check = _world.Player.X <= obj.X && _world.Player.Y <= obj.Y + 1;
                        }
                    }

                    if (check)
                    {
                        var rect = Client.Game.UO.Arts.GetRealArtBounds(obj.Graphic);

                        rect.X = obj.RealScreenPosition.X - (rect.Width >> 1) + rect.X;
                        rect.Y = obj.RealScreenPosition.Y - rect.Height + rect.Y;

                        check = Exstentions.InRect(ref rect, ref _rectanglePlayer);

                        if (check)
                        {
                            index = FoliageIndex;
                            if (!ApplyRenderFoliageGroup(obj)) IsFoliageUnion(obj.Graphic, obj.X, obj.Y, obj.Z);
                        }
                    }

                    if (_gpuItemCheckSame && _gpuItemPass == 1)
                    {
                        GpuProbeFoliageStamp(obj);
                    }

                    obj.FoliageIndex = index;
                }

                if (_foliageCount >= _foliages.Length)
                {
                    int newsize = _foliages.Length + 50;
                    Array.Resize(ref _foliages, newsize);
                }

                _foliages[_foliageCount++] = obj;
                FrameStats.Enter(bucket);
            }
        }

        private bool ProcessAlpha(
            GameObject obj,
            ref readonly StaticTiles itemData,
            out bool allowSelection
        )
        {
            if (_gradientAlphaTransition) CotGradientBeforeAlpha(obj, itemData);
            allowSelection = true;
            // mobile_fade_in off: a created mobile's first walk puts it at its target alpha at once (MobileFadeIn)
            bool snap = obj.AlphaSnap;
            bool step = _alphaChanged || snap;
            obj.AlphaSnap = false;

            if (obj.Z >= _maxZ)
            {
                bool changed;

                if (step)
                {
                    changed = CalculateAlpha(ref obj.AlphaHue, 0, snap);
                }
                else
                {
                    changed = obj.AlphaHue != 0;
                }

                if (!changed)
                {
                    return false;
                }
            }
            else if (_noDrawRoofs && RenderRoofFacts.IsRoof(obj, itemData.IsRoof))
            {
                if (step)
                {
                    if (!CalculateAlpha(ref obj.AlphaHue, 0, snap))
                    {
                        return false;
                    }
                }

                return obj.AlphaHue != 0;
            }
            else if (itemData.IsTranslucent)
            {
                if (step)
                {
                    CalculateAlpha(ref obj.AlphaHue, 178, snap);
                }
            }
            else if (step && obj.AlphaHue != 0xFF && !IsRenderFoliage(obj,itemData.IsFoliage))
            {
                CalculateAlpha(ref obj.AlphaHue, 0xFF, snap);
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte GetGradientCotAlpha(GameObject obj)
        {
            float dx = obj.RealScreenPosition.X - _cotPlayerScreenPos.X;
            float dy = (obj.RealScreenPosition.Y - 44) - _cotPlayerScreenPos.Y;
            float distSq = dx * dx + dy * dy;

            if (distSq >= _cotRadiusSq)
                return 0xFF;

            float ratio = (float)Math.Sqrt(distSq / _cotRadiusSq);
            return (byte)(ratio * ratio * ratio * 255f);
        }

        // set by FillGameObjectList while the world settle gate holds: fades complete at once
        private static bool _snapAlphas;
        private static int _alphaStepSize = 25;
        // visual-due tracking: the last fade step moved an alpha, so the next step (at _alphaTimer) is a visual change
        private static bool _alphaMoved;

        internal static int FadeSteps(long now, ref long next, bool displayPaced)
        {
            if (now <= next) return 0;
            long steps = displayPaced && next != 0 ? (now - next) / Constants.ALPHA_TIME + 1 : 1;
            next = displayPaced && next != 0 ? next + steps * Constants.ALPHA_TIME : now + Constants.ALPHA_TIME;
            // Eleven steps already traverse the full byte range. Bound work after stalls or a long pause.
            return (int)Math.Min(11, steps);
        }

        internal static bool CalculateAlpha(ref byte alphaHue, int maxAlpha, bool snap = false)
        {
            if (
                snap
                || _snapAlphas
                || ProfileManager.CurrentProfile != null
                && !ProfileManager.CurrentProfile.UseObjectsFading
            )
            {
                if (_gpuItemCheckSame && alphaHue != maxAlpha)
                {
                    _gpuAlphaSteps++;
                }

                alphaHue = (byte)maxAlpha;

                return maxAlpha != 0;
            }

            bool result = false;

            int alpha = alphaHue;

            if (alpha > maxAlpha)
            {
                alpha -= _alphaStepSize;

                if (alpha < maxAlpha)
                {
                    alpha = maxAlpha;
                }

                result = true;
            }
            else if (alpha < maxAlpha)
            {
                alpha += _alphaStepSize;

                if (alpha > maxAlpha)
                {
                    alpha = maxAlpha;
                }

                result = true;
            }

            alphaHue = (byte)alpha;
            _alphaMoved |= result;

            if (_gpuItemCheckSame && result)
            {
                _gpuAlphaSteps++;
            }

            return result;
        }

        // clip-1 (walk_maxz_continue, WalkMaxZ): an unmeshed object over the walk's max Z. True: it ends the tile's walk (the
        // old rule, which also dropped the lower objects after it in PriorityZ order); false: only it is skipped.
        // MUOC_WALK_MAXZ_CHECK notes the objects behind the cut. Out of line: rare.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool MaxZCut(GameObject obj, int topZ, TileListObject list, bool merged, in TileWalk walk, int maxZ)
        {
#if MUOC_DEVTOOLS
            if (WalkMaxZ.Check)
            {
                WalkMaxZ.NoteCut(obj, topZ, list?.TNext, merged, walk, maxZ);
            }
#endif
            return WalkMaxZ.EndsWalk();
        }

        internal static byte CalculateObjectHeight(ref int maxObjectZ, ref StaticTiles itemData)
        {
            if (
                itemData.Height != 0xFF /*&& itemData.Flags != 0*/
            )
            {
                byte height = itemData.Height;

                if (itemData.Height == 0)
                {
                    if (!itemData.IsBackground && !itemData.IsSurface)
                    {
                        height = 10;
                    }
                }

                if ((itemData.Flags & TileFlag.Bridge) != 0)
                {
                    height /= 2;
                }

                maxObjectZ += height;

                return height;
            }

            return 0xFF;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsFoliageVisibleAtSeason(ref StaticTiles itemData, Season season)
        {
            return !(itemData.IsFoliage && !itemData.IsMultiMovable && season >= Season.Winter);
        }

        // What "Hide vegetation" hides is decided here, for statics and multi pieces only (ChunkMesh and the Gpu bake leave
        // out the same ones). Items on the ground with a plant's graphic stay visible and pickable, as in ClassicUO: the
        // server put them there on purpose.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool StaticLikeOptionsVisible(bool isMulti, bool movable, bool foliage, bool vegetation,
            bool treeToStumps, bool hideVegetation)
            => !((!isMulti || !movable) && foliage && treeToStumps)
                && !(!movable && vegetation && hideVegetation);

        private bool HasSurfaceOverhead(Mobile mob)
        {
            if (
                mob.Serial == _world.Player.Serial /* || _maxZ == _maxGroundZ*/
            )
            {
                return false;
            }

            if (mob._surfaceOverheadCacheX == mob.X && mob._surfaceOverheadCacheY == mob.Y && mob._surfaceOverheadCacheMaxZ == _maxZ)
            {
                return mob._surfaceOverheadCache;
            }

            bool found = false;

            for (int y = -1; y <= 2; ++y)
            {
                for (int x = -1; x <= 2; ++x)
                {
                    TileListObject tile = _world.Map.GetTile(mob.X + x, mob.Y + y);

                    found = false;

                    while (tile != null)
                    {
                        var next = tile.TNext;

                        if (tile.Z > mob.Z && (tile is Static || tile is Multi))
                        {
                            ref var itemData = ref Client.Game.UO.FileManager.TileData.StaticData[tile.Graphic];

                            if (itemData.IsNoShoot || itemData.IsWindow)
                            {
                                if (_maxZ - tile.Z + 5 >= tile.Z - mob.Z)
                                {
                                    found = true;

                                    break;
                                }
                            }
                        }

                        tile = next;
                    }

                    if (!found)
                    {
                        break;
                    }
                }

                if (!found)
                {
                    break;
                }
            }

            mob._surfaceOverheadCacheX = (ushort)mob.X;
            mob._surfaceOverheadCacheY = (ushort)mob.Y;
            mob._surfaceOverheadCacheMaxZ = _maxZ;
            mob._surfaceOverheadCache = found;

            return found;
        }

        // Returns: 0 = break (handled), 1 = continue (skip), 2 = return retValue from AddTileToRenderList
        private int ProcessStaticLikeTail<TTraversal>(
            GameObject obj,
            ref StaticTiles itemData,
            bool allowSelection,
            int screenY,
            ref int maxObjectZ,
            int maxZ,
            out bool retValue,
            ChunkMesh mesh
        ) where TTraversal : struct
        {
            retValue = false;

            byte height = 0;

            if (obj.AllowedToDraw)
            {
                height = CalculateObjectHeight(ref maxObjectZ, ref itemData);
            }

            if (maxObjectZ > maxZ)
            {
                retValue = itemData.Height != 0 && maxObjectZ - maxZ < height;
                return 2;
            }

            if (screenY < _minPixel.Y || screenY > _maxPixel.Y)
            {
                _walkCullY++;
                return 1;
            }
#if MUOC_DEVTOOLS
            if (typeof(TTraversal) == typeof(DiagnosticTraversal) && DeviceFixture.ForcedFade(obj))
            {
                obj.AlphaHue = 178;
                obj.InChunkMesh = false;
                PushToRenderQueue(obj, true, allowSelection);
                return 0;
            }
#endif

            // If in chunk mesh, mark visible instead of adding to render list. Unreachable for meshed objects: the walk's
            // InChunkMesh fast path handles them all (cot_gradient_mesh_outside is applied there only).
            if (obj.InChunkMesh && obj.MeshSpriteIndex >= 0)
            {
                System.Diagnostics.Debug.Assert(false, "meshed object in ProcessStaticLikeTail");
                bool cot = ProfileManager.CurrentProfile.UseCircleOfTransparency
                    && obj.TransparentTest(_world.Player.Z + 5);

                // Objects above _maxZ (or hidden roofs) are fading out via ProcessAlpha:
                // gradient CoT must not overwrite that alpha or they never disappear.
                bool fadingOut = obj.Z >= _maxZ || (_noDrawRoofs && RenderRoofFacts.IsRoof(obj, itemData.IsRoof));

                if (cot && _cotGradientMode && !ShaderGradientActive && !fadingOut)
                {
                    obj.AlphaHue = GetGradientCotAlpha(obj);
                    if (obj.AlphaHue > 0)
                        PushToRenderQueue(obj, true, allowSelection);
                    return 0;
                }

                if (UseAuthoredShadowView(obj)) _renderLists.AddMeshShadow((Static)obj);
                obj.DrawnFrame = _drawFrame;
                bool culled = false;

                if (_gpuWorld != null)
                {
                    GpuOnDrawn(obj);
                }
                else if (!(culled = MarginCulled(obj, mesh.Statics)))
                {
                    FramePhase bucket = FrameStats.Enter(FramePhase.WalkOverride);
                    mesh.Statics.SetVisible(obj.MeshSpriteIndex, obj.AlphaHue, cot);
                    ApplyMeshHue(obj, mesh.Statics);
                    FrameStats.Enter(bucket);
                }

                if (!culled && allowSelection && !(cot && IsMouseInsideCotCircle()) && obj.AllowedToDraw && CheckMouseSelectionTimed(obj))
                {
                    PickDrawnOrder.Pick(obj);
                }
                return 0;
            }

            CheckIfBehindATree(obj, ref itemData);

            // The same with the shader's circle: on the transparent list, its alpha comes from the shader.
            if (ShaderGradientActive && _gpuWorld == null && ShaderGradientEligible(obj))
            {
                PushToRenderQueue(obj, true, allowSelection);
                return 0;
            }

            // Gradient CoT for non-mesh objects (trees, foliage, animated statics).
            // Skip objects fading out via ProcessAlpha (above _maxZ / hidden roofs),
            // otherwise the gradient alpha overwrites the fade and they never disappear.
            if (_cotGradientMode && !ShaderGradientActive && ProfileManager.CurrentProfile.UseCircleOfTransparency
                && obj.Z < _maxZ && !(_noDrawRoofs && RenderRoofFacts.IsRoof(obj, itemData.IsRoof))
                && obj.TransparentTest(_world.Player.Z + 5))
            {
                obj.AlphaHue = GetGradientCotAlpha(obj);
                if (obj.AlphaHue > 0)
                    PushToRenderQueue(obj, true, allowSelection);
                return 0;
            }

            // Keep canonical whole-object submission order; caster facts only change shadow emission.
            // hacky way to render shadows without z-fight
            bool isShadow =
                ProfileManager.CurrentProfile.ShadowsEnabled
                && ProfileManager.CurrentProfile.ShadowsStatics
                && (
                    StaticFilters.IsTree(StaticRenderFacts.Original(obj), obj.Graphic, out _)
                    || itemData.IsFoliage
                    || StaticFilters.IsRock(StaticRenderFacts.Original(obj), obj.Graphic)
                );

            PushToRenderQueue(obj, isShadow || _floorsFaint && _gpuWorld == null && CircleFades(obj) && FaintFloorInCircle(obj), allowSelection);
            return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ApplyMeshHue(GameObject obj, MeshLayer layer)
        {
            ushort objHue = obj.Hue;
            var source = new SceneMeshHue(this, obj, objHue);

            // mesh_hue_on_change: the sprite keeps its vertex hue while the frame-wide inputs (epoch) and the object's graphic
            // (partial-hue flag; a season swap changes it in place) and hue are those it was computed from
            MeshHueEpoch.Apply(layer, obj.MeshSpriteIndex, _meshHueEpoch.Epoch, obj.Graphic, objHue, ref source);
        }

        private readonly struct SceneMeshHue : IMeshHueSource
        {
            private readonly GameScene _scene;
            private readonly GameObject _obj;
            private readonly ushort _hue;

            public SceneMeshHue(GameScene scene, GameObject obj, ushort hue)
            {
                _scene = scene;
                _obj = obj;
                _hue = hue;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void HueOf(out float hueX, out float hueY) => _scene.MeshHueOf(_obj, _hue, out hueX, out hueY);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void MeshHueOf(GameObject obj, int hue, out float hueX, out float hueY)
        {
            var profile = ProfileManager.CurrentProfile;
            bool partial = false;

            if (profile.NoColorObjectsOutOfRange && obj.Distance > _world.ClientViewRange)
            {
                hue = Constants.OUT_RANGE_COLOR;
            }
            else if (_world.Player.IsDead && profile.EnableBlackWhiteEffect)
            {
                hue = Constants.DEAD_RANGE_COLOR;
            }
            else if (obj is Static s)
            {
                partial = s.ItemData.IsPartialHue;
            }
            else if (obj is Multi m)
            {
                partial = m.ItemData.IsPartialHue;
            }

            // Land.Draw uses its own translation, including the stretched-land shader modes.
            if (obj is not Land)
            {
                Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, partial, 1f);
                hueX = hueVec.X;
                hueY = hueVec.Y;
            }
            else if (hue != 0)
            {
                hueX = hue - 1;
                if (obj is Land land && land.IsStretched)
                    hueY = ShaderHueTranslator.SHADER_LAND_HUED;
                else
                    hueY = partial ? ShaderHueTranslator.SHADER_PARTIAL_HUED : ShaderHueTranslator.SHADER_HUED;
            }
            else
            {
                hueX = 0;
                if (obj is Land land && land.IsStretched)
                    hueY = ShaderHueTranslator.SHADER_LAND;
                else
                    hueY = ShaderHueTranslator.SHADER_NONE;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsMouseInsideCotCircle()
        {
            if (_cotRadiusSq <= 0)
                return false;
            float dx = SelectedObject.TranslatedMousePositionByViewport.X - _cotPlayerScreenPos.X;
            float dy = SelectedObject.TranslatedMousePositionByViewport.Y - _cotPlayerScreenPos.Y;
            return (dx * dx + dy * dy) < _cotRadiusSq;
        }

        // CheckMouseSelection with FrameStats' pick counter (a plain static, added once per frame by FlushWalkCounters) and
        // detail bucket (out of line: the walk runs this ~40,000 times a frame at the 4K zoom-out)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CheckMouseSelectionTimed(GameObject obj)
        {
            // the mouse is not over the world this frame (PickSkip)
            if (PickSkip.Off)
            {
                return false;
            }

            if (FrameStats.Detail)
            {
                return CheckMouseSelectionDetail(obj);
            }

            _walkPickTests++;

            return obj.CheckMouseSelection();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CheckMouseSelectionDetail(GameObject obj)
        {
            _walkPickTests++;
            FramePhase bucket = FrameStats.Enter(FramePhase.WalkPick);
            bool hit = obj.CheckMouseSelection();
            FrameStats.Enter(bucket);

            return hit;
        }

        // The walk's counters, added to FrameStats once per frame (FlushWalkCounters at the end of FillGameObjectList)
        // instead of a FrameStats.Inc per object: objects walked (this scene's) and pick tests (static: TrySelectObject is)
        private int _walkObjects;
        private static int _walkPickTests;
        // walked objects culled by their anchor's y (FrameStats cull_y; zband)
        private int _walkCullY;

        private void FlushWalkCounters()
        {
            if (FrameStats.On)
            {
                FrameStats.Add(FrameCounter.Objects, _walkObjects);
                FrameStats.Add(FrameCounter.PickTests, _walkPickTests);
                FrameStats.Add(FrameCounter.CullY, _walkCullY);
            }

            _walkObjects = 0;
            _walkCullY = 0;
            _walkPickTests = 0;
#if MUOC_DEVTOOLS
            PickDrawnOrder.EndWalk();
#endif
            PickDrawnOrder.ResolveFloor();
            FlushMarginCull();
            FlushMarginWalk();
            FlushMarginBody();
#if MUOC_DEVTOOLS
            WalkMaxZ.FrameEnd(_drawFrame);
#endif
        }

        // MUOC_PREP_CHECK: a kept RealScreenPosition must equal a fresh one. Out of line: with this string formatting in
        // AddTileToRenderList's body NativeAOT zeroed 432 bytes of stack and spilled the walk's locals on each of its
        // ~92,000 calls a frame at the 4K zoom-out, 0.4 ms of Legacy world prepare
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PrepCheckKeptPosition(GameObject obj)
        {
            PrepCheck.PositionsKept++;

            if (obj.RealScreenPosition.X != ((obj.X - obj.Y) * 22) - _offset.X - 22 || obj.RealScreenPosition.Y != ((obj.X + obj.Y) * 22 - (obj.Z << 2)) - _offset.Y - 22)
            {
                PrepCheck.PositionsWrong++;
                PrepCheck.Sample ??= $"{obj.GetType().Name} {obj.X},{obj.Y},{obj.Z} at {obj.RealScreenPosition}";
            }
        }

        // FrameStats detail mode, per walked object: its category counter and walk bucket (out of line; detail mode only)
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DetailObject(GameObject obj)
        {
            FramePhase bucket = WalkBucket(obj);
            FrameStats.Inc(bucket switch
            {
                FramePhase.WalkLand => FrameCounter.BakedLand,
                FramePhase.WalkStatic => FrameCounter.BakedStatics,
                FramePhase.WalkUnmeshed => FrameCounter.Unmeshed,
                _ => FrameCounter.Dynamic
            });
            FrameStats.Enter(bucket);
        }

        // FrameStats detail mode: switches the walk bucket (out of line: AddTileToRenderList calls it only in detail mode)
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FramePhase DetailEnter(FramePhase bucket)
        {
            return FrameStats.Enter(bucket);
        }

        // FrameStats detail: which walk bucket an object's own work is charged to
        private static FramePhase WalkBucket(GameObject obj)
        {
            if (obj.InChunkMesh)
            {
                return obj is Land ? FramePhase.WalkLand : FramePhase.WalkStatic;
            }

            return obj is Land || obj is Static || obj is Multi ? FramePhase.WalkUnmeshed : FramePhase.WalkDynamic;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void TrySelectObject(GameObject obj, bool allowSelection, bool circle)
        {
            if (!circle || !IsMouseInsideCotCircle())
            {
                TrySelectObject(obj, allowSelection);
            }
            else if (allowSelection && FaintFloor(obj) && obj.AllowedToDraw && CheckMouseSelectionTimed(obj))
            {
                PickDrawnOrder.PickFloor(obj);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TrySelectObject(GameObject obj, bool allowSelection)
        {
            if (allowSelection && obj.AllowedToDraw && CheckMouseSelectionTimed(obj))
            {
                PickDrawnOrder.Pick(obj);
            }
        }

        // Preserve opaque mesh submission order; the late queue carries only this caster's shadow.
        private bool UseAuthoredShadowView(GameObject obj) => _gpuWorld == null && obj is Static &&
            ProfileManager.CurrentProfile is { ShadowsEnabled: true, ShadowsStatics: true } &&
            StaticRenderFacts.For(obj).ShadowCaster == Uo.Pack.StaticShadowCaster.ClassicSilhouette;

        internal bool IsMeshShadowOnly(GameObject obj) => _renderLists?.IsMeshShadowOnly(obj) == true;

        private int _staticShadowMargin;

        private void PushToRenderQueue(
            GameObject obj,
            bool isTransparent,
            bool allowSelection
        )
        {
#if MUOC_DEVTOOLS
            if (GoldenCapture.HideMobiles && obj is Mobile)
            {
                return;
            }
#endif
            if (obj.AlphaHue == 0 && !ShaderGradientEligible(obj))
            {
                return;
            }

            if (_vmCount)
            {
                CountMarginListed(obj);
            }

            if (
                allowSelection
                && obj.Z <= _maxGroundZ
                && obj.AllowedToDraw
            )
            {
                TrySelectObject(obj, true, ProfileManager.CurrentProfile.UseCircleOfTransparency && CircleFades(obj));
            }

            obj.DrawnFrame = _drawFrame;

            if (_gpuWorld != null)
            {
                GpuOnDrawn(obj);
            }

            _renderLists.Add(obj, isTransparent || obj.AlphaHue != byte.MaxValue);
        }

        private void AddFillTileToRenderList<TTraversal>(GameObject first, bool useObjectHandles, Chunk chunk,
            bool full, bool zForce, bool mergeTile) where TTraversal : struct
        {
            // A changed Z band can reintroduce stale positions even without a camera move.
            // It does not delegate baked objects: full/fresh fades must still visit them.
            AddTileToRenderListCore<TTraversal>(first, useObjectHandles, GPU_WALK_MAX_Z, chunk,
                skipBaked: !full, forcePosition: zForce || _gpuSkipEnabled || _vmWalk, single: false, mergeTile: mergeTile);
        }

        private unsafe bool AddTileToRenderListCore<TTraversal>(
            GameObject obj,
            bool useObjectHandles,
            int maxZ,
            Chunk chunk,
            bool skipBaked = false,
            bool forcePosition = false,
            bool single = false,
            bool mergeTile = false
        ) where TTraversal : struct
        {
#if MUOC_DEVTOOLS
            CotGradientCheckHooks.WalkTile(this, obj, maxZ, chunk, skipBaked, single, mergeTile);
#endif
            var profile = ProfileManager.CurrentProfile;
            var mesh = chunk.Mesh;

            // FrameStats: this walk runs per object (140,000 objects in 92,000 calls a frame at the 4K zoom-out), so it makes no
            // FrameStats call per object: the objects counter is a field, the baked/unmeshed/dynamic split and the walk buckets
            // are detail mode only (out of line), and the flags are read once per call (under NativeAOT, and in JIT code
            // compiled before FrameStats was initialised, a static readonly flag is a load at every use, not a constant).
            // W0's per-object Inc/Enter calls cost Legacy 0.3-0.55 ms of world prepare.
            bool detail = FrameStats.Detail;
            bool prepCheck = PrepCheck.On;

            // T6b: a whole tile's walk with dynamics on the tile (mergeTile: the caller's bit of TileWalk.MergeCells) reads the
            // list's land, statics and multis merged by key with the tile's DynamicTileIndex array; every other whole-tile walk
            // reads the list from its head. A single-object walk (single: the Gpu prepare's item cache serves a tile's items
            // and walks its mobiles, effects and walked-alone items one by one, GameSceneGpuItemCache) never merges and ends
            // after obj.
            int legacyTile = 0, legacyCursor = 0, legacyEnd = 0;
            LegacyItemCache legacyCache = null;
            bool legacyReady = false;
            if (_legacyItemsOn)
            {
                legacyTile = (obj.X & 7) * 8 + (obj.Y & 7);
                legacyCache = chunk.LegacyItems;
                legacyCursor = legacyCache?.TileStart[legacyTile] ?? 0;
                legacyEnd = legacyCache?.TileStart[legacyTile + 1] ?? 0;
                legacyReady = legacyCache != null && LegacyItemTileReady(chunk, legacyTile);
            }
            bool merged = mergeTile;
            obj = TileWalk.StartTile(obj, chunk, merged, single, out TileWalk tileWalk, out TileListObject list);

            for (; obj != null; obj = merged ? tileWalk.Next() : list = list?.TNext)
            {
                // MUOC_TILE_ORDER_CHECK: an object already drawn this frame (the Gpu item cache stamps the ones it serves) walked again
                if (TileOrder.Check && obj.DrawnFrame == _drawFrame && !(skipBaked && IsGpuBaked(obj)))
                {
                    TileOrder.NoteDoubleSubmission(obj);
                }

                // Gpu prepare (GameSceneGpuPrepare): settled baked land and statics are the GPU's alone
                if (skipBaked && IsGpuBaked(obj))
                {
                    continue;
                }

                _walkObjects++;

                if (detail)
                {
                    DetailObject(obj);
                }

                // forcePosition: objects the Gpu prepare skipped may have missed camera moves; the generation says whether
                // this one did (recomputing every walked object each frame cost 8 ns per object)
                if (UpdateDrawPosition || obj.IsPositionChanged || forcePosition && obj.ScreenPositionGen != _screenPositionGen)
                {
                    FramePhase bucket = detail ? DetailEnter(FramePhase.WalkPosition) : default;
                    obj.UpdateRealScreenPosition(_offset.X, _offset.Y);
                    obj.ScreenPositionGen = _screenPositionGen;

                    if (detail)
                    {
                        DetailEnter(bucket);
                    }
                }
                else if (prepCheck)
                {
                    PrepCheckKeptPosition(obj);
                }

                int screenX = obj.RealScreenPosition.X;

                if (screenX < _minPixel.X || screenX > _maxPixel.X)
                {
                    break;
                }

                // view_margin_walk: a margin object whose box misses the view is left out (whole-tile walks only: the Gpu item
                // cache's single walks serve what it extracted)
                if (!single && MarginWalkSkips(obj))
                {
                    continue;
                }

                int screenY = obj.RealScreenPosition.Y;
                int maxObjectZ = obj.PriorityZ;

                // Fast path: meshed objects (statics, multis, land) skip type-switch entirely
                if (obj.InChunkMesh)
                {
                    if (obj is Land meshLand)
                    {
                        // For stretched tiles, the visible area extends below screenY
                        // based on MinZ, so use adjustedY for the top-of-screen cull.
                        if (meshLand.IsStretched)
                        {
                            int adjustedY = screenY + (meshLand.Z << 2) - (meshLand.MinZ << 2);
                            if (adjustedY < _minPixel.Y || screenY > _maxPixel.Y)
                            {
                                _walkCullY++;
                                continue;
                            }
                        }
                        else if (screenY < _minPixel.Y || screenY > _maxPixel.Y)
                        {
                            _walkCullY++;
                            continue;
                        }

                        if (maxObjectZ > maxZ)
                            return false;

                        // Simplified alpha for land (no itemData needed)
                        if (obj.Z > _maxGroundZ)
                        {
                            bool changed = _alphaChanged
                                ? CalculateAlpha(ref obj.AlphaHue, 0)
                                : obj.AlphaHue != 0;

                            if (!changed)
                                break;
                        }
                        else if (_alphaChanged && obj.AlphaHue != 0xFF)
                        {
                            CalculateAlpha(ref obj.AlphaHue, 0xFF);
                        }

                        if (obj.AlphaHue != 0)
                        {
                            obj.DrawnFrame = _drawFrame;

                            if (_gpuWorld != null)
                            {
                                GpuOnDrawn(obj);
                            }
                            else if (MarginCulled(obj, mesh.Land))
                            {
                                continue;
                            }
                            else
                            {
                                FramePhase bucket = detail ? DetailEnter(FramePhase.WalkOverride) : default;
                                mesh.Land.SetVisible(obj.MeshSpriteIndex, obj.AlphaHue);
                                ApplyMeshHue(obj, mesh.Land);

                                if (detail)
                                {
                                    DetailEnter(bucket);
                                }
                            }

                            TrySelectObject(obj, true);
                        }
                        continue;
                    }

                    if (screenY < _minPixel.Y || screenY > _maxPixel.Y)
                    {
                        _walkCullY++;
                        continue;
                    }

                    // Static or Multi — meshed objects are never foliage/trees/internal/animated
                    ref StaticTiles meshItemData = ref (obj is Static meshStatic
                        ? ref meshStatic.ItemData
                        : ref Unsafe.As<Multi>(obj).ItemData);

                    if (_gradientAlphaTransition) CotGradientBeforeAlpha(obj, meshItemData);

                    // Simplified ProcessAlpha for meshed statics: skip IsFoliage branch (never true)
                    bool meshAllowSelection = true;
                    bool meshFadingOut = false;
                    if (obj.Z >= _maxZ)
                    {
                        bool changed = _alphaChanged
                            ? CalculateAlpha(ref obj.AlphaHue, 0)
                            : obj.AlphaHue != 0;

                        if (!changed)
                            continue;

                        meshFadingOut = true;
                        meshAllowSelection = false;
                    }
                    else if (_noDrawRoofs && RenderRoofFacts.IsRoof(obj, meshItemData.IsRoof))
                    {
                        if (_alphaChanged && !CalculateAlpha(ref obj.AlphaHue, 0))
                            continue;
                        if (obj.AlphaHue == 0)
                            continue;

                        meshFadingOut = true;
                        meshAllowSelection = false;
                    }
                    else if (meshItemData.IsTranslucent)
                    {
                        if (_alphaChanged)
                            CalculateAlpha(ref obj.AlphaHue, 178);
                    }
                    else if (_alphaChanged && obj.AlphaHue != 0xFF)
                    {
                        CalculateAlpha(ref obj.AlphaHue, 0xFF);
                    }

                    if (obj.AlphaHue == 0)
                        continue;

                    // Z-height culling
                    if (obj.AllowedToDraw)
                        CalculateObjectHeight(ref maxObjectZ, ref meshItemData);

                    if (maxObjectZ > maxZ)
                        continue;

                    // Fading statics must not be drawn from the mesh GPU buffer because
                    // they write to the depth buffer and block objects underneath (mobiles, items).
                    // Instead, draw them via the CPU transparent list (rendered after mobiles).
#if MUOC_DEVTOOLS
                    if (typeof(TTraversal) == typeof(DiagnosticTraversal) && DeviceFixture.ForcedFade(obj))
                    {
                        obj.AlphaHue = 178;
                        obj.InChunkMesh = false;
                        meshFadingOut = true;
                    }
#endif
                    if (meshFadingOut)
                    {
                        PushToRenderQueue(obj, true, false);
                        continue;
                    }

                    bool meshCot = ProfileManager.CurrentProfile.UseCircleOfTransparency
                        && CircleFades(obj);

                    // Gradient CoT: set alpha on CPU and route to transparent list
                    // so depth buffer doesn't block mobiles underneath.
                    bool meshCircle = meshCot;
                    if (meshCot && ShaderGradientActive && _gpuWorld == null)
                    {
                        // the shader fades each pixel of a piece that reaches into the circle; the others stay in the mesh, as below
                        obj.AlphaHue = byte.MaxValue;

                        if (!_cotMeshOutside || GradientTouchesMesh(obj, mesh.Statics))
                        {
                            PushToRenderQueue(obj, true, meshAllowSelection);
                            continue;
                        }

                        meshCircle = false;
                        meshAllowSelection &= obj.Z <= _maxGroundZ;
                    }
                    else if (meshCot && _cotGradientMode && !ShaderGradientActive)
                    {
                        byte gradientAlpha = GetGradientCotAlpha(obj);
#if MUOC_DEVTOOLS
                        CotMeshOutsideCheck.Route(this, obj);
#endif
                        obj.AlphaHue = gradientAlpha;
                        if (!_cotMeshOutside || gradientAlpha != 0xFF)
                        {
                            if (obj.AlphaHue > 0)
                                PushToRenderQueue(obj, true, meshAllowSelection);
                            continue;
                        }

                        // cot_gradient_mesh_outside: opaque, so the mesh draws it as with the circle off; picking keeps the
                        // transparent list's ground-Z rule
                        meshCircle = false;
                        meshAllowSelection &= obj.Z <= _maxGroundZ;
                    }

                    else if (meshCot && _gpuWorld == null && FaintFloorInCircle(obj))
                    {
                        PushToRenderQueue(obj, true, meshAllowSelection);
                        continue;
                    }

                    if (UseAuthoredShadowView(obj)) _renderLists.AddMeshShadow((Static)obj);
                    obj.DrawnFrame = _drawFrame;
                    bool meshCulled = false;

                    if (_gpuWorld != null)
                    {
                        GpuOnDrawn(obj);
                    }
                    else if (!(meshCulled = MarginCulled(obj, mesh.Statics)))
                    {
                        FramePhase bucket = detail ? DetailEnter(FramePhase.WalkOverride) : default;
                        mesh.Statics.SetVisible(obj.MeshSpriteIndex, obj.AlphaHue, meshCircle);
                        ApplyMeshHue(obj, mesh.Statics);

                        if (detail)
                        {
                            DetailEnter(bucket);
                        }
                    }

                    if (meshCulled)
                    {
                        continue;
                    }

                    TrySelectObject(obj, meshAllowSelection, meshCot);
                    continue;
                }

                switch (obj)
                {
                    case Land land:
                        if (maxObjectZ > maxZ)
                        {
                            return false;
                        }

                        if (screenY > _maxPixel.Y)
                        {
                            _walkCullY++;
                            continue;
                        }

                        if (land.IsStretched)
                        {
                            screenY += (land.Z << 2);
                            screenY -= (land.MinZ << 2);
                        }

                        if (screenY < _minPixel.Y)
                        {
                            _walkCullY++;
                            continue;
                        }

                        PushToRenderQueue(
                            obj,
                            false,
                            true
                        );
                        break;
                    case Static staticc:
                        {
                            ref var itemData = ref staticc.ItemData;

                            if (itemData.IsInternal)
                            {
                                continue;
                            }

                            // visual-due tracking: an animated static in the walk keeps the static animation clock due
                            _animatedArtInView |= itemData.IsAnimated;

                            if (!SeasonManager.IsVisible(Uo.Pack.GraphicKind.Static, staticc.OriginalGraphic, _world.SeasonArt, IsFoliageVisibleAtSeason(ref itemData, _world.Season)))
                            {
                                continue;
                            }

                            if (
                                !ProcessAlpha(
                                    obj,
                                    ref itemData,
                                    out bool allowSelection
                                )
                            )
                            {
                                continue;
                            }

                            if (!StaticLikeOptionsVisible(false, itemData.IsMultiMovable, itemData.IsFoliage,
                                staticc.IsVegetation, ShardRules.StumpsTrees(profile), ShardRules.HidesVegetation(profile)))
                            {
                                continue;
                            }

                            int cf = ProcessStaticLikeTail<TTraversal>(obj, ref itemData, allowSelection, screenY, ref maxObjectZ, maxZ, out bool retVal, mesh);
                            if (cf == 1) continue;
                            if (cf == 2)
                            {
                                if (MaxZCut(obj, maxObjectZ, list, merged, in tileWalk, maxZ)) return retVal;
                                continue;
                            }
                            break;
                        }

                    case Multi multi:
                        {
                            ref StaticTiles itemData = ref multi.ItemData;

                            if (itemData.IsInternal)
                            {
                                continue;
                            }

                            if (
                                !ProcessAlpha(
                                    obj,
                                    ref itemData,
                                    out bool allowSelection
                                )
                            )
                            {
                                continue;
                            }

                            if (!StaticLikeOptionsVisible(true, itemData.IsMultiMovable, itemData.IsFoliage,
                                multi.IsVegetation, ShardRules.StumpsTrees(profile), ShardRules.HidesVegetation(profile)))
                            {
                                continue;
                            }

                            int cf = ProcessStaticLikeTail<TTraversal>(obj, ref itemData, allowSelection, screenY, ref maxObjectZ, maxZ, out bool retVal, mesh);
                            if (cf == 1) continue;
                            if (cf == 2)
                            {
                                if (MaxZCut(obj, maxObjectZ, list, merged, in tileWalk, maxZ)) return retVal;
                                continue;
                            }
                            break;
                        }

                    case Mobile mobile:
                        {
                            UpdateObjectHandles(mobile, useObjectHandles);

                            maxObjectZ += Constants.DEFAULT_CHARACTER_HEIGHT;

                            if (maxObjectZ > maxZ)
                            {
                                if (MaxZCut(obj, maxObjectZ, list, merged, in tileWalk, maxZ)) return false;
                                continue;
                            }

                            StaticTiles empty = default;

                            if (
                                !ProcessAlpha(
                                    obj,
                                    ref empty,
                                    out bool allowSelection
                                )
                            )
                            {
                                continue;
                            }
#if MUOC_DEVTOOLS
                            if (MobileFadeIn.Check)
                            {
                                MobileFadeCheck.Drawn(mobile, mobile.Z >= _maxZ ? (byte)0 : (byte)0xFF);
                            }
#endif

                            bool mobileOutside = screenY < _minPixel.Y || screenY > _maxPixel.Y;

                            // view_margin_body: the mobile's own reach decides (or is counted, switch off)
                            if (_vmBodyTest)
                            {
                                mobileOutside = MarginBodySkips(mobile, screenX, screenY, mobileOutside);
                            }

                            if (mobileOutside)
                            {
                                _walkCullY++;
                                continue;
                            }

                            obj.AllowedToDraw = !HasSurfaceOverhead(mobile);

                            PushToRenderQueue(
                                obj,
                                false,
                                allowSelection
                            );
                            break;
                        }

                    case Item item:
                        {
                            _legacyItemAdmission.ObserveItem();
#if MUOC_DEVTOOLS
                            bool legacyExpected = LegacyItemCheckConsider(item, chunk, maxZ, screenY);
#endif
                            int legacyEntry = legacyCache?.FindEntry(item, ref legacyCursor, legacyEnd) ?? -1;
                            if (legacyReady && TryServeLegacyItem(item, chunk, legacyEntry, maxZ, screenY)) continue;
                            if (legacyCache != null) legacyCache.NoteWalked(legacyTile);

                            // pa-itemprep: the graphic and the locked test read once (item_prep_rows: from the ItemDrawRow),
                            // the tiledata row selected once; MUOC_ITEM_PREP_CHECK compares them with the old getters
                            StaticTiles[] staticData = Client.Game.UO.FileManager.TileData.StaticData;
                            ushort itemGraphic = ItemPrep.Read(item, staticData, ItemPrep.Enabled, out bool itemLocked);
                            bool isCorpse = itemGraphic == Item.CORPSE_GRAPHIC;
                            bool isMulti = item.IsMulti;
#if MUOC_DEVTOOLS
                            if (ItemPrep.Check)
                            {
                                ItemPrep.Compare(item, staticData, itemGraphic, itemLocked);
                            }
#endif
                            ref StaticTiles itemData = ref staticData[isMulti ? item.MultiGraphic : itemGraphic];

                            if (!isCorpse && itemData.IsInternal)
                            {
                                continue;
                            }

                            _animatedArtInView |= ItemVisualRules.Animated(item, itemData.IsAnimated);

                            if (
                                isCorpse
                                || (
                                    !isMulti
                                    && (!itemLocked || itemData.IsContainer)
                                )
                            )
                            {
                                UpdateObjectHandles(item, useObjectHandles);
                            }

                            if (!isMulti && !SeasonManager.IsVisible(Uo.Pack.GraphicKind.Static, item.Graphic, _world.SeasonArt, IsFoliageVisibleAtSeason(ref itemData, _world.Season)))
                            {
                                continue;
                            }

                            if (
                                !ProcessAlpha(
                                    obj,
                                    ref itemData,
                                    out bool allowSelection
                                )
                            )
                            {
                                continue;
                            }

                            if (
                                !itemData.IsMultiMovable
                                && itemData.IsFoliage
                                && ShardRules.StumpsTrees(profile)
                            )
                            {
                                continue;
                            }

                            byte height = 0;

                            if (obj.AllowedToDraw)
                            {
                                height = CalculateObjectHeight(ref maxObjectZ, ref itemData);
                            }

                            if (maxObjectZ > maxZ)
                            {
                                if (MaxZCut(obj, maxObjectZ, list, merged, in tileWalk, maxZ)) return itemData.Height != 0 && maxObjectZ - maxZ < height;
                                continue;
                            }

                            bool corpseOutside = screenY < _minPixel.Y || screenY > _maxPixel.Y;
                            if (corpseOutside && !isCorpse && ItemVisualRules.HasPresentation(item)) corpseOutside = false;
                            if (corpseOutside && isCorpse && RenderCorpsePicking.TryVisibleInY(item, _minPixel.Y, _maxPixel.Y, out bool poseVisible)) corpseOutside = !poseVisible;
                            if (corpseOutside)
                            {
                                _walkCullY++;
                                continue;
                            }

                            if (!isCorpse)
                            {
                                CheckIfBehindATree(obj, ref itemData);
                            }

#if MUOC_DEVTOOLS
                            LegacyItemCheckFallback(item, legacyExpected);
#endif
                            if (legacyCache != null)
                                legacyCache.NotePrepared(legacyEntry, LegacyItemReason(item, chunk, maxZ), _legacyRange, _world.ClientViewRange);

                            if (isCorpse)
                            {
                                PushToRenderQueue(
                                    obj,
                                    false,
                                    allowSelection
                                );
                            }
                            else
                            {
                                PushToRenderQueue(
                                    obj,
                                    false,
                                    true
                                );
                            }

                            break;
                        }

                    case GameEffect effect:
                        if (effect is not LightningEffect &&
                            !ProcessAlpha(
                                obj,
                                ref Client.Game.UO.FileManager.TileData.StaticData[effect.Graphic],
                                out _
                            ))
                        {
                            continue;
                        }

                        if (screenY < _minPixel.Y || screenY > _maxPixel.Y)
                        {
                            _walkCullY++;
                            continue;
                        }

                        if (effect.IsMoving) // TODO: check for typeof(MovingEffect) ?
                        { }

                        //PushToRenderList(obj, ref _renderList, ref _renderListStaticsHead, ref _renderListStaticsCount, false);

                        PushToRenderQueue(
                            obj,
                            false,
                            false
                        );
                        break;
                }
            }

            return false;
        }

#if MUOC_DEVTOOLS
        /// <summary>MUOC_LOOK_PREFETCH_CHECK: the object's anchor is inside the last prepared frame's culling rectangle (the
        /// draw walk's own test: the viewport plus a tile).</summary>
        internal bool IsOnScreen(GameObject obj)
        {
            int screenX = ((obj.X - obj.Y) * 22) - _offset.X - 22;
            int screenY = ((obj.X + obj.Y) * 22 - (obj.Z << 2)) - _offset.Y - 22;

            return screenX >= _minPixel.X && screenX <= _maxPixel.X && screenY >= _minPixel.Y && screenY <= _maxPixel.Y;
        }
#endif

        private void GetViewPort()
        {
            int oldDrawOffsetX = _offset.X;
            int oldDrawOffsetY = _offset.Y;
            Point old_scaled_offset = _last_scaled_offset;

            float zoom = Camera.Zoom;

            int winGamePosX = 0;
            int winGamePosY = 0;
            int winGameWidth = Camera.Bounds.Width;
            int winGameHeight = Camera.Bounds.Height;
            int winGameCenterX = winGamePosX + (winGameWidth >> 1);
            int winGameCenterY = winGamePosY + (winGameHeight >> 1) + (_world.Player.Z << 2);
            Vector3 playerOffset = _world.Player.Offset;
            winGameCenterX -= (int)playerOffset.X;
            winGameCenterY -= (int)(playerOffset.Y - playerOffset.Z);

            int tileOffX = _world.Player.X;
            int tileOffY = _world.Player.Y;
#if MUOC_DEVTOOLS
            if (MUOC.Utility.ReplayClockSource.Active && Replay.ReplaySession.Active?.World == _world)
            {
                var centre = ReplayCameraCenter();
                tileOffX = centre.X; tileOffY = centre.Y;
                winGameCenterY += (centre.Z - _world.Player.Z) << 2;
                // Recorded absolute/anchored camera coordinates carry their own centre, without live player interpolation.
                winGameCenterX += (int)playerOffset.X;
                winGameCenterY += (int)(playerOffset.Y - playerOffset.Z);
            }
#endif

            int winDrawOffsetX = (tileOffX - tileOffY) * 22 - winGameCenterX;
            int winDrawOffsetY = (tileOffX + tileOffY) * 22 - winGameCenterY;

            int winGameScaledOffsetX;
            int winGameScaledOffsetY;
            int winGameScaledWidth;
            int winGameScaledHeight;

            if (zoom != 1f)
            {
                float left = winGamePosX;
                float right = winGameWidth + left;
                float top = winGamePosY;
                float bottom = winGameHeight + top;
                float newRight = right * zoom;
                float newBottom = bottom * zoom;

                winGameScaledOffsetX = (int)(left * zoom - (newRight - right));
                winGameScaledOffsetY = (int)(top * zoom - (newBottom - bottom));
                winGameScaledWidth = (int)(newRight - winGameScaledOffsetX);
                winGameScaledHeight = (int)(newBottom - winGameScaledOffsetY);
            }
            else
            {
                winGameScaledOffsetX = 0;
                winGameScaledOffsetY = 0;
                winGameScaledWidth = 0;
                winGameScaledHeight = 0;
            }

            int shadowMargin = StaticShadowCulling.Margin(RenderFactResolver.Current, Client.Game.UO.FileManager.Arts);
            if (_staticShadowMargin != shadowMargin) UpdateDrawPosition = true;
            _staticShadowMargin = shadowMargin;
            int size = (int)(Math.Max(winGameWidth / 44f + 1, winGameHeight / 44f + 1) * zoom) + (shadowMargin + 21) / 22;
            // view_margin (sprite margin): the walk reaches the objects whose art reaches the view from beside it
            _vmSprites = ViewMargin.Enabled;
            int artSide = 0, artUp = 0;

            if (_vmSprites)
            {
                ViewMargin.ArtReach(Client.Game.UO.FileManager.Arts, out artSide, out artUp);

                // view_margin_body: mobiles are kept out to the caps on their reach (the dynamic tiles, ViewMargin.BodyRect)
                if (ViewMargin.BodyEnabled)
                {
                    artSide = Math.Max(artSide, BodyReach.CapSide);
                    artUp = Math.Max(artUp, BodyReach.CapUp);
                }

                size += Math.Max(artSide, artUp) / 22 + 2;

                if (ViewMargin.OverhangGrew)
                {
                    ViewMargin.OverhangGrew = false;
                    UpdateDrawPosition = true;
                }
            }

            if (Camera.Offset.X != 0 || Camera.Offset.Y != 0)
            {
                tileOffX += (int)(zoom * (Camera.Offset.X + Camera.Offset.Y) / 44);
                tileOffY += (int)(zoom * (Camera.Offset.Y - Camera.Offset.X) / 44);
            }
            ;

            int realMinRangeX = Math.Max(0, tileOffX - size);
            int realMaxRangeX = tileOffX + size;
            int realMinRangeY = Math.Max(0, tileOffY - size);
            int realMaxRangeY = tileOffY + size;

            int drawOffset = (int)(44 / zoom);

            Point p = Point.Zero;
            p.X -= drawOffset;
            p.Y -= drawOffset;
            p = Camera.ScreenToWorld(p);
            int minPixelsX = p.X;
            int minPixelsY = p.Y;

            p.X = Camera.Bounds.Width + drawOffset;
            p.Y = Camera.Bounds.Height + drawOffset;
            p = Camera.ScreenToWorld(p);
            int maxPixelsX = p.X;
            int maxPixelsY = p.Y;

            if (
                UpdateDrawPosition
                || oldDrawOffsetX != winDrawOffsetX
                || oldDrawOffsetY != winDrawOffsetY
                || old_scaled_offset.X != winGameScaledOffsetX
                || old_scaled_offset.Y != winGameScaledOffsetY
                || _lastCamOffset != Camera.Offset
            )
            {
                UpdateDrawPosition = true;
                _lastCamOffset = Camera.Offset;
            }

            _minTile.X = realMinRangeX;
            _minTile.Y = realMinRangeY;
            _maxTile.X = realMaxRangeX;
            _maxTile.Y = realMaxRangeY;

            _minPixel.X = minPixelsX;
            _minPixel.Y = minPixelsY;
            _maxPixel.X = maxPixelsX;
            _maxPixel.Y = maxPixelsY;
            _viewMinPixel = _minPixel;
            _viewMaxPixel = _maxPixel;
            BeginMarginCull();

            if (_vmSprites)
            {
                // every anchor test of the walk and the Gpu prepare uses the grown rectangle; the walk's tile masks are cut
                // back per chunk to what that chunk's sprites can reach (WalkChunkMask)
                _minPixel.X -= artSide;
                _maxPixel.X += artSide;
                _maxPixel.Y += artUp;
            }

            _minPixel.X -= shadowMargin;
            _minPixel.Y -= shadowMargin;
            _maxPixel.X += shadowMargin;
            _maxPixel.Y += shadowMargin;

            _offset.X = winDrawOffsetX;
            _offset.Y = winDrawOffsetY;
            Camera.SetWorldOffset(_offset.X, _offset.Y);
            BeginMarginWalk();
            BeginMarginBody();

            _last_scaled_offset.X = winGameScaledOffsetX;
            _last_scaled_offset.Y = winGameScaledOffsetY;

            UpdateMaxDrawZ();
        }

        // view_margin (sprite margin): the chunk's walked tiles, cut to the ones from which its sprites can reach the view
        private ulong WalkChunkMask(Chunk chunk, int chunkX, int chunkY, ulong inWalk)
        {
            if (!_vmSprites || inWalk == 0)
            {
                return inWalk;
            }

            ViewMargin.ChunkRect(_viewMinPixel.X, _viewMinPixel.Y, _viewMaxPixel.X, _viewMaxPixel.Y, chunk.StaticOverLeft, chunk.StaticOverRight,
                chunk.StaticOverUp, out float minX, out float minY, out float maxX, out float maxY);
            FillDiamond.Bounds b = FillDiamond.Compute(_offset.X, _offset.Y, new Vector2(minX - _staticShadowMargin, minY - _staticShadowMargin), new Vector2(maxX + _staticShadowMargin, maxY + _staticShadowMargin), false, default, 0);

            return MarginBodyTiles(chunk, chunkX, chunkY, inWalk, FillDiamond.ChunkMask(chunkX, chunkY, in b));
        }

        private struct TreeUnion
        {
            public TreeUnion(ushort start, ushort end)
            {
                Start = start;
                End = end;
            }

            public readonly ushort Start;
            public readonly ushort End;
        }
    }
}
