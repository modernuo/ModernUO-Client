#if CUO_DEVTOOLS
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class CotOracleRound3Tests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type Checker = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;

    [Fact]
    public void RetiringPooledItemStillFindsAndRemovesItsHistoryAfterSerialChanges()
    {
        // Britain 1518 / art-live-tiers: Run's retirement enumerated an Item then indexed _old[item].
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        var item = Item.Create(world, 0x40000001);
        var checker = Activator.CreateInstance(Checker, true)!;
        var histories = (IDictionary)Field("_old").GetValue(checker)!;
        object history = Activator.CreateInstance(Checker.GetNestedType("History", BindingFlags.NonPublic)!)!;
        histories.Add(item, history);
        item.ResetForReuse();
        item.Serial = 0x40000002;
        Assert.Null(Record.Exception(() =>
        {
            foreach (DictionaryEntry entry in histories)
                Assert.NotNull(histories.GetType().GetProperty("Item")!.GetValue(histories, [entry.Key]));
        }));
        histories.Remove(item);
        Assert.Empty(histories);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BeginFillRetiresRemovedOrReusedIdentityAndItsName(bool reused)
    {
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        var item = Item.Create(world, 0x40000001);
        var checker = Activator.CreateInstance(Checker, true)!;
        var histories = (IDictionary)Field("_old").GetValue(checker)!;
        var names = (IDictionary)Field("_names").GetValue(checker)!;
        var historyType = Checker.GetNestedType("History", BindingFlags.NonPublic)!;
        object history = Activator.CreateInstance(historyType)!;
        historyType.GetField("Incarnation")!.SetValue(history, item.Incarnation);
        historyType.GetField("Id")!.SetValue(history, 7);
        histories.Add(item, history);
        names.Add(7, "retired item");
        if (reused)
        {
            item.ResetForReuse();
            item.Serial = 0x40000002;
        }
        else typeof(GameObject).GetProperty(nameof(GameObject.IsDestroyed))!.SetValue(item, true);
        var scene = Scene(world);
        Checker.GetMethod("BeginFill")!.Invoke(checker, [scene]);
        Assert.Empty(histories);
        Assert.Empty(names);
        Assert.Empty((IEnumerable)Field("_retired").GetValue(checker)!);
    }

    [Fact]
    public void StableEnabledHistoryMaintenanceAllocatesNoBytesAfterWarmup()
    {
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        var scene = Scene(world);
        var checker = Activator.CreateInstance(Checker, true)!;
        var histories = (IDictionary)Field("_old").GetValue(checker)!;
        var historyType = Checker.GetNestedType("History", BindingFlags.NonPublic)!;
        for (uint i = 0; i < 64; i++)
            histories.Add(Item.Create(world, 0x40000001 + i), Activator.CreateInstance(historyType));
        var begin = (Action<GameScene>)Checker.GetMethod("BeginFill")!.CreateDelegate(typeof(Action<GameScene>), checker);
        for (int i = 0; i < 100; i++) begin(scene);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) begin(scene);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(64, histories.Count);
    }

    [Fact]
    public void SeasonRemappedStaticCanRemainBakedWithoutWalkAdmission()
    {
        // Britain 113: original 0CAC -> desolation 1B8D, visible opaque, admitted=False/baked=False.
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        typeof(World).GetProperty(nameof(World.Season))!.SetValue(world, Season.Desolation);
        var obj = Static.Create(world, 0x0CAC, 0, 0);
        Assert.Equal(0x1B8D, obj.Graphic);
        obj.InChunkMesh = true;
        var scene = Scene(world);
        var baked = Checker.GetMethod("CotReferenceBaked", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.True((bool)baked.Invoke(null, [obj, scene, (byte)255])!);
        obj.SetGraphic(1); // a view replacement still cannot claim the seasonal bake
        Assert.False((bool)baked.Invoke(null, [obj, scene, (byte)255])!);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 481, false)]
    [InlineData(0, -101, false)]
    [InlineData(-101, 0, false)]
    [InlineData(601, 0, false)]
    public void BakedGeometryRespectsWalkAnchorCulls(float x, float y, bool admitted)
    {
        // Britain 104: tall 00C8 reaches the bottom pixels, but its anchor is below the walk.
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        var obj = Static.Create(world, 1, 0, 0);
        obj.InChunkMesh = true;
        var method = Checker.GetMethod("CotReferenceBakedAdmission", Private);
        Assert.NotNull(method);
        world.CreatePlayer(1);
        var scene = Scene(world);
        var checker = Activator.CreateInstance(Checker, true)!;
        var ht = Checker.GetNestedType("History", BindingFlags.NonPublic)!;
        var h = Activator.CreateInstance(ht)!;
        ht.GetField("Delegated")!.SetValue(h, true);
        ht.GetField("Scheduled")!.SetValue(h, true);
        ht.GetField("ScheduleFrame")!.SetValue(h, 0u);
        ((IDictionary)Field("_old").GetValue(checker)!)[obj] = h;
        Assert.Equal(admitted, method.Invoke(checker, [obj, scene, x, y]));
    }

    [Theory]
    [InlineData(false, false, false, false, 0, 0)]
    [InlineData(true, false, false, true, 255, 1)]
    [InlineData(true, true, false, true, 178, 2)]
    [InlineData(true, true, true, true, 255, 3)]
    public void BakedSelectionDistinguishesRejectedWalkFromDelegatedBake(bool delegated, bool translucent, bool gradient, bool admitted, byte alpha, byte mask)
    {
        // art-live-tiers 6590: history alpha0 while a skipped bake draws settled255.
        // Britain 104: a full walk can reject alpha0; it must not regain admission via the bake.
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        seam.Game.UO.FileManager.TileData.StaticData[1] = new StaticTiles
            { Height = 10, Flags = translucent ? TileFlag.Translucent : 0 };
        var obj = Static.Create(world, 1, 0, 0);
        var chunk = Chunk.Create(world, 0, 0);
        var previousTiles = Chunk.StaticTileData;
        try
        {
            Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData;
            chunk.AddGameObject(obj, 0, 0);
        }
        finally { Chunk.StaticTileData = previousTiles; }
        obj.InChunkMesh = true;
        chunk.GpuSeenFrame = 0;
        chunk.GpuFreshSteps = 0;
        var scene = Scene(world);
        typeof(GameScene).GetField("_drawFrame", Private)!.SetValue(scene, 1u);
        typeof(GameScene).GetField("_gpuSkipEnabled", Private)!.SetValue(scene, delegated);
        typeof(GameScene).GetField("_gpuMouse", Private)!.SetValue(scene, new Point(10000, 10000));
        typeof(GameScene).GetField("_gpuWorld", Private)!.SetValue(scene,
            RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
        var checker = Activator.CreateInstance(Checker, true)!;
        Checker.GetMethod("BeginFill")!.Invoke(checker, [scene]);
        Checker.GetMethod("CaptureChunk")!.Invoke(checker, [scene, chunk]);
        Checker.GetMethod("WalkTile")!.Invoke(checker, [scene, obj, 150, chunk, delegated, false, false]);
        Field("_historyShader").SetValue(checker, gradient);
        Assert.Equal(admitted, Checker.GetMethod("CotReferenceBakedAdmission", Private)!.Invoke(checker, [obj, scene, -22f, -22f]));
        byte opacity = (byte)Checker.GetMethod("CotReferenceOpacity", Private)!.Invoke(checker, [obj, scene, true, gradient])!;
        Assert.Equal(alpha, opacity);
        byte expected = CotSelectionCheck.ReferencePassMask(admitted, gradient, false, opacity, false, false, false, translucent);
        Assert.Equal(mask, expected);
        Assert.Equal(0, SyntheticReadback(checker, admitted && gradient, expected, gradient ? (byte)255 : (byte)0, mask, mask).Pass);
        if (admitted)
            Assert.Equal(1, SyntheticReadback(checker, gradient, expected, gradient ? (byte)255 : (byte)0, mask, 0).Pass);
    }

    [Fact]
    public void NormalizedBakedTranslucencyStillHasItsOrdinaryTranslucentSubmission()
    {
        // Street 4749: raw 178, shader-normalized 255; outside rectangle, masks 3/3/1.
        Assert.Equal(3, CotSelectionCheck.ReferencePassMask(true, true, false, 255, false, false, false, true));
    }

    [Theory]
    [InlineData(1, 3)] // synthetic wrong intrinsic mask
    [InlineData(3, 1)] // synthetic missing ring bit
    [InlineData(3, 0)] // synthetic missing whole submission
    public void SyntheticReadbackRejectsWrongPassOrDroppedSubmission(byte intrinsic, byte submitted)
    {
        using var seam = new Network.Packets.GameSeam();
        var checker = Activator.CreateInstance(Checker, true)!;
        var counts = SyntheticReadback(checker, true, 3, 255, intrinsic, submitted);
        Assert.Equal(1, counts.Pass);
        Assert.Equal(submitted == 0 ? 1 : 0, counts.Missing);
    }

    // Consumer-only tests deliberately fabricate both snapshot and raw readback arrays.
    private static CotSelectionCheck.Counts SyntheticReadback(object checker, bool gradient, byte expected, byte eligibility, byte intrinsic, byte submitted)
    {
        var counts = (CotSelectionCheck.Counts)Field("_failures").GetValue(checker)!;
        counts.Reset();
        Field("_count").SetValue(checker, 1);
        ((bool[])Field("_expected").GetValue(checker)!)[0] = gradient;
        ((bool[])Field("_actualVisible").GetValue(checker)!)[0] = true;
        ((byte[])Field("_expectedMask").GetValue(checker)!)[0] = expected;
        ((byte[])Field("_submittedPassMask").GetValue(checker)!)[0] = submitted;
        var rgba = (byte[])Field("_rgba").GetValue(checker)!;
        rgba[1] = eligibility;
        rgba[2] = intrinsic;
        Checker.GetMethod("ReadProbe", Private)!.Invoke(checker, [1, 99L]);
        return counts;
    }

    private static FieldInfo Field(string name) => Checker.GetField(name, Private)!;

    [Theory]
    [InlineData(false, 25, 0)]
    [InlineData(false, 0, 0)]
    [InlineData(true, 25, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 25, 1)]
    [InlineData(false, 0, 1)]
    [InlineData(true, 25, 1)]
    [InlineData(true, 0, 1)]
    [InlineData(false, 25, 2)]
    [InlineData(false, 0, 2)]
    [InlineData(true, 25, 2)]
    [InlineData(true, 0, 2)]
    public void MissingRequiredFullOrFreshWalkCannotGrantSettledBake(bool gradient, byte alpha, int phase)
    {
        using var seam = new Network.Packets.GameSeam();
        var world = new World();
        world.CreatePlayer(1);
        var obj = Static.Create(world, 1, 0, 0);
        obj.InChunkMesh = true;
        var scene = Scene(world);
        typeof(GameScene).GetField("_drawFrame", Private)!.SetValue(scene, 10u);
        typeof(GameScene).GetField("_gpuSkipEnabled", Private)!.SetValue(scene, phase != 0);
        typeof(GameScene).GetField("_gpuFullSteps", Private)!.SetValue(scene, phase == 1 ? 12 : 0);
        var chunk = Chunk.Create(world, 0, 0);
        var tiles = Chunk.StaticTileData;
        try { Chunk.StaticTileData = seam.Game.UO.FileManager.TileData.StaticData; chunk.AddGameObject(obj, 0, 0); }
        finally { Chunk.StaticTileData = tiles; }
        chunk.GpuSeenFrame = 9;
        chunk.GpuFreshSteps = phase == 2 ? 12 : 0;
        var checker = Activator.CreateInstance(Checker, true)!;
        var histories = (IDictionary)Field("_old").GetValue(checker)!;
        var ht = Checker.GetNestedType("History", BindingFlags.NonPublic)!;
        object h = Activator.CreateInstance(ht)!;
        ht.GetField("Incarnation")!.SetValue(h, obj.Incarnation);
        ht.GetField("Last")!.SetValue(h, 10u);
        ht.GetField("Opacity")!.SetValue(h, new CotSelectionCheck.OpacityHistory { FadeAlpha = alpha, Opacity = alpha });
        histories[obj] = h;
        Field("_historyShader").SetValue(checker, gradient);
        Checker.GetMethod("CaptureChunk")!.Invoke(checker, [scene, chunk]);
        // Defect: no production WalkTile invocation. Neither observation nor alpha is supplied to the oracle.
        Assert.False((bool)Checker.GetMethod("CotReferenceBakedAdmission", Private)!.Invoke(checker, [obj, scene, -22f, -22f])!);
        Assert.Equal(alpha, Checker.GetMethod("CotReferenceOpacity", Private)!.Invoke(checker, [obj, scene, true, false]));
    }

    private static GameScene Scene(World world)
    {
        var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
        Set("_world", world);
        Set("_maxZ", 127);
        Set("_minPixel", new Vector2(-100, -100));
        Set("_maxPixel", new Vector2(600, 480));
        return scene;
        void Set(string name, object value) => typeof(GameScene).GetField(name, Private)!.SetValue(scene, value);
    }
}
#endif
