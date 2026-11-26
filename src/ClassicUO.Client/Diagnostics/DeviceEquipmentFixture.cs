// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.DevTools;

internal readonly record struct DeviceEquipmentSlot(uint Serial, ushort Graphic, ushort Hue);

/// <summary>A local item may occupy only an originally empty clothing slot. Its identity, rather than its serial alone,
/// and incarnation are the cleanup authority; an incoming real item is never deleted or displaced by this fixture.</summary>
internal sealed class DeviceEquipmentLease
{
    internal const int SlotCount = (int)Layer.Bank + 1;
    private readonly World _world;
    private readonly Mobile _wearer;
    internal readonly uint OwnedSerial;
    internal readonly Layer Slot;
    internal readonly ushort Graphic;
    internal readonly DeviceEquipmentSlot[] Original = new DeviceEquipmentSlot[SlotCount];
    private Item _owned;
    private uint _incarnation;
    private ushort _hue;
    private bool _restored;

    internal static bool AllowedSlot(Layer slot) => slot is Layer.Shoes or Layer.Pants or Layer.Shirt or Layer.Helmet or
        Layer.Gloves or Layer.Waist or Layer.Torso or Layer.Tunic or Layer.Arms or Layer.Cloak or Layer.Robe or Layer.Skirt or Layer.Legs;

    internal DeviceEquipmentLease(World world, Mobile wearer, uint serial, Layer slot, ushort graphic)
    {
        if (!AllowedSlot(slot)) throw new ArgumentOutOfRangeException(nameof(slot), "Fixture requires a visible clothing slot");
        if (world == null || wearer == null || !ReferenceEquals(wearer.World, world) || !ReferenceEquals(world.Get(wearer.Serial), wearer))
            throw new InvalidOperationException("Equipment fixture wearer is not held by this world");
        if (!SerialHelper.IsItem(serial) || world.Get(serial) != null || wearer.FindItemByLayer(slot) != null)
            throw new InvalidOperationException("Equipment fixture requires an empty slot and an unused item serial");
        _world = world; _wearer = wearer; OwnedSerial = serial; Slot = slot; Graphic = graphic;
        for (int i = 0; i < Original.Length; i++) Original[i] = Current(i);
    }

    internal DeviceEquipmentSlot Current(int slot)
    {
        Item item = _wearer.FindItemByLayer((Layer)slot);
        return item == null ? default : new DeviceEquipmentSlot(item.Serial, item.Graphic, item.Hue);
    }

    internal bool OtherSlotsUnchanged()
    {
        for (int i = 0; i < Original.Length; i++) if (i != (int)Slot && Current(i) != Original[i]) return false;
        return true;
    }

    internal void Equip()
    {
        if (_owned != null || _restored || !OtherSlotsUnchanged() || _wearer.FindItemByLayer(Slot) != null || _world.Get(OwnedSerial) != null)
            throw new InvalidOperationException("Equipment fixture admission changed before equip");
        _owned = _world.Writer.Equip(OwnedSerial, Graphic, Slot, _wearer.Serial, _hue, out _, out _)
            ?? throw new InvalidOperationException("WorldWriter refused fixture equipment");
        _incarnation = _owned.Incarnation;
        VerifyOwned();
    }

    private void VerifyOwned()
    {
        if (_owned == null || _owned.Incarnation != _incarnation || !ReferenceEquals(_world.Get(OwnedSerial), _owned) || !ReferenceEquals(_wearer.FindItemByLayer(Slot), _owned)
            || _owned.Container != _wearer.Serial || _owned.Layer != Slot || !OtherSlotsUnchanged())
            throw new InvalidOperationException("Equipment fixture ownership or another worn slot changed");
    }

    internal void Mutate()
    {
        VerifyOwned();
        _hue = _hue == 0 ? (ushort)1 : (ushort)0;
        Item changed = _world.Writer.Equip(OwnedSerial, Graphic, Slot, _wearer.Serial, _hue, out _, out _);
        if (!ReferenceEquals(changed, _owned) || changed.Hue != _hue)
            throw new InvalidOperationException("WorldWriter did not apply the owned equipment mutation");
        VerifyOwned();
    }

    internal bool Restore()
    {
        if (_restored) return true;
        bool owns = _owned != null && _owned.Incarnation == _incarnation && ReferenceEquals(_world.Get(OwnedSerial), _owned);
        bool identity = _world.Get(OwnedSerial) == null || owns;
        if (owns) _world.Writer.RemoveWorldItem(_owned, out _);
        bool same = identity && _world.Get(OwnedSerial) == null && ReferenceEquals(_world.Get(_wearer.Serial), _wearer);
        for (int i = 0; i < Original.Length; i++) same &= Current(i) == Original[i];
        _restored = same;
        return same;
    }
}

