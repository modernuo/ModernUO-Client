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

namespace ClassicUO.Replay;

// T3 owns world/profile/dispatcher/static isolation. These are the additional update/draw session owners.
internal sealed class ReplayResetAudit : IDisposable
{
    internal const ushort InventoryVersion = 1;
    private readonly Settings _previousSettings = Settings.GlobalSettings;
    private readonly bool _previousAnimationFreeze = AnimFreeze.On, _previousEffectsFreeze = AnimFreeze.Effects;
    private readonly ArtLoader _art;
    private readonly ArtEntry[] _previousEntries;
    private bool _disposed;

    internal ReplayResetAudit(Settings settings)
    {
        _art = Client.Game.UO.FileManager.Arts;
        _previousEntries = Entries(_art);
        // Width/height are pack-derived memoization; animation offsets belong to this arm's visual history.
        var entries = (ArtEntry[])_previousEntries.Clone();
        for (int i = 0; i < entries.Length; i++) { entries[i].AnimOffset = 0; entries[i].AnimFramePlusOne = 0; }
        Entries(_art) = entries;
        Settings.GlobalSettings = settings;
        AnimFreeze.On = AnimFreeze.Effects = false;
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
        RequireStaticFields(typeof(ReplayClock), "<Active>k__BackingField:ClassicUO.Replay.ReplayClock");
        RequireStaticFields(typeof(ReplayMapSchedule), "_active:ClassicUO.Replay.ReplayMapSchedule");
        RequireStaticFields(typeof(ReplayVisualControls), "<Active>k__BackingField:ClassicUO.Replay.ReplayVisualControls");
        RequireStaticFields(typeof(ReplayOutgoingAudit), "_active:ClassicUO.Replay.ReplayOutgoingAudit");
        RequireStaticFields(typeof(ClassicUO.Utility.ReplayClockSource), "<OwnerThread>k__BackingField:System.Int32|<TimeUs>k__BackingField:System.UInt64");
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
        Entries(_art) = _previousEntries;
        Settings.GlobalSettings = _previousSettings;
        AnimFreeze.On = _previousAnimationFreeze;
        AnimFreeze.Effects = _previousEffectsFreeze;
        _disposed = true;
    }
}
#endif
