// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Utility;

namespace ClassicUO.Replay;

// Cold, mutation-thread-only ownership boundary. Register an owner, not individual counters: new mutable
// fields on these classes are included automatically. Unsupported storage fails admission rather than sharing it.
internal sealed class ReplayStaticModels : IDisposable
{
    private readonly List<(FieldInfo Field, object Previous)> _fields = new();
    private Action _restoreFrameCounters;
    private PacketHandlers _dispatcher;

    internal ReplayStaticModels(Uo.Replay.ReplayRngStream rng)
    {
        try
        {
            _restoreFrameCounters = FrameStats.IsolateReplayCounters();
            Capture(typeof(ClassicUO.Input.Mouse));
            Capture(typeof(ClassicUO.Input.Keyboard));
            Capture(typeof(RandomHelper));
            // Restore/Save evaluate Current and can seed from Random.Shared. Install the declared
            // nonzero words directly; Capture retains even a previously unseeded live thread's state.
            typeof(RandomHelper).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, new RandomHelper.State(rng.S0, rng.S1, rng.S2, rng.S3));
            Capture(typeof(Game.UI.Gumps.GumpLayout));
            // the warn-once set is log hygiene shared with the live session, not replayed world state
            Capture(typeof(ClassicUO.Utility.Logging.Log), "_warned", "_warnSuppressed");
            Capture(typeof(PacketHandlers), "<Handler>k__BackingField");
            Capture(typeof(TileOrder));
            Capture(typeof(Game.Map.Map));
            Capture(typeof(Chunk), nameof(Chunk.StaticTileData));
            Capture(typeof(MapWarmup));
            Capture(typeof(MapObjectRecycler), "_siteNames");
            Capture(typeof(DynamicTileIndex.EntryPool));
            Capture(typeof(FirstSightArt));
            Capture(typeof(Land));
            Capture(typeof(Static));
            Capture(typeof(TextObject));
            Capture(typeof(SelectedObject), "_InternalArea");
            Capture(typeof(WorldEcs));
            Capture(typeof(WornCache));
            Capture(typeof(MobileFadeCheck));
            Capture(typeof(EffectSystem));
            Capture(typeof(GameActions));
            Capture(typeof(MobileAnimationSystem));
            Capture(typeof(MobileFrameCache));
            Capture(typeof(AnimationGroupRules), "HANDS_BASE_ANIMID", "HAND2_BASE_ANIMID");
            Capture(typeof(LayerRuleEval));
            Capture(typeof(EquipDirOrders));
            Capture(typeof(LayerDecision));
            Capture(typeof(LayerCacheCheck));
            Capture(typeof(FunnelCheck));
            Capture(typeof(LookPrefetch));
            Capture(typeof(LookPrefetchCheck));
            Capture(typeof(SpanBuffers));
            SpanBuffers.ModeOverride = SpanBufferMode.New;
            Capture(typeof(Network.Harness.NetTrace));
            Capture(typeof(OplSpreadCheck));
            Capture(typeof(OplDebounceCheck));
            Capture(typeof(LightEmitters));
            Capture(typeof(Game.Map.RenderGroupSession));
            Capture(typeof(Rendering.Diagnostics.RenderStaticMetadataCheck));
            Capture(typeof(RenderDiagnostics.RenderGroupIndexCheck));
            Capture(typeof(RenderDiagnostics.RenderPlacementPatchCheck));
            Capture(typeof(Rendering.Diagnostics.RenderRoofMetadataCheck));
            Capture(typeof(Uo.Pack.RenderPlacementSource));
            Capture(typeof(Loop.VisualDue));
            Capture(typeof(ClassicUO.Assets.MapLoader));
            ClassicUO.Assets.MapLoader.PrefetchEnabled = false;
            _dispatcher = PacketHandlers.SwapReplayHandler();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Capture([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type owner, params string[] borrowed)
    {
        foreach (var field in owner.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.IsLiteral || Array.IndexOf(borrowed, field.Name) >= 0) continue;
            object previous = field.GetValue(null);
            // Readonly scalar configuration and immutable lookup tables are borrowed. Runtime containers in
            // this registry are writable specifically so their previous objects never become replay scratch.
            if (field.IsInitOnly)
            {
                if (previous != null && !field.FieldType.IsValueType && previous is not string && previous is not Delegate)
                    throw new InvalidOperationException($"Replay must classify readonly storage {owner.FullName}.{field.Name}");
                continue;
            }
            _fields.Add((field, previous));
            try
            {
                if (previous is Array array) field.SetValue(null, CloneArray(array));
                else if (previous is LookPrefetch.NoteQueue notes)
                    field.SetValue(null, new LookPrefetch.NoteQueue(notes.Capacity));
                else if (previous is LayerDecision) field.SetValue(null, new LayerDecision());
                else if (previous is MsSamples) field.SetValue(null, new MsSamples());
                else if (previous is System.Runtime.CompilerServices.ConditionalWeakTable<object, RenderGroupSession>)
                    field.SetValue(null, new System.Runtime.CompilerServices.ConditionalWeakTable<object, RenderGroupSession>());
                else if (previous is IEnumerable && previous is not string)
                    field.SetValue(null, EmptyStorage(previous));
                else if (previous is Delegate) field.SetValue(null, null);
                else if (field.FieldType.IsValueType && !IsConfiguration(field)) field.SetValue(null, null);
                // This invalidation token belongs to _static. Reset it with the replay table, then restore
                // the exact live token on every exit; borrowing it would mix live and replay cache state.
                else if (owner == typeof(LightEmitters) && field.Name == "_metadataIdentity") field.SetValue(null, null);
                else if (IsPlacementHasher(field)) field.SetValue(null, null);
                else if (previous == null && (field.FieldType.IsArray || typeof(IEnumerable).IsAssignableFrom(field.FieldType) || typeof(Delegate).IsAssignableFrom(field.FieldType))) { }
                else if (field.FieldType == typeof(Uo.Pack.LayerRules)) { } // immutable loaded rule catalog
                else if (!field.FieldType.IsValueType && field.FieldType != typeof(string))
                {
                    // Selection references are only meaningful in their owning world.
                    if (typeof(BaseGameObject).IsAssignableFrom(field.FieldType) || field.FieldType == typeof(World) || field.FieldType == typeof(Network.Harness.NetTrace) || field.FieldType == typeof(ClassicUO.Utility.Logging.Logger)) field.SetValue(null, null);
                    else throw new InvalidOperationException($"Replay has no isolation policy for {owner.FullName}.{field.Name}");
                }
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException($"Replay isolation policy failed for {owner.FullName}.{field.Name}: {ex.Message}", ex);
            }
        }
    }

    private static bool IsConfiguration(FieldInfo field) =>
        field.Name.Contains("Override", StringComparison.Ordinal) ||
        field.Name is "Enabled" or "Every" or "StepWindows" or "GpuEffectsIgnored" or "MAPS_COUNT" or "PrefetchEnabled";

    private static bool IsPlacementHasher(FieldInfo field) =>
        field.DeclaringType == typeof(Uo.Pack.RenderPlacementSource) && field.Name == "_hasher" && field.FieldType == typeof(IncrementalHash);

    private static object EmptyStorage(object previous) => previous switch
    {
        List<GameObject> => new List<GameObject>(),
        List<AnimationGroupRules.RollRecord> => new List<AnimationGroupRules.RollRecord>(),
        Stack<MobileFrameCache> => new Stack<MobileFrameCache>(),
        Stack<WornCache> => new Stack<WornCache>(),
        Dictionary<ulong, int> => new Dictionary<ulong, int>(),
        Dictionary<uint, (string Op, long At)> => new Dictionary<uint, (string Op, long At)>(),
        Dictionary<(FunnelField, string), long> => new Dictionary<(FunnelField, string), long>(),
        HashSet<uint> => new HashSet<uint>(),
        _ => PacketHandlers.EmptyReplayStorage(previous)
            ?? OplSpreadCheck.EmptyReplayStorage(previous)
            ?? OplDebounceCheck.EmptyReplayStorage(previous)
            ?? MobileFadeCheck.EmptyReplayStorage(previous)
            ?? throw new InvalidOperationException($"Replay has no collection isolation policy for {previous.GetType()}")
    };

    private static Array CloneArray(Array source)
    {
        if (source.Rank != 1 && !source.GetType().GetElementType().IsValueType)
            throw new InvalidOperationException("Replay cannot share multidimensional reference storage");
        var copy = (Array)source.Clone();
        if (source.Rank == 1 && !source.GetType().GetElementType().IsValueType)
        {
            for (int i = 0; i < copy.Length; i++)
            {
                object value = source.GetValue(i);
                copy.SetValue(value switch
                {
                    null => null,
                    Array nested => CloneArray(nested),
                    string text => text,
                    IEnumerable => null,
                    _ => throw new InvalidOperationException($"Replay has no array isolation policy for {value.GetType()}")
                }, i);
            }
        }
        return copy;
    }

    public void Dispose()
    {
        if (_dispatcher != null)
        {
            PacketHandlers.SwapReplayHandler(_dispatcher);
            _dispatcher = null;
        }
        Exception hashFailure = null;
        for (int i = _fields.Count - 1; i >= 0; i--)
        {
            var entry = _fields[i];
            if (IsPlacementHasher(entry.Field))
            {
                // WriteHash resets only at the end. Never consume or dispose the live thread's
                // previous pending hash; only the context created within this replay belongs to us.
                object current = entry.Field.GetValue(null);
                try
                {
                    if (!ReferenceEquals(current, entry.Previous)) (current as IncrementalHash)?.Dispose();
                }
                catch (Exception ex) { hashFailure = ex; }
                finally { entry.Field.SetValue(null, entry.Previous); }
            }
            else entry.Field.SetValue(null, entry.Previous);
        }
        _fields.Clear();
        _restoreFrameCounters?.Invoke();
        _restoreFrameCounters = null;
        if (hashFailure != null) ExceptionDispatchInfo.Capture(hashFailure).Throw();
    }
}
#endif
