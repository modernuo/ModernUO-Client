#if CUO_DEVTOOLS
#pragma warning disable xUnit1013 // Public entry points are invoked by the isolated reflection probe.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.OrderDiagnostics;
using ClassicUO.UnitTests.Replay;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class OrderLogicalIdentityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingHouseMembershipKeepsComponentsIndependentlyOrdered(bool metadata)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = metadata, RenderGroupMetadata = metadata };
            var world = new World();
            var house = new House(world, 0x40000001, 0, false);
            var a = new Multi(world) { X = 20, Y = 20 };
            var b = new Multi(world) { X = 40, Y = 40 };
            var unrelated = new Multi(world) { X = 20, Y = 20 };
            house.Components.Add(a); house.Components.Add(b);
            world.HouseManager.Add(house.Serial, house);
            var objects = new OrderLogicalObjects(); var scene = new OrderLogicalScene();
            objects.Begin(world);
            Assert.True(objects.Resolve(a, scene, out var first, out int category));
            Assert.True(objects.Resolve(b, scene, out var second, out _));
            Assert.True(objects.Resolve(unrelated, scene, out var third, out _));
            Assert.NotEqual(first, second);
            Assert.NotEqual(first, third);
            Assert.Equal(1 << (int)OrderCategory.MultiComponents, category);
            Assert.Equal(1, objects.MissingMulti);
            Assert.Equal(2, objects.HouseMembers);
            Assert.Equal(first.Id, second.Id);
            objects.Clear();
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItemsShareATileWhileSeparateMobileInstancesRetainTheirOwnUnit(bool metadata)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = metadata, RenderGroupMetadata = metadata };
            var world = new World();
            var a = Item.Create(world, 0x40000001); a.X = 10; a.Y = 10;
            var b = Item.Create(world, 0x40000002); b.X = 10; b.Y = 10; b.Z = 20;
            var c = Item.Create(world, 0x40000003); c.X = 11; c.Y = 10;
            var objects = new OrderLogicalObjects(); var scene = new OrderLogicalScene();
            objects.Begin(world);
            objects.Resolve(a, scene, out var first, out int category);
            objects.Resolve(b, scene, out var second, out _);
            objects.Resolve(c, scene, out var third, out _);
            Assert.NotEqual(first, second); Assert.NotEqual(first, third);
            var sameHeight = Item.Create(world, 0x40000004); sameHeight.X = 10; sameHeight.Y = 10;
            objects.Resolve(sameHeight, scene, out var fourth, out _);
            Assert.Equal(first, fourth);
            Assert.Equal(1 << (int)OrderCategory.ItemStacks, category);
            var m1 = new Mobile(world, 1); var m2 = new Mobile(world, 1);
            objects.Resolve(m1, scene, out first, out category);
            objects.Resolve(m2, scene, out second, out _);
            Assert.NotEqual(first, second);
            Assert.Equal(1 << (int)OrderCategory.MobileStrips, category);
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdmittedMetadataPreservesComponentsAndRevocationRestoresFallback(bool enabled)
    {
        var previous = Settings.GlobalSettings;
        var world = new World();
        var map = new ClassicUO.Game.Map.Map(world, 0, 2, 2);
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = enabled, RenderGroupMetadata = enabled };
            typeof(World).GetProperty(nameof(World.Map)).SetValue(world, map);
            var catalog = new RenderGroupCatalog([new(7, [
                new(42, 0, 0, 0, RenderGroupRole.Component, 0), new(43, 1, 0, 0, RenderGroupRole.Component, 0)])]);
            const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var ka = new PlacementKey(0, 0, 0, 0, 42, 0); var kb = new PlacementKey(0, 1, 0, 0, 43, 0);
            var set = new RenderPlacementSet(0, catalog, [new(ka, 12, 7, 0, hash), new(kb, 12, 7, 1, hash)]);
            var index = new RenderGroupIndex(catalog, set, true, _ => hash, sourceKeys: new()
                { [(ka.Block, 0)] = ka, [(kb.Block, 1)] = kb });
            typeof(ClassicUO.Game.Map.Map).GetProperty(nameof(ClassicUO.Game.Map.Map.RenderGroups), BindingFlags.Instance | BindingFlags.NonPublic).SetValue(map, index);
            var a = new Static(world); var b = new Static(world) { X = 1 };
            index.LoadBlock(ka.Block, hash);
            index.BindSourceObject(a, ka.Block, 0); index.BindSourceObject(b, kb.Block, 1);
            var objects = new OrderLogicalObjects(); var scene = new OrderLogicalScene();
            objects.Begin(world);
            objects.Resolve(a, scene, out var first, out _); objects.Resolve(b, scene, out var second, out _);
            Assert.NotEqual(first, second);
            Assert.Equal(enabled ? (byte)1 : (byte)5, first.Kind);
            index.ReplaceBlock(ka.Block);
            objects.Clear(); objects.Begin(world);
            objects.Resolve(a, scene, out first, out _); objects.Resolve(b, scene, out second, out _);
            Assert.NotEqual(first, second);
        }
        finally
        {
            typeof(World).GetProperty(nameof(World.Map)).SetValue(world, null);
            map.Destroy(); Settings.GlobalSettings = previous;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    public void DisabledHooksAllocateNothingAndDoNotTouchTheirArguments(string control) => ReplayCpuProbe.Run(
        typeof(OrderLogicalIdentityTests), nameof(OffProbe), ("CUO_ORDER_CHECK", control),
        ("CUO_EFFECT_MOBILE_CHECK", control), ("CUO_EFFECT_SPLIT_DETECT", control));

    public static void OffProbe()
    {
        Assert.False(OrderInvariantCheck.On);
        for (int i = 0; i < 32; i++) OffCalls();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) OffCalls();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OffCalls()
    {
        OrderLogicalFrameCheck.Begin(null, null, 0, 0, null, 0, false, 0, 0, false);
        OrderLogicalFrameCheck.ReferenceLists(null, null, null, null);
        OrderLogicalFrameCheck.GpuObject(null, default, 0, 0, false);
        OrderLogicalFrameCheck.GpuCachedItems(null, 0, 1, 0, 0, false);
        OrderLogicalFrameCheck.LegacyResident(null, 0, 0, 0);
        OrderLogicalFrameCheck.LegacyUnsupported();
        OrderLogicalFrameCheck.EnterLegacy(null, null);
        OrderLogicalFrameCheck.ExitLegacy(null);
        OrderLogicalFrameCheck.ReadyGpu(0, false);
        OrderLogicalFrameCheck.GpuWithoutReceipt();
        OrderLogicalFrameCheck.EffectReference(false, default, default, default, false);
        OrderLogicalFrameCheck.GpuEffect(null, default, 0, false);
        OrderLogicalFrameCheck.GpuUnsupported();
        OrderLogicalFrameCheck.End();
        OrderLogicalFrameCheck.Abort();
    }
}
#endif
