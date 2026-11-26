// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.DevTools;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

[Collection(nameof(FunnelCheckCollection))]
public sealed class DeviceEquipmentTests
{
    [Fact]
    public void OwnedItemMutatesThroughWorldWriterAndRestoresEmptySlot()
    {
        var world = new World();
        var wearer = world.GetOrCreateMobile(0x100);
        var real = world.Writer.Equip(0x40001000, 0x1515, Layer.Shirt, wearer.Serial, 0x21, out _, out _);
        var lease = new DeviceEquipmentLease(world, wearer, 0x7FFE0000, Layer.Cloak, 0x1515);
        lease.Equip();
        var owned = wearer.FindItemByLayer(Layer.Cloak);
        Assert.Same(owned, world.Get(lease.OwnedSerial));
        Assert.Equal((ushort)0, owned.Hue);
        lease.Mutate();
        Assert.Equal((ushort)1, owned.Hue);
        Assert.Same(real, wearer.FindItemByLayer(Layer.Shirt));
        Assert.True(lease.Restore());
        Assert.Null(wearer.FindItemByLayer(Layer.Cloak));
        Assert.Null(world.Get(lease.OwnedSerial));
        Assert.Same(real, wearer.FindItemByLayer(Layer.Shirt));
        Assert.Equal((ushort)0x21, real.Hue);
        Assert.True(lease.Restore());
    }

    [Fact]
    public void OccupiedSlotOrSerialNeverChangesRealEquipment()
    {
        var world = new World();
        var wearer = world.GetOrCreateMobile(0x100);
        var real = world.Writer.Equip(0x40001000, 0x1515, Layer.Shirt, wearer.Serial, 0x21, out _, out _);
        Assert.Throws<InvalidOperationException>(() => new DeviceEquipmentLease(world, wearer, 0x7FFE0000, Layer.Shirt, 0x1515));
        Assert.Throws<InvalidOperationException>(() => new DeviceEquipmentLease(world, wearer, real.Serial, Layer.Cloak, 0x1515));
        Assert.Same(real, wearer.FindItemByLayer(Layer.Shirt));
        Assert.Null(world.Get(0x7FFE0000));
    }

    [Fact]
    public void ChangedOtherSlotFailsRestorationProofWithoutTouchingTheNewRealItem()
    {
        var world = new World();
        var wearer = world.GetOrCreateMobile(0x100);
        var lease = new DeviceEquipmentLease(world, wearer, 0x7FFE0000, Layer.Cloak, 0x1515);
        lease.Equip();
        var external = world.Writer.Equip(0x40001000, 0x1515, Layer.Shirt, wearer.Serial, 0x21, out _, out _);
        Assert.Throws<InvalidOperationException>(() => lease.Mutate());
        Assert.False(lease.Restore());
        Assert.Same(external, wearer.FindItemByLayer(Layer.Shirt));
        Assert.Null(world.Get(lease.OwnedSerial));
    }

    [Fact]
    public void ReusedSerialDoesNotGiveCleanupAuthorityOverARealReplacement()
    {
        var world = new World();
        var wearer = world.GetOrCreateMobile(0x100);
        var lease = new DeviceEquipmentLease(world, wearer, 0x7FFE0000, Layer.Cloak, 0x1515);
        lease.Equip();
        var owned = wearer.FindItemByLayer(Layer.Cloak);
        uint incarnation = owned.Incarnation;
        world.Writer.RemoveWorldItem(owned, out _);
        world.ItemPool.Commit(Time.Ticks - ItemPool.QuarantineMs - 1);
        var external = world.Writer.Equip(lease.OwnedSerial, 0x1515, Layer.Shirt, wearer.Serial, 0x21, out _, out _);
        Assert.Same(owned, external);
        Assert.NotEqual(incarnation, external.Incarnation);
        Assert.False(lease.Restore());
        Assert.Same(external, world.Get(lease.OwnedSerial));
        Assert.Same(external, wearer.FindItemByLayer(Layer.Shirt));
    }

    [Theory]
    [InlineData((int)Layer.Backpack)]
    [InlineData((int)Layer.Bank)]
    [InlineData((int)Layer.Mount)]
    [InlineData((int)Layer.Hair)]
    public void FixtureRefusesPersistentOrCosmeticSlots(int layer)
    {
        var world = new World();
        var wearer = world.GetOrCreateMobile(0x100);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DeviceEquipmentLease(world, wearer, 0x7FFE0000, (Layer)layer, 0x1515));
    }
}
#endif
