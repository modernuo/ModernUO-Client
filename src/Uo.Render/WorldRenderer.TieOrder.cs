namespace Uo.Render;

public sealed unsafe partial class WorldRenderer
{
    public bool ExplicitTieOrder, TieOrderRequested;
    public ILegacyTieSource LegacyTieSource;
    TiePrimitive[] _dynamicTie;
    public TiePrimitive[] DynamicTieBuffer => _dynamicTie ??= new TiePrimitive[_dynamic.Length];
    TieOrderMerge _tieMerge;
    sealed class CachedTieRun
    {
        public long BakeVersion, SourceVersion;
        public TiePrimitive[] Items;
        public int Count;
    }
    Dictionary<uint, CachedTieRun> _tieCache;
    Dictionary<uint, int> _tieIndex;
    Dictionary<uint, LegacyTieKey> _tieFrameKeys;
    public void ClearTieFrameKeys() => _tieFrameKeys?.Clear();
    public void SetTieFrameKey(uint instance, LegacyTieKey key) => (_tieFrameKeys ??= new())[instance] = key;
    TiePrimitive[] _tieDynamics = [];
    TieDraw[] _tieFrame = [];
    static readonly Comparison<TiePrimitive> TieKeyComparison = static (a, b) => a.Key.CompareTo(b.Key);
    static readonly Comparison<TieDraw> TieAlphaComparison = static (a, b) => a.Primary != b.Primary
        ? a.Primary.CompareTo(b.Primary) : a.Order.CompareTo(b.Order);
    public long TieOutOfDomain, TieMissingReference, TieSceneryRebuilds, TieMergeComparisons;
    public int TieFrameOutOfDomain { get; private set; }
    public int TieFrameMissingReference { get; private set; }

    /// <summary>Resolve metadata readiness before any dynamic emitter selects its depth encoding.</summary>
    public bool PrepareTieMetadata(bool explicitRequested, bool checker)
    {
        bool collect = explicitRequested || checker;
        bool ready = Chunks.SetTieMetadataEnabled(collect);
        if (!collect)
        {
            _dynamicTie = null;
            _tieMerge = null; _tieCache = null; _tieIndex = null; _tieFrameKeys = null;
            _tieDynamics = []; _tieFrame = [];
            TieFrameOutOfDomain = TieFrameMissingReference = 0;
        }
        return explicitRequested && ready;
    }

