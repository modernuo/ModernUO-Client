// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Runtime.CompilerServices;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Graphics;
using MUOC.IO;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using static MUOC.Renderer.UltimaBatcher2D;

namespace MUOC.Game.Map
{
    /// <summary>
    /// Tracks per-texture sprite counts and write cursors for bucket-insert building.
    /// Avoids dictionary overhead by using linear search (typically &lt; 20 unique textures per chunk).
    /// </summary>
    internal struct TextureBucketTracker
    {
        private GfxTexture[] _textures;
        private int[] _counts;
        private int[] _cursors;
        private int _bucketCount;

        public TextureBucketTracker(int initialCapacity)
        {
            _textures = new GfxTexture[initialCapacity];
            _counts = new int[initialCapacity];
            _cursors = new int[initialCapacity];
            _bucketCount = 0;
        }

        public void Clear()
        {
            if (_bucketCount > 0)
                Array.Clear(_textures, 0, _bucketCount);
            _bucketCount = 0;
        }

        /// <summary>
        /// Registers a texture during pass 1 (counting phase). Buckets are drawn in the order their textures were first
        /// registered; 0 sprites only takes that place (a sprite that is left out must not reorder the others).
        /// </summary>
        public void Count(GfxTexture texture, int sprites = 1)
        {
            for (int i = 0; i < _bucketCount; i++)
            {
                if (_textures[i] == texture)
                {
                    _counts[i] += sprites;
                    return;
                }
            }

            if (_bucketCount >= _textures.Length)
            {
                int newSize = _textures.Length * 2;
                Array.Resize(ref _textures, newSize);
                Array.Resize(ref _counts, newSize);
                Array.Resize(ref _cursors, newSize);
            }

            _textures[_bucketCount] = texture;
            _counts[_bucketCount] = sprites;
            _bucketCount++;
        }

        /// <summary>
        /// Computes prefix-sum offsets from the counts. Returns total sprite count.
        /// After this, GetNextIndex() can be called during pass 2.
        /// </summary>
        public bool AnyDisposed()
        {
            for (int i = 0; i < _bucketCount; i++)
            {
                if (_textures[i] != null && _textures[i].IsDisposed)
                {
                    return true;
                }
            }

            return false;
        }

        public int ComputeOffsets()
        {
            int offset = 0;
            for (int i = 0; i < _bucketCount; i++)
            {
                _cursors[i] = offset;
                offset += _counts[i];
            }
            return offset;
        }

        /// <summary>
        /// Returns the next write index for this texture and advances its cursor.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetNextIndex(GfxTexture texture)
        {
            for (int i = 0; i < _bucketCount; i++)
            {
                if (_textures[i] == texture)
                    return _cursors[i]++;
            }

            // Should never happen if pass 1 counted correctly
            return -1;
        }
    }

    internal sealed class ChunkMesh
    {
        public readonly MeshLayer Land = new();
        public readonly MeshLayer Statics = new();

        public bool IsDirty = true;
        public long TieRevision { get; private set; }
        private static long _tieRevisionSequence;

        /// <summary>clip-4: built with depth_model on (the vertices carry the geometric shapes, LegacyGeo); a flip rebuilds.</summary>
        public bool BuiltGeo;

        /// <summary>Built with wet_surface_depth on (wet flats' shapes drop GeoDepth.WetDrop); a flip rebuilds geo meshes.</summary>
        public bool BuiltWet;
        public bool BuiltLandClip;
        // "Hide vegetation" at the last Build: hidden plants are left out of the statics mesh, so the walk and the Gpu pass
        // treat them like any unmeshed static and apply the option
        public bool BuiltHidesVegetation;

        /// <summary>The profile option as the mesh and the Gpu bake read it.</summary>
        internal static bool HidesVegetation(Profile profile) => MUOC.Game.ShardRules.HidesVegetation(profile);

        /// <summary>The mesh cannot be used as it is: its content changed, or it was built under the other "Hide vegetation"
        /// value and its sprite indices are those of that build.</summary>
        internal bool IsStale => IsDirty || BuiltHidesVegetation != HidesVegetation(ProfileManager.CurrentProfile);