internal static class DeviceEquipmentFixture
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_DEVICE_EQUIPMENT") == "1";
    private static readonly string OutputPath = Environment.GetEnvironmentVariable("CUO_DEVICE_EQUIPMENT_OUT");
    private static DeviceEquipmentLease _lease;
    private static World _world;
    private static StreamWriter _rows;
    private static long _expires;

    internal static void Install(World world, ushort? graphic = null, Layer? layer = null)
    {
        if (!Enabled) throw new InvalidOperationException("CUO_DEVICE_EQUIPMENT=1 is required");
        if (string.IsNullOrWhiteSpace(OutputPath)) throw new InvalidOperationException("CUO_DEVICE_EQUIPMENT_OUT is required");
        if (_lease != null) throw new InvalidOperationException("Restore the current equipment fixture first");
        var player = world.Player ?? throw new InvalidOperationException("Equipment fixture requires a player");
        var data = Client.Game.UO.FileManager.TileData.StaticData;
        var sprites = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
        int selected = -1;
        for (int i = 0; i < data.Length && i <= ushort.MaxValue; i++)
        {
            if (graphic.HasValue && i != graphic.Value) continue;
            ref var td = ref data[i];
            Layer slot = (Layer)td.Layer;
            if (!td.IsWearable || td.AnimID == 0 || !DeviceEquipmentLease.AllowedSlot(slot) || layer.HasValue && slot != layer.Value ||
                player.FindItemByLayer(slot) != null || sprites == null || 0x4000 + i >= sprites.Length ||
                !sprites[0x4000 + i].Present || sprites[0x4000 + i].W == 0 || sprites[0x4000 + i].H == 0) continue;
            selected = i;
            break;
        }
        if (selected < 0) throw new InvalidOperationException("No CURRENT wearable art fits an empty visible worn slot");
        uint serial = 0x7FFE0000;
        while (serial <= 0x7FFEFFFF && world.Get(serial) != null) serial++;
        if (serial > 0x7FFEFFFF) throw new InvalidOperationException("No unused diagnostic item serial");
        if (_rows == null)
        {
            string path = Path.GetFullPath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            _rows = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            _rows.WriteLine("monotonic_ticks,phase,slot,before_serial,after_serial,before_graphic,after_graphic,before_hue,after_hue,owned_serial,slot_matches_original,other_slots_unchanged");
        }
        _lease = new DeviceEquipmentLease(world, player, serial, (Layer)data[selected].Layer, (ushort)selected);
        _world = world;
        _expires = Environment.TickCount64 + 180000;
        try
        {
            Write("before");
            _lease.Equip();
            Write("equipped");
            DeviceAdapterControl.Event("equipment-equipped", serial, (int)_lease.Slot);
        }
        catch { Restore(false); throw; }
    }

    internal static void Mutate()
    {
        var lease = _lease ?? throw new InvalidOperationException("No owned equipment fixture");
        lease.Mutate();
        Write("mutated");
        DeviceAdapterControl.Event("equipment-mutated", lease.OwnedSerial, (int)lease.Slot);
        Loop.VisualDue.Now(Loop.VisualSource.Driver);
    }

    internal static void Restore(bool strict)
    {
        if (_lease == null) return;
        bool restored = _lease.Restore();
        Write(restored ? "restored" : "restore-failed");
        DeviceAdapterControl.Event(restored ? "equipment-restored" : "equipment-restore-failed", _lease.OwnedSerial, (int)_lease.Slot);
        if (restored) { _lease = null; _world = null; }
        else if (strict) throw new InvalidOperationException("Original worn slots could not be verified; equipment quarantine remains");
    }

    internal static void CheckLifetime(World world)
    {
        if (_lease == null) return;
        if (!ReferenceEquals(world, _world) || !_world.InGame) { Restore(false); return; }
        if (Environment.TickCount64 < _expires) return;
        Restore(false);
        throw new TimeoutException("Owned equipment fixture exceeded 180 seconds");
    }

    private static void Write(string phase)
    {
        bool others = _lease.OtherSlotsUnchanged();
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < DeviceEquipmentLease.SlotCount; i++)
        {
            var before = _lease.Original[i];
            var after = _lease.Current(i);
            _rows.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{now},{phase},{i},{before.Serial},{after.Serial},{before.Graphic},{after.Graphic},{before.Hue},{after.Hue},{_lease.OwnedSerial},{(before == after ? 1 : 0)},{(others ? 1 : 0)}"));
        }
        _rows.Flush();
    }
}
#endif
