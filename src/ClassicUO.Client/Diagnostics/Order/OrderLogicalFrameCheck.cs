#if CUO_DEVTOOLS
// Samples logical object splits and CPU/GPU verdict parity; CUO_ORDER_CHECK=1 (aliases in OrderInvariantCheck).
// Lifetime: LONG-LIVED. Read-only submitted geometry; bounded samples are never a pixel proof.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Render;

namespace ClassicUO.OrderDiagnostics;

internal enum OrderMissing { ReferenceBudget, Preview, Unsupported, Capture, RankBudget, Effect, Scaled, MeshBudget, MeshSource, DuplicateMesh, ChunkUnavailable, UnvisitedChunk, Submission, TieBudget, RecipeBudget, CpuRecipe, CpuReference, ObjectCapacity, PartCapacity, MembershipBudget, MultiUnbound, PairBudget, PartBudget, Count }

internal static partial class OrderLogicalFrameCheck
{
    private sealed class State
    {
        internal readonly OrderLogicalScene LegacyScene = new(), GpuScene = new();
        internal OrderLogicalScene Scene;
        internal readonly OrderLogicalObjects Objects = new();
        internal readonly Dictionary<GameObject, LegacyTieKey> References = new(OrderLogicalObjects.ObjectBudget, ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<uint, TieDraw> SubmittedOrders = new(OrderLogicalScene.MaxParts);
        internal readonly Dictionary<uint, uint> ChunkPrefixes = new(MeshBudget);
        internal readonly Dictionary<Mobile, bool> NearStrips = new(OrderLogicalObjects.ObjectBudget, ReferenceEqualityComparer.Instance);
        internal readonly long[] WindowSamples = new long[2], WindowIncomplete = new long[2], WindowPartial = new long[2], WindowUnsupported = new long[2];
        internal readonly int[] WindowSwitches = new int[2];
        internal readonly bool[] WindowMixed = new bool[2];
        internal readonly LegacyCapture Capture = new();
        internal World World;
        internal List<Chunk> Chunks;
        internal WorldRenderer Gpu;
        internal int OffX, OffY, Visits, Layers, MaxZ, MaxGroundZ;
        internal readonly long[] Missing = new long[(int)OrderMissing.Count];
        internal readonly long[][] WindowMissing = [new long[(int)OrderMissing.Count], new long[(int)OrderMissing.Count]];
        internal uint Camera;
        internal uint EffectGpuKey;
        internal float EffectCpuDepth;
        internal Rectangle EffectBounds;
        internal bool EffectValid, Presentable;
        internal int Captured;
        internal long Sequence;
        internal bool Explicit, Land, NoRoofs;
    }
    private static State _state;
    private static bool _active;
    private static long _nextSample, _nextLogicalSummary, _samples, _skippedFrames, _unsupported, _incompleteFrames;
    private static int _logicalDetails, _chunkCursor;

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Begin(World world, List<Chunk> chunks, int offX, int offY, WorldRenderer gpu, uint camera, bool land, int maxZ, int maxGroundZ, bool noRoofs)
    {
        if (OrderInvariantCheck.On) BeginCold(world, chunks, offX, offY, gpu, camera, land, maxZ, maxGroundZ, noRoofs);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BeginCold(World world, List<Chunk> chunks, int offX, int offY, WorldRenderer gpu, uint camera, bool land, int maxZ, int maxGroundZ, bool noRoofs)
    {
        Abort();
        long now = Environment.TickCount64;
        if (now < _nextSample) { _skippedFrames++; return; }
        _nextSample = now + 200;
        _state ??= new();
        var s = _state;
        s.Scene = gpu == null ? s.LegacyScene : s.GpuScene;
        s.World = world; s.Chunks = chunks; s.Gpu = gpu; s.Camera = camera;
        s.OffX = offX; s.OffY = offY; s.Visits = s.Layers = 0; Array.Clear(s.Missing); ResetEffect(); s.Sequence = 0;
        s.Explicit = GpuDepthKey.On; s.Land = land;
        s.MaxZ = maxZ; s.MaxGroundZ = maxGroundZ; s.NoRoofs = noRoofs;
        _samples++;
        int renderer = gpu == null ? 0 : 1;
        int switches = SwitchStamp();
        if (s.WindowSamples[renderer] == 0) s.WindowSwitches[renderer] = switches;
        else if (s.WindowSwitches[renderer] != switches) s.WindowMixed[renderer] = true;
        s.WindowSamples[renderer]++;
        // These models write per-pixel depth/coverage. A scalar rectangle answer would be false evidence.
        _active = !DepthModel.On && !land;
        if (!_active) { _unsupported++; s.WindowUnsupported[gpu == null ? 0 : 1]++; Summary(now); Release(); return; }
        s.Objects.Begin(world);
        if (gpu != null) gpu.OrderCheckSubmission = Submitted;
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ReferenceLists(List<GameObject> statics, List<GameObject> animations,
        List<GameObject> effects, List<GameObject> transparent, RenderLists owner = null)
    {
        if (OrderInvariantCheck.On) ReferenceListsCold(statics, animations, effects, transparent, owner);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReferenceListsCold(List<GameObject> statics, List<GameObject> animations,
        List<GameObject> effects, List<GameObject> transparent, RenderLists owner = null)
    {
        if (!_active) return;
        bool split = effects.Count != 0;
        for (int i = 0; !split && i < Math.Min(transparent.Count, OrderLogicalObjects.ObjectBudget); i++)
            split = transparent[i] is GameEffect;
        ReferenceList(statics, LegacyTieStage.Statics, owner, split);
        ReferenceList(animations, LegacyTieStage.Animations, owner, split);
        ReferenceList(effects, LegacyTieStage.Effects, owner, split);
        ReferenceList(transparent, LegacyTieStage.Transparent, owner, split);
    }

    private static void ReferenceList(List<GameObject> list, int stage, RenderLists owner, bool split)
    {
        var s = _state;
        for (int i = 0; i < list.Count; i++)
        {
            if (++s.Visits > OrderLogicalObjects.ObjectBudget) { Miss(OrderMissing.ReferenceBudget); return; }
            var obj = list[i];
            if (owner?.IsMeshShadowOnly(obj) == true) continue;
            int effective = stage == LegacyTieStage.Transparent && split
                && (obj is Static st && st.HasOpaqueWorldSprite || obj is Multi m && m.HasOpaqueWorldSprite)
                ? LegacyTieStage.TransparentOpaque : stage;
            s.References[obj] = stage == LegacyTieStage.Statics
                ? GpuWorldRenderer.ObjectTieKey(obj, stage, mesh: false) : new(effective, 0, 0, i);
        }
    }

    private static LegacyTieKey CpuTie(GameObject obj, int layer, out bool known)
    {
        var s = _state;
        if (s.References.TryGetValue(obj, out var key)) { known = true; return key with { Layer = layer }; }
        if (obj.InChunkMesh && obj.MeshSpriteIndex >= 0)
        {
            known = true;
            return GpuWorldRenderer.ObjectTieKey(obj, LegacyTieStage.Statics, layer);
        }
        // Cached items are omitted from the lists; the retained CPU static walk key is authoritative.
        known = obj is Item or Multi or Static;
        return GpuWorldRenderer.ObjectTieKey(obj, obj.AlphaHue == 255 ? LegacyTieStage.Statics : LegacyTieStage.Transparent, layer, mesh: false);
    }

    private static void Add(GameObject obj, Rectangle bounds, float cpuDepth, uint gpuKey, int layer, bool comparable = true, int gpuSource = -1, bool baked = false, long gpuSequence = 0, bool opaque = true)
    {
        var s = _state;
        if (!s.Objects.Resolve(obj, s.Scene, out var id, out int categories)) return;
        var info = Info(obj);
        var tie = CpuTie(obj, layer, out bool known);
        if (!known) Miss(OrderMissing.CpuReference);
        // Effects already have a richer retained checker. A generic pair must preserve its ordered key.
        var part = new OrderPart(bounds, cpuDepth, gpuKey, tie, baked ? gpuSequence : long.MaxValue - s.Sequence++, comparable && known,
            obj is GameEffect, Source: info, Mobile: obj is Mobile, GpuSource: gpuSource, Baked: baked,
            Opaque: opaque, PackedTieKnown: !baked || s.Gpu != null);
        part = Proof(obj, part);
        s.Scene.Add(id, categories, info, part);
    }

    private static void Truncated(GameObject obj)
    {
        if (_state.Objects.Resolve(obj, _state.Scene, out var id, out _)) _state.Scene.MarkIncomplete(id);
        _state.Scene.DroppedParts++;
    }

    private static OrderObjectInfo Info(GameObject obj) => new(obj is Entity e ? e.Serial : 0, obj.Graphic, obj.X, obj.Y, obj.Z);

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void GpuObject(GameObject obj, ReadOnlySpan<SpriteInstance> instances, int offX, int offY, bool probe, int source = -1, float baseDepth = float.NaN)
    {
        if (OrderInvariantCheck.On) GpuObjectCold(obj, instances, offX, offY, probe, source, baseDepth);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GpuObjectCold(GameObject obj, ReadOnlySpan<SpriteInstance> instances, int offX, int offY, bool probe, int source = -1, float baseDepth = float.NaN)
    {
        if (!_active || _state.Gpu == null || probe) return;
        if (obj is Item { Serial: 0 }) { Miss(OrderMissing.Preview); return; }
        for (int index = 0; index < instances.Length; index++)
        {
            ref readonly var instance = ref instances[index];
            if (_state.Scene.PartCount >= OrderLogicalScene.MaxParts) { Truncated(obj); break; }
            if (instance.Mode == HueMode.Shadow || instance.Alpha == 0) continue;
            float depth = CpuDepth(obj, index, instances.Length, baseDepth);
            if (!float.IsFinite(depth)) Miss(OrderMissing.CpuRecipe);
            uint key = obj is GameEffect && !instance.HasEffectOrderedDepth ? GpuDepthKey.Promote(instance.Depth) : instance.Depth;
            int shear = (instance.Flags & SpriteInstance.FlagDeform) != 0 ? (sbyte)(instance.Corners >> 16) : 0;
            Add(obj, new(instance.X - offX + Math.Min(0, shear), instance.Y - offY,
                instance.Width + Math.Abs(shear), instance.Height), depth, key, index,
                float.IsFinite(depth), source < 0 ? -1 : source + index, opaque: !instance.Translucent && !_state.Gpu.CotApplies(in instance));
        }
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void End(bool submitted = true, int captured = 0)
    {
        if (OrderInvariantCheck.On) EndCold(submitted, captured);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void EndCold(bool submitted = true, int captured = 0)
    {
        if (!_active) return;
        var s = _state;
        try
        {
            if (!submitted) { _incompleteFrames++; s.WindowIncomplete[s.Gpu == null ? 0 : 1]++; Summary(Environment.TickCount64); return; }
            if (s.Gpu != null)
                foreach (ref readonly var chunk in s.Gpu.OrderCheckChunks)
                {
                    if (s.ChunkPrefixes.Count == MeshBudget) { Miss(OrderMissing.MeshBudget); break; }
                    s.ChunkPrefixes[chunk.First] = chunk.Prefix;
                }
            CollectMeshes();
            Miss(OrderMissing.UnvisitedChunk, s.ChunkPrefixes.Count);
            if (s.Gpu != null) UpdateSubmission(captured);
            s.Scene.Analyze(s.Camera, s.Explicit, (MobileWallOrder.On ? OrderAllowance.MobileWall : 0)
                | (MobileStripOrder.On ? OrderAllowance.MobileStrip : 0));
            Miss(OrderMissing.ObjectCapacity, s.Scene.DroppedObjects);
            Miss(OrderMissing.PartCapacity, s.Scene.DroppedParts);
            Miss(OrderMissing.MembershipBudget, s.Objects.Dropped);
            Miss(OrderMissing.MultiUnbound, s.Objects.MissingMulti);
            if (s.Scene.PairVisits >= OrderLogicalScene.PairBudget) Miss(OrderMissing.PairBudget);
            if (s.Scene.PartVisits >= OrderLogicalScene.PartBudget) Miss(OrderMissing.PartBudget);
            bool partial = HasMissing(s.Missing) || s.Scene.IncompletePairs != 0;
            if (partial) s.WindowPartial[s.Gpu == null ? 0 : 1]++;
            if (s.Scene.FlagCategories != 0 && _logicalDetails++ < 64)
            {
                var r = s.Scene.LastFlag;
                Log.Info($"[order-logical-detail] renderer={(s.Gpu == null ? "Legacy" : "Gpu")} categories={s.Scene.FlagCategories} logical_a={s.Scene.FlagIdentityA} logical_b={s.Scene.FlagIdentityB} a={s.Scene.FlagA} b={s.Scene.FlagB} cpu={r.Cpu} gpu={r.Gpu} parity={r.Parity} allowed={r.Allowed} rule={RuleName(r.Rule)} incomplete={r.Incomplete} {s.Scene.WitnessText} equipment_a={Equipment(s.Scene.FlagA)} equipment_b={Equipment(s.Scene.FlagB)} {Switches()}");
            }
            Summary(Environment.TickCount64);
        }
        finally { Abort(); }
    }

    private static int SwitchStamp() => (Settings.GlobalSettings?.RenderMetadata == true ? 1 : 0)
        | (Settings.GlobalSettings?.RenderGroupMetadata == true ? 2 : 0) | (MobileWallOrder.On ? 4 : 0)
        | (MobileStripOrder.On ? 8 : 0) | (EffectMobileOrder.On ? 16 : 0) | (DepthModel.On ? 32 : 0)
        | (LandSurfaceClip.Requested ? 64 : 0) | (GpuDepthKey.Configured ? 128 : 0)
        | (GpuDepthKey.On ? 256 : 0) | (Settings.GlobalSettings?.LegacyChunkItems == true ? 512 : 0);

    private static string Switches() => $"metadata={Settings.GlobalSettings?.RenderMetadata == true} groups={Settings.GlobalSettings?.RenderGroupMetadata == true} wall={MobileWallOrder.On} strip={MobileStripOrder.On} effect={EffectMobileOrder.On} legacy_items={Settings.GlobalSettings?.LegacyChunkItems == true} depth_model={DepthModel.On} land_clip={LandSurfaceClip.Requested} tie_requested={GpuDepthKey.Configured} tie_effective={GpuDepthKey.On}";

    private static void Summary(long now)
    {
        if (now < _nextLogicalSummary) return;
        _nextLogicalSummary = now + 2000;
        var s = _state;
        int renderer = s.Gpu == null ? 0 : 1;
        Log.Info($"[order-logical-budget] renderer={(s.Gpu == null ? "Legacy" : "Gpu")} sample_ms=200 samples={_samples} skipped_frames={_skippedFrames} unsupported_model_samples={_unsupported} incomplete_frames={_incompleteFrames} window_samples={s.WindowSamples[renderer]} window_incomplete_frames={s.WindowIncomplete[renderer]} window_partial_samples={s.WindowPartial[renderer]} window_unsupported_samples={s.WindowUnsupported[renderer]} window_mixed_switches={s.WindowMixed[renderer]} objects={s.Scene.UnitCount}/{OrderLogicalScene.MaxObjects} parts={s.Scene.PartCount}/{OrderLogicalScene.MaxParts} pair_visits={s.Scene.PairVisits}/{OrderLogicalScene.PairBudget} part_visits={s.Scene.PartVisits}/{OrderLogicalScene.PartBudget} dropped_objects={s.Scene.DroppedObjects} dropped_parts={s.Scene.DroppedParts} missing_by_cause={MissingText(s.Missing)} window_missing_by_cause={MissingText(s.WindowMissing[renderer])} membership_dropped={s.Objects.Dropped} multi_unbound={s.Objects.MissingMulti} authored_members={s.Objects.Authored} house_members={s.Objects.HouseMembers} {Switches()}");
        for (int i = 0; i < s.Scene.Counts.Length; i++)
        {
            ref readonly var c = ref s.Scene.Counts[i];
            var previous = s.Scene.ReportedCounts[i];
            Log.Info($"[order-logical-summary] renderer={(s.Gpu == null ? "Legacy" : "Gpu")} category={(OrderCategory)i} parity_scope={ParityScope(s.Gpu != null)} cumulative_mixed_switch_history=true pairs={c.Pairs} split_cpu={c.SplitCpu} split_gpu={c.SplitGpu} allowed={c.Allowed} parity={c.Parity} incomplete={c.Incomplete} complete_pairs={c.CompletePairs} intra_pairs={c.IntraPairs} intra_parity={c.IntraParity} intra_incomplete={c.IntraIncomplete} window_complete_pairs={c.CompletePairs - previous.CompletePairs} window_intra_complete={c.IntraComplete - previous.IntraComplete} window_intra_parity={c.IntraParity - previous.IntraParity} window_intra_incomplete={c.IntraIncomplete - previous.IntraIncomplete} window_pairs={c.Pairs - previous.Pairs} window_unexpected_cpu={c.UnexpectedCpu - previous.UnexpectedCpu} window_unexpected_gpu={c.UnexpectedGpu - previous.UnexpectedGpu} window_parity={c.Parity - previous.Parity} window_incomplete_pairs={c.Incomplete - previous.Incomplete} {Switches()}");
            s.Scene.ReportedCounts[i] = c;
        }
        s.WindowSamples[renderer] = s.WindowIncomplete[renderer] = s.WindowPartial[renderer] = s.WindowUnsupported[renderer] = 0;
        s.WindowMixed[renderer] = false;
        Array.Clear(s.WindowMissing[renderer]);
    }

    [Conditional("CUO_DEVTOOLS")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Abort()
    {
        if (OrderInvariantCheck.On) AbortCold();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbortCold()
    {
        _active = false;
        if (_state == null) return;
        RestoreCapture(); ResetEffect();
        _state.Scene.Clear(); _state.Objects.Clear(); _state.References.Clear();
        _state.SubmittedOrders.Clear(); _state.ChunkPrefixes.Clear();
        _state.NearStrips.Clear();
        Release();
    }
    private static void Miss(OrderMissing cause, int count = 1)
    {
        _state.Missing[(int)cause] += count;
        _state.WindowMissing[_state.Gpu == null ? 0 : 1][(int)cause] += count;
    }

    internal static string ParityScope(bool gpu) => gpu ? "cross-renderer" : "tie-only";

    private static bool HasMissing(long[] counts)
    {
        foreach (long count in counts) if (count != 0) return true;
        return false;
    }

    private static string MissingText(long[] counts)
    {
        var text = new System.Text.StringBuilder(256);
        for (int i = 0; i < counts.Length; i++)
        {
            if (i != 0) text.Append(',');
            text.Append((OrderMissing)i).Append(':').Append(counts[i]);
        }
        return text.ToString();
    }

    private static void ResetEffect()
    {
        _state.EffectValid = false; _state.EffectBounds = default;
        _state.EffectGpuKey = 0; _state.EffectCpuDepth = float.NaN;
    }

    private static void Release()
    {
        if (_state.Gpu != null) _state.Gpu.OrderCheckSubmission = null;
        _state.World = null; _state.Chunks = null; _state.Gpu = null;
    }
}
#endif