        /// <summary>Whether the last Build used other switch or option values than these: build again.</summary>
        internal bool BuiltForOtherOptions(bool geo, bool wet, bool hidesVegetation, bool landClip = false) =>
            BuiltGeo != geo || (geo && BuiltWet != wet) || BuiltHidesVegetation != hidesVegetation || BuiltLandClip != landClip;

        /// <summary>atlas_lru: AtlasPageClock.FreedEpoch at the last Build or <see cref="HoldsFreedPage"/> check.</summary>
        public int AtlasEpoch;

        /// <summary>
        /// atlas_lru: after an atlas freed a page (<paramref name="epoch"/> changed), whether this mesh draws from a freed page
        /// and must be rebuilt; otherwise it is current for <paramref name="epoch"/>. Only meshes that are drawn ask (Legacy),
        /// and only once per freed-page event: a few texture tests per mesh.
        /// </summary>
        public bool HoldsFreedPage(int epoch)
        {
            if (_landBuckets.AnyDisposed() || _staticsBuckets.AnyDisposed())
            {
                return true;
            }

            AtlasEpoch = epoch;

            return false;
        }

        // depth_model and wet_surface_depth at this Build
        private bool _geo, _wet;

        private bool _animatedWaterEffect;
        private TextureBucketTracker _landBuckets = new(16);
        private TextureBucketTracker _staticsBuckets = new(32);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void MarkDirtyIfNeeded(GameObject obj)
        {
            if (!IsDirty && obj is GameObjects.Land or Static or Multi)
                IsDirty = true;
        }

        public void Build(Chunk chunk, World world, GfxDevice gfx)
            => Build<Uo.Render.OrdinarySubmission>(chunk, world, gfx);

        public void Build<TSubmission>(Chunk chunk, World world, GfxDevice gfx) where TSubmission : struct
        {
            Land.Reset();
            Statics.Reset();
            TieRevision = ++_tieRevisionSequence;
            IsDirty = false;
            BuiltGeo = _geo = Scenes.DepthModel.On;
            BuiltWet = _wet = Scenes.WetSurfaceDepth.On;
            BuiltLandClip = typeof(TSubmission) == typeof(Uo.Render.LandSubmission);
            AtlasEpoch = MUOC.Renderer.Animations.AtlasPageClock.FreedEpoch;

            var profile = ProfileManager.CurrentProfile;
            BuiltHidesVegetation = HidesVegetation(profile);
            if (profile == null)
                return;

            _animatedWaterEffect = profile.AnimatedWaterEffect;

            // Pass 1: count sprites per texture
            _landBuckets.Clear();
            _staticsBuckets.Clear();

            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                    {
                        obj.InChunkMesh = false;
                        obj.MeshSpriteIndex = -1;

                        switch (obj)
                        {
                            case GameObjects.Land land:
                                CountLand(land);
                                break;

                            case Static staticObj:
                                CountStatic(staticObj);
                                break;

                            case Multi multi:
                                CountMulti(multi);
                                break;
                        }
                    }
                }
            }

            int landTotal = _landBuckets.ComputeOffsets();
            int staticsTotal = _staticsBuckets.ComputeOffsets();

            Land.EnsureCapacity(landTotal, world.MeshPool);
            Land.Count = landTotal;
            Statics.EnsureCapacity(staticsTotal, world.MeshPool);
            Statics.Count = staticsTotal;