    void BuildExplicitTieFrame(ref Renderer.FrameInput input)
    {
        if (!Chunks.TieMetadataReady)
        {
            if (ExplicitTieOrder) input.StreamOnly = true;
            return;
        }
        _tieMerge ??= new(); _tieCache ??= new(); _tieIndex ??= new();
        _tieMerge.Begin(); _tieIndex.Clear();
        TieFrameOutOfDomain = TieFrameMissingReference = 0;
        int camera = TieDepth.Primary(input.Uniforms.CamDepth, ExplicitTieOrder);
        int dynamicCount = 0;
        int dynamicNeed = checked(_dynCount + (_tieFrameKeys?.Count ?? 0));
        if (_tieDynamics.Length < dynamicNeed)
            Array.Resize(ref _tieDynamics, checked((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)dynamicNeed)));
        for (int c = 0; c < _chunkCount; c++)
        {
            uint first = _table[c].First;
            int count = (int)((c + 1 < _chunkCount ? _table[c + 1].Prefix : (uint)_instances) - _table[c].Prefix);
            if (count == 0) continue;
            ref readonly var origin = ref Chunks.TieDataAt(first);
            long source = LegacyTieSource?.Revision(origin.TileX, origin.TileY) ?? -1;
            long bake = Chunks.TieVersion(first);
            if (!_tieCache.TryGetValue(first, out var run)) _tieCache.Add(first, run = new());
            if (run.Items == null || run.BakeVersion != bake || run.SourceVersion != source || source < 0 || run.Count != count)
            {
                if (run.Items == null || run.Items.Length < count) run.Items = new TiePrimitive[count];
                run.Count = 0;
                var keys = Chunks.ObjectKeysForFirst(first, count);
                for (int i = 0; i < count; i++)
                {
                    uint gi = first + (uint)i;
                    ref readonly var data = ref Chunks.TieDataAt(gi);
                    if (!data.Present || LegacyTieSource == null || !LegacyTieSource.TryKey(in data, keys[i], out var key))
                    { TieMissingReference++; TieFrameMissingReference++; continue; }
                    ref readonly var instance = ref Chunks.CpuInstanceAt(gi);
                    bool waterCopy = (instance.Flags & SpriteInstance.FlagLit) == 0 && (instance.Light & SpriteInstance.LightWobble) != 0;
                    key = key with { Layer = waterCopy ? 1 : 0 };
                    run.Items[run.Count++] = new(gi, data.Primary, data.TileX, data.Ordinal, key, gi + 1);
                }
                run.Items.AsSpan(0, run.Count).Sort(TieKeyComparison);
                run.BakeVersion = bake; run.SourceVersion = source;
                TieSceneryRebuilds++;
            }
            // Projection admission varies with the camera, never with a wrapped X/rank mask. Reject in the shader too.
            int segment = 0;
            for (int i = 0; i < run.Count; i++)
            {
                var primitive = run.Items[i];
                ref readonly var sprite = ref Chunks.CpuInstanceAt(primitive.Instance);
                bool admitted = TieDepth.TryProject(primitive.Primary, camera, out _);
                run.Items[i] = primitive with
                {
                    CompatibilityDepth = sprite.Depth,
                    CompatibilityOrder = checked((int)_table[c].Prefix + (int)(primitive.Instance - first)),
                    Opaque = admitted && !sprite.Translucent && sprite.Alpha != 0
                };
                if (!admitted) { TieOutOfDomain++; TieFrameOutOfDomain++; }
                if (_tieFrameKeys != null && _tieFrameKeys.TryGetValue(primitive.Instance, out var frameKey))
                {
                    _tieMerge.AddRun(run.Items, i - segment, segment);
                    _tieDynamics[dynamicCount++] = run.Items[i] with { Key = frameKey };
                    segment = i + 1;
                }
            }
            _tieMerge.AddRun(run.Items, run.Count - segment, segment);
        }
        for (int i = 0; i < _dynCount; i++)
        {
            var p = DynamicTieBuffer[i];
            _tieDynamics[dynamicCount++] = p with { Instance = _dynFirst + (uint)i, CompatibilityDepth = _dynamic[i].Depth, CompatibilityOrder = _instances + i, Opaque = !_dynamic[i].Translucent && _dynamic[i].Alpha != 0 };
            if (!TieDepth.TryProject(p.Primary, camera, out _)) { TieOutOfDomain++; TieFrameOutOfDomain++; }
        }
        _tieDynamics.AsSpan(0, dynamicCount).Sort(TieKeyComparison);
        _tieMerge.AddRun(_tieDynamics, dynamicCount);
        _tieMerge.Build();
        TieMergeComparisons = _tieMerge.Comparisons;
#if MUOC_DEVTOOLS
        Diagnostics.TieOrderCheck.Observe(_tieMerge.Primitives, _tieMerge.Draws, ExplicitTieOrder, TieOutOfDomain, TieMissingReference, TieOrderRequested);
#endif
        if (!ExplicitTieOrder) return;
        if (TieFrameOutOfDomain != 0 || TieFrameMissingReference != 0) input.StreamOnly = true;
        int opaqueCount = _tieMerge.Count;
        int need = checked(opaqueCount + _transCount);
        if (_tieFrame.Length < need) Array.Resize(ref _tieFrame, checked((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)need)));
        _tieMerge.Draws.CopyTo(_tieFrame);
        for (int i = 0; i < opaqueCount; i++)
            if (!TieDepth.TryProject(_tieFrame[i].Primary, camera, out _)) _tieFrame[i] = _tieFrame[i] with { Order = 0 };
        for (int i = 0; i < opaqueCount; i++) _tieIndex[_tieFrame[i].Instance] = i;
        int alphaCount = 0;
        for (int i = 0; i < _transCount; i++)
            if (_tieIndex.TryGetValue(_trans[i], out int at)) _tieFrame[opaqueCount + alphaCount++] = _tieFrame[at];
        _tieFrame.AsSpan(opaqueCount, alphaCount).Sort(TieAlphaComparison);
        int runs = 0;
        for (int i = 0; i < alphaCount; i++)
        {
            var entry = _tieFrame[opaqueCount + i];
            uint dynamic = entry.Instance - _dynFirst;
            var blend = dynamic < (uint)_dynCount ? _dynamic[dynamic].Blend : InstanceBlend.Normal;
            if (blend == InstanceBlend.Screen) blend = InstanceBlend.NormalOrdered;
            if (runs > 0 && _transRuns[runs - 1].Blend == blend) _transRuns[runs - 1].Count++;
            else _transRuns[runs++] = new TransRun { Start = i, Count = 1, Blend = blend };
        }
        input.TieDraws = _tieFrame; input.TieOpaqueCount = opaqueCount; input.TieAlphaCount = alphaCount;
        input.TransRunCount = runs;
        if ((Frame & 63) == 0)
            foreach (var pair in _tieCache)
                if (Chunks.TieVersion(pair.Key) < 0) _tieCache.Remove(pair.Key);
    }
}
