using System.Collections.Generic;
using MUOC.Game.GameObjects;
using Uo.Render;

namespace MUOC.Game.Scenes;

internal partial class RenderLists
{
    private Dictionary<GameObject, LegacyTieKey> _tieReference, _tieShadowReference;
    private List<(Static Caster, int Before)> _tieMeshShadows;
    private HashSet<Static> _tieShadowSeen;

    internal void RecordTieMeshShadow(Static caster)
    {
        if (!GpuDepthKey.Collect || !caster.InChunkMesh || IsMeshShadowOnly(caster)) return;
        _tieMeshShadows ??= new(); _tieShadowSeen ??= new(ReferenceEqualityComparer.Instance);
        if (_tieShadowSeen.Add(caster)) _tieMeshShadows.Add((caster, _transparentObjects.Count));
    }

    internal void ClearTieReference()
    {
        _tieReference?.Clear(); _tieShadowReference?.Clear(); _tieMeshShadows?.Clear(); _tieShadowSeen?.Clear();
    }

    internal void BuildTieReference()
    {
#if MUOC_DEVTOOLS
        if (MUOC.OrderDiagnostics.OrderInvariantCheck.On) MUOC.OrderDiagnostics.OrderLogicalFrameCheck.ReferenceLists(_statics, _animations, _effects, _transparentObjects, this);
#endif
        if (!GpuDepthKey.Collect) return;
        _tieReference ??= new(ReferenceEqualityComparer.Instance);
        _tieReference.Clear();
        void Record(List<GameObject> objects, int stage)
        {
            for (int i = 0; i < objects.Count; i++)
                _tieReference[objects[i]] = stage == LegacyTieStage.Statics
                    ? GpuWorldRenderer.ObjectTieKey(objects[i], stage, mesh: false)
                    : new LegacyTieKey(stage, 0, 0, i);
        }
        Record(_tiles, LegacyTieStage.FlatLand);
        Record(_stretchedTiles, LegacyTieStage.StretchedLand);
        Record(_statics, LegacyTieStage.Statics);
        Record(_animations, LegacyTieStage.Animations);
        Record(_effects, LegacyTieStage.Effects);
        _tieShadowReference ??= new(ReferenceEqualityComparer.Instance);
        _tieShadowReference.Clear();
        bool split = HasWorldEffectsNormal(_effects, _transparentObjects) || StableTieOrder.On;
        int shadow = 0, index = 0;
        for (int i = 0; i <= _transparentObjects.Count; i++)
        {
            while (_tieMeshShadows != null && shadow < _tieMeshShadows.Count && _tieMeshShadows[shadow].Before <= i)
            {
                var caster = _tieMeshShadows[shadow++].Caster;
                if (!IsMeshShadowOnly(caster)) _tieShadowReference[caster] = new(LegacyTieStage.Transparent, 0, 0, index++);
            }
            if (i == _transparentObjects.Count) continue;
            var obj = _transparentObjects[i];
            var late = new LegacyTieKey(LegacyTieStage.Transparent, 0, 0, index++);
            if (IsMeshShadowOnly(obj)) { _tieShadowReference[obj] = late; continue; }
            bool opaqueStatic = split && obj is Static st && st.HasOpaqueWorldSprite;
            bool opaqueMulti = split && obj is Multi multi && multi.HasOpaqueWorldSprite;
            _tieReference[obj] = opaqueStatic || opaqueMulti ? late with { Stage = LegacyTieStage.TransparentOpaque } : late;
            if (opaqueStatic) _tieShadowReference[obj] = late;
        }
    }

    internal bool TryTieShadowReference(GameObject obj, out LegacyTieKey key)
    {
        key = default;
        return _tieShadowReference != null && _tieShadowReference.TryGetValue(obj, out key);
    }

    internal bool TryTieReference(GameObject obj, out LegacyTieKey key)
    {
        key = default;
        return _tieReference != null && _tieReference.TryGetValue(obj, out key);
    }

    internal void ApplyBakedTieReference(WorldRenderer world)
    {
        world.ClearTieFrameKeys();
        if (_tieReference == null) return;
        System.Span<int> locals = stackalloc int[8];
        foreach (var pair in _tieReference)
        {
            var obj = pair.Key;
            if (obj is not (Static or Land)) continue;
            bool isStatic = obj is Static;
            int matches = world.Chunks.FindObject(obj.X, obj.Y, isStatic, obj.Z,
                obj is Static st ? st.OriginalGraphic : 0, out int slot, locals,
                obj is Static duplicate ? GpuWorldRenderer.StaticMatchOrdinal(duplicate) : -1);
            for (int i = 0; i < matches; i++)
            {
                uint gi = (uint)(world.Chunks.FirstInstance(slot) + locals[i]);
                ref readonly var sprite = ref world.Chunks.CpuInstanceAt(gi);
                bool water = (sprite.Flags & SpriteInstance.FlagLit) == 0 && (sprite.Light & SpriteInstance.LightWobble) != 0;
                world.SetTieFrameKey(gi, pair.Value with { Layer = water ? 1 : 0 });
            }
        }
    }
}

internal sealed partial class GameScene
{
    internal bool TryTieShadowReference(GameObject obj, out LegacyTieKey key)
    {
        key = default;
        return _renderLists != null && _renderLists.TryTieShadowReference(obj, out key);
    }
    internal bool TryTieReference(GameObject obj, out LegacyTieKey key)
    {
        key = default;
        return _renderLists != null && _renderLists.TryTieReference(obj, out key);
    }
    internal void ApplyBakedTieReference(WorldRenderer world) => _renderLists.ApplyBakedTieReference(world);
}
