using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection("PlayerWorld")]
public class WornCacheSpareTests
{
    private const uint MobileId = 0x3999, ItemId = 0x40007999;

    [Fact]
    public void Empty_Full_Transitions_Reuse_Storage_And_All_Readers_Keep_Empty_Contract()
    {
        var world = new World();
        var mobile = world.GetOrCreateMobile(MobileId);
        world.GetOrCreateItem(0x40007998);
        world.Writer.Equip(ItemId, 0x1517, Layer.Shirt, MobileId, 0, out _, out _);
        Assert.True(world.State.HasWornItems(mobile));
        var backing = mobile.EquipCache.Items;
        Assert.NotNull(backing);
        var item = world.Items.Get(ItemId);
        for (int i = 0; i < 3; i++)
        {
            world.Writer.RemoveWorldItem(item, out _);
            Assert.False(world.State.HasWornItems(mobile));
            Assert.False(world.State.WornView(mobile).Any);
            Assert.Null(mobile.EquipCache.Items);
            Assert.All(backing, Assert.Null);
            WorldStateEquipmentReaderTests.AllReadersEqual(world);
            Assert.Equal(0, world.State.ReadCacheMemory().WithItems);
            world.Writer.Equip(ItemId, 0x1517, Layer.Shirt, MobileId, 0, out _, out _);
            item = world.Items.Get(ItemId);
            Assert.True(world.State.HasWornItems(mobile));
            Assert.Same(backing, mobile.EquipCache.Items);
            WorldStateEquipmentReaderTests.AllReadersEqual(world);
        }
    }

    [Fact]
    public void Warmed_Snapshot_Transitions_Allocate_Nothing_And_Reset_Clears_References()
    {
        var world = new World();
        var mobile = world.GetOrCreateMobile(MobileId);
        world.GetOrCreateItem(0x40007998);
        world.Writer.Equip(ItemId, 0x1517, Layer.Shirt, MobileId, 0, out _, out _);
        Assert.True(world.State.HasWornItems(mobile));
        var backing = mobile.EquipCache.Items;
        // Reparent the same object: the test measures the warmed read, outside the writer's unrelated allocations.
        bool worn = true;
        AllocationAssert.Zero(() =>
        {
            if (worn != world.State.HasWornItems(mobile)) throw new InvalidOperationException("Incorrect worn state");
        }, perCallSetup: () =>
        {
            worn = !worn;
            if (worn) world.Writer.Equip(ItemId, 0x1517, Layer.Shirt, MobileId, 0, out _, out _);
            else world.Writer.PlaceInContainer(ItemId, 0x1517, 1, 0, 0, 0, 0x40007998, out _);
        }, operationsPerBatch: 20);
        mobile.EquipCache.Reset();
        Assert.Null(mobile.EquipCache.Items);
        Assert.All(backing, Assert.Null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lost_Record_Or_Instance_Clears_References_And_Empty_Readers(bool lostInstance)
    {
        var world = new World();
        var mobile = world.GetOrCreateMobile(MobileId);
        world.Writer.Equip(ItemId, 0x1517, Layer.Shirt, MobileId, 0, out _, out _);
        Assert.True(world.State.HasWornItems(mobile));
        var backing = mobile.EquipCache.Items;
        if (lostInstance) world.Mobiles.Remove(MobileId);
        world.Ecs.Mirror.Remove(MobileId);
        Assert.False(world.State.HasWornItems(mobile));
        Assert.False(world.State.WornView(mobile).Any);
        Assert.Null(mobile.FindItemByLayer(Layer.Shirt));
        Assert.Null(mobile.EquipCache.Items);
        Assert.All(backing, Assert.Null);
    }
}
