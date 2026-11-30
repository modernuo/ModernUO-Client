// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;

namespace ClassicUO.Replay;

// T3 owns world/profile/dispatcher/static isolation. These are the additional update/draw session owners.
internal sealed class ReplayResetAudit : IDisposable
{
    internal const ushort InventoryVersion = 1;
    private readonly Settings _previousSettings = Settings.GlobalSettings;
    private readonly bool _previousAnimationFreeze = AnimFreeze.On, _previousEffectsFreeze = AnimFreeze.Effects;
    private readonly bool _previousFastRotation = Game.Data.MovementSpeed.FastRotation;
    private readonly ArtLoader _art;
    private readonly ArtEntry[] _previousEntries;
    private readonly MutableStatics _sceneState, _animationState;
    private bool _disposed;

    // Cold ownership capture only. Readonly pack/device objects are borrowed; mutable world caches are replaced.
    private sealed class MutableStatics : IDisposable
    {
        private readonly FieldInfo[] _fields;
        private readonly object[] _previous, _fresh;
        internal MutableStatics([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type owner, string names)
        {
            _fields = owner.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => !f.IsLiteral && !f.IsInitOnly).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
            ReplayAdmission.Require(string.Join("|", _fields.Select(f => f.Name)) == names, "unclassified mutable reset root in " + owner.FullName);
            _previous = new object[_fields.Length]; _fresh = new object[_fields.Length];
            for (int i = 0; i < _fields.Length; i++)
            {
                var field = _fields[i]; _previous[i] = field.GetValue(null);
                object fresh = null;
                if (field.FieldType == typeof(bool)) fresh = false;
                else if (field.FieldType == typeof(int)) fresh = 0;
                else if (field.FieldType == typeof(long)) fresh = 0L;
                else if (field.FieldType == typeof(Uo.Render.StaticBakeFacts)) fresh = default(Uo.Render.StaticBakeFacts);
                else ReplayAdmission.Require(!field.FieldType.IsValueType || field.FieldType == typeof(bool?), "unclassified reset value type");
                if (field.Name == "_alphaStepSize") fresh = 25;
                else if (field.Name == "_foliages") fresh = new ClassicUO.Game.GameObjects.GameObject[100];
                else if (field.Name == "_gpuStaticData") fresh = Array.Empty<Uo.Pack.StaticTileData>();
                _fresh[i] = fresh;
            }
        }
        internal void Reset()
        {
            for (int i = 0; i < _fields.Length; i++) _fields[i].SetValue(null, _fresh[i]);
        }
        public void Dispose()
        {
            for (int i = 0; i < _fields.Length; i++) _fields[i].SetValue(null, _previous[i]);
        }
    }

    internal ReplayResetAudit(Settings settings, Profile profile)
    {
        _sceneState = new MutableStatics(typeof(GameScene), "GpuItemCheckActive|_alphaMoved|_alphaStepSize|_bareWalkSink|_foliages|_gpuAlphaSteps|_gpuItemBuildTotal|_gpuItemFallbackTotal|_gpuStaticData|_gpuStaticFacts|_gpuStaticRemap|_snapAlphas|_walkPickTests");
        _animationState = new MutableStatics(typeof(AnimFrameCount), "CheckOverride|Checks|GpuWorld|MismatchObserver|Mismatches|OnOverride|TableReads|_announced|_logAt");
        _art = Client.Game.UO.FileManager.Arts;
        _previousEntries = Entries(_art);
        // Width/height are pack-derived memoization; animation offsets belong to this arm's visual history.
        var entries = (ArtEntry[])_previousEntries.Clone();
        for (int i = 0; i < entries.Length; i++) { entries[i].AnimOffset = 0; entries[i].AnimFramePlusOne = 0; }
        _sceneState.Reset(); _animationState.Reset();
        AnimFrameCount.OnOverride = settings.AnimFrameCountTables; AnimFrameCount.CheckOverride = false;
        Entries(_art) = entries;
        Settings.GlobalSettings = settings;
        AnimFreeze.On = AnimFreeze.Effects = false;
        Game.Data.MovementSpeed.FastRotation = profile.FastRotation;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_entries")]
    private static extern ref ArtEntry[] Entries(ArtLoader owner);

    internal static void RequireDetached()
    {
        RequireInventory();
        ReplayAdmission.Require(ReplayOfflineHost.Active == null && ReplayClock.Active == null &&
            ReplayVisualControls.Active == null && !ClassicUO.Utility.ReplayClockSource.Active && !Uo.Render.ReplayRenderClock.Active,
            "reset inventory retains an active world/clock owner");
    }

    // Whole World/GameScene/profile/handler graphs are replaced by T3, not copied field by field.
    // T4 adds these exact process roots. A new stored static requires an explicit ownership decision here.
    internal static void RequireInventory()
    {
        RequireStaticFields(typeof(ReplaySession), "<Active>k__BackingField:ClassicUO.Replay.ReplaySession|_nextIdentity:System.Int64");
        RequireStaticFields(typeof(Game.Data.MovementSpeed), "FastRotation:System.Boolean");
        RequireStaticFields(typeof(ReplayClock), "<Active>k__BackingField:ClassicUO.Replay.ReplayClock");
        RequireStaticFields(typeof(ReplayMapSchedule), "<IsActive>k__BackingField:System.Boolean|_active:ClassicUO.Replay.ReplayMapSchedule");
        RequireStaticFields(typeof(ReplayVisualControls), "<Active>k__BackingField:ClassicUO.Replay.ReplayVisualControls");
        RequireStaticFields(typeof(ReplayOutgoingAudit), "_active:ClassicUO.Replay.ReplayOutgoingAudit");
        RequireStaticFields(typeof(ClassicUO.Utility.ReplayClockSource), "<Active>k__BackingField:System.Boolean|<OwnerThread>k__BackingField:System.Int32|<TimeUs>k__BackingField:System.UInt64");
        RequireStaticFields(typeof(Uo.Render.ReplayRenderClock), "<Active>k__BackingField:System.Boolean|<DrawElapsedSeconds>k__BackingField:System.Double|_milliseconds:System.Int64|_thread:System.Int32|_timestamp:System.Int64");
    }

    internal static void RequireStaticFields(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type owner,
        string inventory)
    {
        string fields = string.Join("|", owner.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(f => !f.IsLiteral).Select(f => f.Name + ":" + f.FieldType.FullName).Order(StringComparer.Ordinal));
        ReplayAdmission.Require(fields == inventory, "unclassified reset root in " + owner.FullName);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _animationState.Dispose(); _sceneState.Dispose();
        Entries(_art) = _previousEntries;
        Settings.GlobalSettings = _previousSettings;
        AnimFreeze.On = _previousAnimationFreeze;
        AnimFreeze.Effects = _previousEffectsFreeze;
        Game.Data.MovementSpeed.FastRotation = _previousFastRotation;
        _disposed = true;
    }
}
#endif
