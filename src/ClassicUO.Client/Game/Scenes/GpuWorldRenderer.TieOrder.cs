using System;
using ClassicUO.Game.GameObjects;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal sealed partial class GpuWorldRenderer : ILegacyTieSource
{
    private TiePrimitive[] _tieDynamic;
    private GameObject[] _tieObjects;
    private bool _tieAdmissionLogged;
    private uint _tieOwner;
    internal int TieStage = LegacyTieStage.Statics;

    internal static LegacyTieKey ObjectTieKey(GameObject obj, int stage, int layer = 0, bool mesh = true)
    {
        if (mesh && stage < LegacyTieStage.Transparent && obj.InChunkMesh && obj.MeshSpriteIndex >= 0 && obj is Static or Multi or Land)
            return new(obj is Land ? LegacyTieStage.MeshLand : LegacyTieStage.MeshStatics, obj.X >> 3, obj.Y >> 3, obj.MeshSpriteIndex, Layer: layer);
        var tile = Map.TileOrder.Key(obj);
        return new(stage, obj.X >> 3, obj.Y >> 3, (obj.X & 7) * 8 + (obj.Y & 7),
            tile.Priority, tile.Rank, tile.Seq, layer);
    }

    private void StampTieObject(GameObject obj, int start, int count)
    {
        if (!GpuDepthKey.Collect || count == 0) return;
        if (_tieDynamic == null || _tieDynamic.Length < _dynamic.Length)
        {
            Array.Resize(ref _tieDynamic, _dynamic.Length);
            Array.Resize(ref _tieObjects, _dynamic.Length);
        }
        uint owner = checked(0x80000000u + ++_tieOwner);
        if (GpuDepthKey.On && obj is Static st)
        {
            for (int i = start; i < start + count; i++)
                if (_dynamic[i].Mode != HueMode.Shadow)
                {
                    _world.SetStaticOverride(st.X, st.Y, st.Z, st.OriginalGraphic, 255, true, 0, false, StaticMatchOrdinal(st));
                    break;
                }
        }
        int ordinal = 0;
        for (var p = (obj as Static)?.TPrevious; p != null && p.PriorityZ == obj.PriorityZ; p = p.TPrevious) ordinal++;
        for (int i = start; i < start + count; i++)
        {
            _tieObjects[i] = obj;
            LegacyTieKey key;
            if (TieStage == LegacyTieStage.Preview) key = ObjectTieKey(obj, LegacyTieStage.Preview, mesh: false);
            else if (_dynamic[i].Mode == HueMode.Shadow && _scene != null && _scene.TryTieShadowReference(obj, out key)) { }
            else if (obj.InChunkMesh && _dynamic[i].Mode == HueMode.Shadow)
                key = ObjectTieKey(obj, LegacyTieStage.Transparent, mesh: false);
            else if (_scene == null || !_scene.TryTieReference(obj, out key))
                key = ObjectTieKey(obj, obj.AlphaHue != 255 && !obj.InChunkMesh ? LegacyTieStage.Transparent : TieStage);
            _tieDynamic[i] = new((uint)i, GpuDepthKey.Primary(_dynamic[i].Depth), obj.X, ordinal,
                key with { Layer = i - start }, owner);
        }
    }

    internal void StampCachedTieObject(GameObject obj, int start, int count) => StampTieObject(obj, start, count);

    long ILegacyTieSource.Revision(int tileX, int tileY) => _scene?.TieRevision(tileX, tileY) ?? -1;
    bool ILegacyTieSource.TryKey(in BakedTieData data, uint objectKey, out LegacyTieKey key)
    {
        key = default;
        return _scene != null && _scene.TryBakedTieKey(in data, objectKey, out key);
    }
}

internal sealed partial class GameScene
{
    internal long TieRevision(int x, int y)
    {
        var chunk = _world.Map?.GetChunk(x, y, false);
        return chunk == null || chunk.Mesh.IsDirty ? -1 : chunk.Mesh.TieRevision;
    }

    internal bool TryBakedTieKey(in BakedTieData data, uint objectKey, out LegacyTieKey key)
    {
        key = default;
        if (!data.Present) return false;
        // Only configured B-on frames may demand art-margin sources. Checker-only resolution must
        // retain the base lookup: extra DrawPending work would prolong a B-off presentation hold.
        var chunk = GpuDepthKey.Configured
            ? _world.Map?.GetChunkForTieReference(data.TileX >> 3, data.TileY >> 3)
            : _world.Map?.GetChunk(data.TileX, data.TileY, false);
        if (chunk == null || chunk.Mesh.IsDirty) return false;
        bool isStatic = (objectKey & (1u << 24)) != 0;
        int z = (sbyte)(objectKey >> 16), graphic = (ushort)objectKey, match = 0;
        for (var obj = chunk.GetHeadObject(data.TileX & 7, data.TileY & 7); obj != null; obj = obj.TNext)
        {
            if (isStatic ? obj is not Static st || st.Z != z || st.OriginalGraphic != graphic : obj is not Land) continue;
            if (match++ != data.MatchOrdinal) continue;
            key = GpuWorldRenderer.ObjectTieKey(obj, isStatic ? (obj.AlphaHue == 255 ? LegacyTieStage.Statics : LegacyTieStage.Transparent) : ((Land)obj).IsStretched ? LegacyTieStage.StretchedLand : LegacyTieStage.FlatLand);
            return true;
        }
        return false;
    }
}