            // Pass 2: write sprites at their final sorted positions
            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                    {
                        switch (obj)
                        {
                            case GameObjects.Land land:
                                TryAddLand<TSubmission>(land);
                                break;

                            case Static staticObj:
                                TryAddStatic<TSubmission>(staticObj);
                                break;

                            case Multi multi:
                                TryAddMulti<TSubmission>(multi);
                                break;
                        }
                    }
                }
            }

            Land.UploadVertexBuffer(gfx);
            Statics.UploadVertexBuffer(gfx);
        }

        public void Clear()
        {
            Land.Reset();
            Land.Dispose();
            Statics.Reset();
            Statics.Dispose();
            IsDirty = true;
        }

        /// <summary>
        /// Resets mesh state for pool reuse. Keeps GPU buffers and arrays up to the prefill size (MapWarmup); a larger statics
        /// layer trades its set for one of that size in <paramref name="pool"/>.
        /// </summary>
        public void SoftClear(MeshLayerPool pool)
        {
            Land.SoftReset(pool, MapWarmup.StaticsMeshCapacity);
            Statics.SoftReset(pool, MapWarmup.StaticsMeshCapacity);
            _landBuckets.Clear();
            _staticsBuckets.Clear();
            IsDirty = true;
        }

        #region Pass 1: Texture counting

        private void CountLand(GameObjects.Land land)
        {
            if (!land.AllowedToDraw || land.IsDestroyed)
                return;

            if (_animatedWaterEffect && land.TileData.IsWet)
                return;

            GfxTexture texture;
            if (land.IsStretched)
            {
                ref readonly var texmapInfo = ref Client.Game.UO.Texmaps.GetTexmap(
                    Client.Game.UO.FileManager.TileData.LandData[land.Graphic].TexID
                );

                if (texmapInfo.Texture != null)
                    texture = texmapInfo.Texture;
                else
                {
                    ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                    if (artInfo.Texture == null)
                        return;
                    texture = artInfo.Texture;
                }
            }
            else
            {
                ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                if (artInfo.Texture == null)
                    return;
                texture = artInfo.Texture;
            }

            _landBuckets.Count(texture);
        }

        private void CountStatic(Static staticObj)
        {
            if (!staticObj.AllowedToDraw || staticObj.IsDestroyed || MUOC.Game.Scenes.RenderGroupRelations.NeedsIndividualView(staticObj))
                return;

            CountStaticLike(ref staticObj.ItemData, staticObj.OriginalGraphic, staticObj.Graphic,
                LeftOutAsVegetation(staticObj.IsVegetation, ref staticObj.ItemData));
        }

        private void CountMulti(Multi multi)
        {
            if (!multi.AllowedToDraw || multi.IsDestroyed)
                return;

            if (multi.State != 0)
                return;

            CountStaticLike(ref multi.ItemData, multi.OriginalGraphic, multi.Graphic,
                LeftOutAsVegetation(multi.IsVegetation, ref multi.ItemData));
        }

        private void CountStaticLike(ref StaticTiles itemData, ushort original, ushort graphic, bool leftOut)
        {
            if (IsStaticExcludedFromMesh(original, graphic, ref itemData))
                return;

            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);
            if (artInfo.Texture == null)
                return;

            _staticsBuckets.Count(artInfo.Texture, leftOut ? 0 : 1);
        }

        #endregion

        #region Pass 2: Vertex building

        private void TryAddLand<TSubmission>(GameObjects.Land land) where TSubmission : struct
        {
            if (!land.AllowedToDraw || land.IsDestroyed)
                return;

            if (_animatedWaterEffect && land.TileData.IsWet)
                return;

            ushort hue = land.Hue;
            Vector3 hueVec;
            if (hue != 0)
            {
                hueVec.X = hue - 1;
                hueVec.Y = land.IsStretched
                    ? ShaderHueTranslator.SHADER_LAND_HUED
                    : ShaderHueTranslator.SHADER_HUED;
            }
            else
            {
                hueVec.X = 0;
                hueVec.Y = land.IsStretched
                    ? ShaderHueTranslator.SHADER_LAND
                    : ShaderHueTranslator.SHADER_NONE;
            }
            hueVec.Z = 1f;

            float depth = land.CalculateDepthZ() + 0.5f;
            int baseX = (land.X - land.Y) * 22 - 22;
            int baseY = (land.X + land.Y) * 22 - (land.Z << 2) - 22;

            if (land.IsStretched)
            {
                ref readonly var texmapInfo = ref Client.Game.UO.Texmaps.GetTexmap(
                    Client.Game.UO.FileManager.TileData.LandData[land.Graphic].TexID
                );

                if (texmapInfo.Texture != null)
                {
                    int idx = _landBuckets.GetNextIndex(texmapInfo.Texture);
                    land.MeshSpriteIndex = idx;
                    WriteStretchedLand(
                        idx,
                        texmapInfo.Texture,
                        texmapInfo.UV,
                        baseX,
                        baseY + (land.Z << 2),
                        ref land.YOffsets,
                        ref land.NormalTop,
                        ref land.NormalRight,
                        ref land.NormalLeft,
                        ref land.NormalBottom,
                        hueVec,
                        depth
                    );

                    Scenes.LegacyGeoDepth.ApplyLand(ref Land.Vertices[idx], _geo, land.X, land.Y, land.Z, true);
                    if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
                    {
                        float q = land.X + land.Y;
                        LandClipVertex.Apply(ref Land.Vertices[idx], q, q + 1, q + 1, q + 2);
                    }
                    land.InChunkMesh = true;
                }
                else
                {
                    ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                    if (artInfo.Texture != null)
                    {
                        int idx = _landBuckets.GetNextIndex(artInfo.Texture);
                        land.MeshSpriteIndex = idx;
                        Land.WriteQuadAt(idx, artInfo.Texture, artInfo.UV,
                            baseX, baseY + (land.Z << 2), hueVec, depth);
                        GeoLand<TSubmission>(idx, land);
                        land.InChunkMesh = true;
                    }
                }
            }
            else
            {
                ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                if (artInfo.Texture != null)
                {
                    int idx = _landBuckets.GetNextIndex(artInfo.Texture);
                    land.MeshSpriteIndex = idx;
                    Land.WriteQuadAt(idx, artInfo.Texture, artInfo.UV, baseX, baseY, hueVec, depth);
                    GeoLand<TSubmission>(idx, land);
                    land.InChunkMesh = true;
                }
            }
        }

        /// <summary>
        /// Checks if a static/multi should be excluded from the chunk mesh.
        /// </summary>
        private static bool IsStaticExcludedFromMesh(ushort original, ushort graphic, ref StaticTiles itemData)
        {
            if (itemData.IsInternal)
                return true;

            if (itemData.IsAnimated)
                return true;

            if (itemData.IsFoliage)
                return true;

            if (StaticFilters.IsTree(original, graphic, out _))
                return true;

            if (StaticFilters.IsRock(original, graphic))
                return true;

            return false;
        }

        // the vegetation half of StaticLikeOptionsVisible: movable pieces are drawn anyway, so they stay meshed
        private bool LeftOutAsVegetation(bool vegetation, ref StaticTiles itemData) =>
            BuiltHidesVegetation && vegetation && !itemData.IsMultiMovable;

        private void TryAddStatic<TSubmission>(Static staticObj) where TSubmission : struct
        {
            if (!staticObj.AllowedToDraw || staticObj.IsDestroyed || MUOC.Game.Scenes.RenderGroupRelations.NeedsIndividualView(staticObj))
                return;

            if (LeftOutAsVegetation(staticObj.IsVegetation, ref staticObj.ItemData))
                return;

            TryAddStaticLike<TSubmission>(staticObj, ref staticObj.ItemData, staticObj.Graphic, staticObj.Hue);
        }

        private void TryAddMulti<TSubmission>(Multi multi) where TSubmission : struct
        {
            if (!multi.AllowedToDraw || multi.IsDestroyed)
                return;

            if (multi.State != 0 || LeftOutAsVegetation(multi.IsVegetation, ref multi.ItemData))
                return;

            TryAddStaticLike<TSubmission>(multi, ref multi.ItemData, multi.Graphic, multi.Hue);
        }

        private void TryAddStaticLike<TSubmission>(GameObject obj, ref StaticTiles itemData, ushort graphic, ushort hue) where TSubmission : struct
        {
            if (MUOC.Game.Scenes.RenderGroupRelations.NeedsIndividualView(obj) || IsStaticExcludedFromMesh(StaticRenderFacts.Original(obj), graphic, ref itemData))
                return;

            Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, itemData.IsPartialHue, 1f);

            float depth = obj.CalculateDepthZ() + 0.5f;
            int baseX = (obj.X - obj.Y) * 22 - 22;
            int baseY = (obj.X + obj.Y) * 22 - (obj.Z << 2) - 22;

            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);
            if (artInfo.Texture == null)
                return;

            ref ArtEntry artIndex = ref Client.Game.UO.FileManager.Arts.GetEntry(graphic + 0x4000);
            artIndex.Width = (short)((artInfo.UV.Width >> 1) - 22);
            artIndex.Height = (short)(artInfo.UV.Height - 44);

            int posX = baseX - artIndex.Width;
            int posY = baseY - artIndex.Height;

            int idx = _staticsBuckets.GetNextIndex(artInfo.Texture);
            obj.MeshSpriteIndex = idx;
            Statics.WriteQuadAt(idx, artInfo.Texture, artInfo.UV, posX, posY, hueVec, depth);
            if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
            {
                float q = obj.X + obj.Y + 1;
                LandClipVertex.Apply(ref Statics.Vertices[idx], q, q, q, q);
            }

            if (_geo)
            {
                // clip-4: the static's shape in world pixels (the mesh draws through the world offset); map statics under
                // their tile's land are buried, as the Gpu baker marks them; multi pieces are not
                uint bits = Scenes.LegacyGeoDepth.Bits(ref itemData, _wet);
                bool buried = obj is Static st && Scenes.LegacyGeoDepth.TileLandZ(st, out int landZ) &&
                              Scenes.LegacyGeoDepth.Buried(obj.Z, itemData.Height, bits, landZ, true);
                Scenes.LegacyGeoDepth.ApplyTile(ref Statics.Vertices[idx], true, obj.X, obj.Y, obj.Z, itemData.Height, bits, buried);
            }

            obj.InChunkMesh = true;
        }

        // clip-4: a land quad as a flat at its z (world pixels)
        private void GeoLand<TSubmission>(int idx, GameObjects.Land land) where TSubmission : struct
        {
            Scenes.LegacyGeoDepth.ApplyLand(ref Land.Vertices[idx], _geo, land.X, land.Y, land.Z, false);
            if (typeof(TSubmission) == typeof(Uo.Render.LandSubmission))
            {
                ref var v = ref Land.Vertices[idx];
                int z = land.IsStretched ? 0 : land.Z;
                LandClipVertex.Apply(ref v, (v.Position0.Y + 22 + 4 * z) / 22,
                    (v.Position1.Y + 22 + 4 * z) / 22, (v.Position2.Y + 22 + 4 * z) / 22,
                    (v.Position3.Y + 22 + 4 * z) / 22);
            }
        }

        private void WriteStretchedLand(
            int index,
            GfxTexture texture, Rectangle sourceRect,
            int posX, int posY,
            ref YOffsets yOffsets,
            ref Vector3 normalTop, ref Vector3 normalRight,
            ref Vector3 normalLeft, ref Vector3 normalBottom,
            Vector3 hue, float depth)
        {
            ref var vertex = ref Land.Vertices[index];

            // Half-pixel inset to prevent texture bleeding at tile seams
            float sourceX = (sourceRect.X + 0.5f) / (float)texture.Width;
            float sourceY = (sourceRect.Y + 0.5f) / (float)texture.Height;
            float sourceW = (sourceRect.Width - 1f) / (float)texture.Width;
            float sourceH = (sourceRect.Height - 1f) / (float)texture.Height;

            vertex.TextureCoordinate0.X = sourceX;
            vertex.TextureCoordinate0.Y = sourceY;
            vertex.TextureCoordinate0.Z = 0;
            vertex.TextureCoordinate1.X = sourceW + sourceX;
            vertex.TextureCoordinate1.Y = sourceY;
            vertex.TextureCoordinate1.Z = 0;
            vertex.TextureCoordinate2.X = sourceX;
            vertex.TextureCoordinate2.Y = sourceH + sourceY;
            vertex.TextureCoordinate2.Z = 0;
            vertex.TextureCoordinate3.X = sourceW + sourceX;
            vertex.TextureCoordinate3.Y = sourceH + sourceY;
            vertex.TextureCoordinate3.Z = 0;

            vertex.Normal0 = normalTop;
            vertex.Normal1 = normalRight;
            vertex.Normal2 = normalLeft;
            vertex.Normal3 = normalBottom;

            vertex.Position0.X = posX + 22;
            vertex.Position0.Y = posY - yOffsets.Top;
            vertex.Position1.X = posX + 44;
            vertex.Position1.Y = posY + (22 - yOffsets.Right);
            vertex.Position2.X = posX;
            vertex.Position2.Y = posY + (22 - yOffsets.Left);
            vertex.Position3.X = posX + 22;
            vertex.Position3.Y = posY + (44 - yOffsets.Bottom);

            vertex.Position0.Z = vertex.Position1.Z = vertex.Position2.Z = vertex.Position3.Z = depth;

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            Land.Textures[index] = texture;
        }

        #endregion
    }
}
