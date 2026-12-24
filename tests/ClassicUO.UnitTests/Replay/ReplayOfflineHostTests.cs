#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.UnitTests.Network;
using Uo.Replay;
using Xunit;
namespace ClassicUO.UnitTests.Replay;

[Collection(nameof(SpanBuffersCollection))]
public sealed partial class ReplayOfflineHostTests : IDisposable
{
    private readonly GameSeam _seam = new(mapBlocks: 16);
    private readonly World _world = new() { WarmupDone = true };
    private ReplayOfflineHost _host;
    private readonly ClassicUO.Assets.StaticTiles[] _oldChunkStatics = ClassicUO.Game.Map.Chunk.StaticTileData;
    private const uint Player = 1, Bag = 0x40000200, Child = 0x40000201;
    public ReplayOfflineHostTests() => ClassicUO.Game.Map.Chunk.StaticTileData = _seam.Game.UO.FileManager.TileData.StaticData;
    public void Dispose()
    {
        try { _host?.Dispose(); }
        finally { ClassicUO.Game.Map.Chunk.StaticTileData = _oldChunkStatics; _seam.Dispose(); }
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Rereview2_TargetCallbackMustPreservePreviousMouseState(bool position)
    {
        bool prior=ClassicUO.Input.Mouse.CancelDoubleClick;
        ClassicUO.Input.Mouse.CancelDoubleClick=false;
        try
        {
            Start(0x1B,0x6C); Enter();
            _host.Dispatch(new PacketBuilder(0x6C,false).U8(position ? (byte)1 : (byte)0).U32(0x1234).U8(0).Zero(12).Build(),2);
            var action=new ReplayAction(ReplayActionKind.AutomaticCallback,ReplayActionOrigin.Automatic,
                ReplayCallbackId.TargetResponse,2,Player,position ? (byte)1 : (byte)0,0x1234,100,120,0);
            _host.ApplyAutomatic(action,3,new byte[]{0,0,0,0});
            Assert.False(_world.TargetManager.IsTargeting);
            Assert.Equal(0x6C,_host.Effects.Outgoing(_host.Effects.OutgoingCount-(position ? 1 : 2))[0]);
            _host.End();
            Assert.False(ClassicUO.Input.Mouse.CancelDoubleClick);
        }
        finally { _host?.End(); ClassicUO.Input.Mouse.CancelDoubleClick=prior; }
    }
    [Fact]
    public void Audit_FrameStatsMustPreservePreviousCounters() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeFrameStats));

    public static void ProbeFrameStats()
    {
        using var fixture = new ReplayOfflineHostTests();
        fixture.CheckFrameStats();
    }

    [Fact]
    public void Audit_FrameStatsPreserveOnCleanupFaults() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeFrameStatsFaults));

    public static void ProbeFrameStatsFaults()
    {
        for (int fault = 1; fault <= 5; fault++)
        {
            using var fixture = new ReplayOfflineHostTests();
            fixture.CheckFrameStats(fault);
        }
    }

    private void CheckFrameStats(int fault = 0)
    {
        Assert.True(ClassicUO.FrameStats.On);
        var field=typeof(ClassicUO.FrameStats).GetField("_cur",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        var counters=(int[])field.GetValue(null); var previous=(int[])counters.Clone();
        int index=(int)ClassicUO.FrameCounter.FindByLayer;
        for (int i = 0; i < counters.Length; i++) counters[i] = 1000 + i;
        counters[index]=1234;
        var seeded = (int[])counters.Clone();
        var clear = typeof(World).GetField("_effectManager", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        object manager = clear.GetValue(_world), scene = null, queue = null;
        System.Reflection.FieldInfo queueField = null;
        try
        {
            if (fault == 5)
            {
                _host = new ReplayOfflineHost(_world);
                var header = Header(0x1B);
                Assert.Throws<OverflowException>(() => _host.Begin(header with { Geometry = header.Geometry with { Width = uint.MaxValue } }));
            }
            else
            {
                Start(0x1B,0x2E,0x11); Enter();
                int initial = ((int[])field.GetValue(null))[index];
                _host.Dispatch(new PacketBuilder(0x2E,false).U32(Bag).U16(1).U8(0).U8((int)Layer.OneHanded).U32(Player).U16(0).Build(),2);
                Assert.True(((int[])field.GetValue(null))[index] > initial);
                Assert.NotSame(counters, field.GetValue(null));
                Assert.Equal(seeded, counters);
                if (fault == 1) Assert.Throws<InvalidDataException>(() => _host.Dispatch(new PacketBuilder(0x11, true).Build(), 3));
                scene = _seam.Game.Scene;
                queueField = scene.GetType().GetField("_useItemQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                queue = queueField.GetValue(scene);
                if (fault is 2 or 4) clear.SetValue(_world, null);
                if (fault is 3 or 4) queueField.SetValue(scene, null);
            }
            var error = Xunit.Record.Exception(() => _host.End());
            if (fault is 2 or 3 or 4) Assert.NotNull(error); else Assert.Null(error);
            Assert.Same(counters,field.GetValue(null));
            Assert.Equal(seeded,counters);
            _host.End();
        }
        finally
        {
            clear.SetValue(_world, manager);
            if (scene != null) queueField.SetValue(scene, queue);
            _host?.End(); Array.Copy(previous,counters,previous.Length);
        }
    }

    private static ReplayHeader Header(params byte[] ids)
    {
        var table = new PacketsTable(PacketPipe.Version);
        var rows = ids.Select(id => new ReplayPacketDefinition(ReplayPacketDirection.Server, id,
            table.GetPacketLength(id), (byte)(table.GetPacketLength(id) == -1 ? 1 : 0))).ToArray();
        return ReplayFormatTests.Header() with { WireVersion = new(7, 0, 13, 0), PacketTable = rows,
            PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows), Bootstrap = new(Player, 0, 0, 0, 0, true) };
    }
    private void Start(params byte[] ids)
    {
        _host = new ReplayOfflineHost(_world);
        _host.Begin(Header(ids));
        _world.MapIndex = 0;
        _world.Map.LoadEmptyChunkForTest(12, 15);
    }
    private static byte[] Entry() => new PacketBuilder(0x1B, false).U32(Player).U32(0).U16(0x190)
        .U16(100).U16(120).U16(0).U8(3).Zero(19).Build();
    private void Enter() => _host.Dispatch(Entry(), 1);
    private static byte[] Item(uint serial) => new PacketBuilder(0x1A, true).U32(serial).U16(0xE75).U16(100).U16(120).I8(0).Build();

    // A replay that constructs an empty handler table or drops mixed-purpose login will fail these world assertions.
    [Fact]
    public void EntryAndLoginCompleteCreateRealWorldOffline()
    {
        Start(0x1B, 0x55, 0xB9, 0x1A, 0x2E, 0x25, 0x1D, 0xBF, 0x78);
        Enter();
        _host.Dispatch(new byte[] { 0x55 }, 2);
        Assert.True(_host.LoginCompleted);
        Assert.Equal(0x190, _world.Player.Graphic);
        Assert.Equal((ushort)100, _world.Player.X);
        Assert.NotNull(_world.Player.TileChunk);
        _host.Dispatch(new byte[] { 0xB9, 0, 0, 0, 1 }, 3);
        Assert.Equal((LockedFeatureFlags)1, _world.ClientLockedFeatures.Flags);
        _host.Dispatch(Item(Bag), 4);
        _host.Dispatch(new PacketBuilder(0x2E, false).U32(Bag).U16(0xE75).U8(0).U8((int)Layer.Backpack).U32(Player).U16(0).Build(), 5);
        _host.Dispatch(new PacketBuilder(0x25, false).U32(Child).U16(0xEED).U8(0).U16(7).U16(12).U16(13).U8(0).U32(Bag).U16(2).Build(), 6);
        Assert.Equal(Bag, _world.Player.FindItemByLayer(Layer.Backpack).Serial);
        Assert.Equal(Bag, _world.FindItem(Child).Container);
        Assert.Equal((ushort)7, _world.FindItem(Child).Amount);
        _host.Dispatch(new PacketBuilder(0x78, true).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(3).U8(0).U8(1).U32(0).Build(), 7);
        Assert.NotNull(_world.FindMobile(2).TileChunk);
        _host.Dispatch(new PacketBuilder(0x1D, false).U32(Child).Build(), 8);
        Assert.Null(_world.FindItem(Child));
        _host.Dispatch(new PacketBuilder(0xBF, true).U16(8).U8(0).Build(), 9);
        Assert.Equal(0, _world.MapIndex);
    }
    [Fact]
    public void AutomaticCallbackExecutesExactlyOnce()
    {
        Start(0x1B, 0x55); Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
        Assert.Equal(0u, _world.LastObject);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.LoginDoubleClick, 2, Player, 0, 0, 0, 0, 0);
        _host.ApplyAutomatic(action, 3);
        Assert.Equal(new byte[] { 0x06, 0x80, 0, 0, 1 }, _host.Effects.Outgoing(_host.Effects.OutgoingCount - 1).ToArray());
        Assert.Equal(1, _host.CallbackCount);
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4));
    }
    [Theory]
    [InlineData(0x8C)] [InlineData(0xA5)] [InlineData(0xA8)] [InlineData(0x00)]
    public void RelayAndExternalActionBlocked(byte id)
    {
        _host = new ReplayOfflineHost(_world);
        var ex = Assert.Throws<InvalidDataException>(() => _host.Begin(Header(id)));
        Assert.Contains($"0x{id:X2}", ex.Message);
        Assert.Null(_world.Player);
    }
    [Fact]
    public void UnhandledSideEffectFailsAdmission()
    {
        Start(0xBF);
        var bytes = new PacketBuilder(0xBF, true).U16(0xFFFF).Build();
        var ex = Assert.Throws<InvalidDataException>(() => _host.Dispatch(bytes, 1));
        Assert.Contains("0xBF/0xFFFF", ex.Message);
    }
    [Fact]
    public void HeaderAndOriginalPacketFramingValidatedBeforeMutation()
    {
        var h = Header(0x1B);
        _host = new ReplayOfflineHost(_world);
        Assert.Throws<InvalidDataException>(() => _host.Begin(h with { PacketTable = new[] { new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, 2) } }));
        _host.Begin(h);
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(Entry().AsSpan(1), 1));
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(Entry().Concat(new byte[] { 0 }).ToArray(), 1));
        Assert.Null(_world.Player);
    }
    [Fact]
    public void AllSendsTerminateAtNullSink()
    {
        Start(0x1B); Enter();
        Assert.Equal(5, _host.Effects.OutgoingCount);
        Assert.Equal(new byte[] { 0x09, 0, 0, 0, 1 }, _host.Effects.Outgoing(3).ToArray());
        Assert.Equal(1UL, _host.Effects.OutgoingCause(3));
        NetClient.Socket.Flush();
        new NetClient().Send(new byte[] { 0x73, 0x22 });
        Assert.Equal(6, _host.Effects.OutgoingCount);
        Assert.Throws<InvalidDataException>(() => NetClient.Socket.Connect("invalid.invalid", 2593));
        Assert.Throws<InvalidDataException>(() => new NetClient().Send(new byte[] { 0x80, 0 }));
    }
    [Fact]
    public void ImmediateResponseGeneratedNotTransmitted()
    {
        Start(0x1B, 0xBD); Enter();
        int before = _host.Effects.OutgoingCount;
        _host.Dispatch(new PacketBuilder(0xBD, true).Build(), 2);
        Assert.Equal(before + 1, _host.Effects.OutgoingCount);
        Assert.Equal(0xBD, _host.Effects.Outgoing(before)[0]);
        Assert.Equal(2UL, _host.Effects.OutgoingCause(before));
    }
    [Fact]
    public void SoundAndGumpPreserveWorldMutation()
    {
        Start(0x1B, 0x1A, 0x25, 0x24, 0x54, 0xB0); Enter();
        _host.Dispatch(Item(Bag), 2);
        _host.Dispatch(new PacketBuilder(0x25, false).U32(Child).U16(0xEED).U8(0).U16(7).U16(12).U16(13).U8(0).U32(Bag).U16(2).Build(), 3);
        _host.Dispatch(new PacketBuilder(0x24, false).U32(Bag).U16(0x3C).U16(0).Build(), 4);
        Assert.True(_world.FindItem(Bag).Opened);
        Assert.Null(_world.FindItem(Child)); // open-container clears stale contents through WorldWriter
        _host.Dispatch(new PacketBuilder(0x54, false).U8(1).U16(0x55).U16(0).U16(100).U16(120).U16(0).Build(), 5);
        Assert.True(_host.Effects.AudioCount > 0);
        const string layout = "{ page 0 }{ button 1 2 3 4 1 0 7 }";
        _host.Dispatch(new PacketBuilder(0xB0, true).U32(Player).U32(99).U32(10).U32(20).U16(layout.Length).Ascii(layout, layout.Length).U16(0).Build(), 6);
        Assert.Equal(layout, _host.Effects.FindGump(Player, 99).Layout);
        Assert.Empty(ClassicUO.Game.Managers.UIManager.Gumps);
        Assert.Equal(0xE75, _world.FindItem(Bag).Graphic);
    }
    [Fact]
    public void PersistenceIsInMemoryAndScopeRestoresProfile()
    {
        var original = ProfileManager.CurrentProfile;
        Start(0x1B); Enter();
        ProfileManager.CurrentProfile.Save(_world, "?:/forbidden/profile");
        Assert.Equal(1, _host.Effects.PersistenceCount);
        Assert.Throws<InvalidDataException>(() => ProfileManager.Load("server", "account", "character"));
        _host.End();
        Assert.Same(original, ProfileManager.CurrentProfile);
    }
    [Fact]
    public void OplAndHouseResponsesNeedNoRequest()
    {
        Start(0x1B, 0x1A, 0xD6, 0xF3, 0xD8); Enter(); _host.Dispatch(Item(Bag), 2);
        _host.Dispatch(new PacketBuilder(0xD6, true).U16(1).U32(Bag).U16(0).U32(42).U32(1042971).U16(0).U32(0).Build(), 3);
        Assert.True(_world.OPL.Contains(Bag));
        const uint foundation = 0x40000300;
        _host.Dispatch(new PacketBuilder(0xF3, false).U16(1).U8(2).U32(foundation).U16(1).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build(), 4);
        var item = _world.FindItem(foundation);
        Assert.True(item.IsMulti);
        item.MultiInfo = new Microsoft.Xna.Framework.Rectangle(-1, -1, 2, 2); // synthetic pack footprint, no entity state write
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, true))
            zlib.Write(new byte[] { 0x00, 0x64, 1, 0, 7 });
        byte[] plane = compressed.ToArray();
        uint planeHeader = (5u << 16) | ((uint)plane.Length << 8);
        _host.Dispatch(new PacketBuilder(0xD8, true).U8(3).U8(0).U32(foundation).U32(42).U32(0).U8(1)
            .U32(planeHeader).Bytes(plane).Build(), 5);
        Assert.True(_world.HouseManager.TryGetHouse(foundation, out var house));
        Assert.Equal(42u, house.Revision);
        var component = Assert.Single(house.Components);
        Assert.Equal((ushort)0x64, component.Graphic);
        Assert.Equal((ushort)101, component.X);
        Assert.Equal((sbyte)7, component.Z);
    }
    [Fact]
    public void NestedPacketRecordedOnce()
    {
        Start(0x1B, 0xF7); Enter();
        var child = new PacketBuilder(0xF3, false).U16(1).U8(0).U32(Bag).U16(0xE75).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build();
        ulong before = ClassicUO.Game.Map.TileOrder.NextSeq;
        _host.Dispatch(new PacketBuilder(0xF7, true).U16(1).Bytes(child).Build(), 2);
        Assert.NotNull(_world.FindItem(Bag));
        Assert.Equal(2, _host.PacketCount);
        ulong stamp = _world.FindItem(Bag).TileSeq;
        Assert.Equal(before + 1, stamp);
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(new PacketBuilder(0xF7, true).U16(1).U8(0xA5).Build(), 3));
        Assert.Equal(stamp, _world.FindItem(Bag).TileSeq);
    }

    [Fact]
    public void AuditOverflowFailsInsteadOfDroppingResponses()
    {
        _host = new ReplayOfflineHost(_world, maxOutgoing: 1);
        _host.Begin(Header(0x1B));
        Assert.StartsWith("INCOMPLETE:", Assert.Throws<InvalidDataException>(() => Enter()).Message);
        Assert.Equal(1, _host.Effects.OutgoingCount);
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(Entry(), 2));
    }
    [Fact]
    public void UnrecordedOrWrongCauseCallbackCannotRun()
    {
        Start(0x1B, 0x55); Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.LoginDoubleClick, 1, Player, 0, 0, 0, 0, 0);
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 3));
        Assert.Equal(0u, _world.LastObject);
    }

    [Fact]
    public void RecordedAutoOpenRunsSemanticActionWithoutLiveTimer()
    {
        Start(0x1B, 0x1A); Enter(); _host.Dispatch(Item(Bag), 2);
        _seam.Game.GetScene<GameScene>().DoubleClickDelayed(Bag);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.AutoOpen, 2, Bag, 0, 0, 0, 0, 0);
        _host.ApplyAutomatic(action, 3);
        Assert.Equal(Bag, _world.LastObject);
        Assert.Equal(new byte[] { 0x06, 0x40, 0, 2, 0 }, _host.Effects.Outgoing(_host.Effects.OutgoingCount - 1).ToArray());
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4));
    }
    [Fact]
    public void RecordedGumpCallbackUsesDecodedMemoryControlsOnce()
    {
        Start(0x1B, 0xB0); Enter();
        const string layout = "{ page 0 }{ button 1 2 3 4 1 0 7 }";
        _host.Dispatch(new PacketBuilder(0xB0, true).U32(Player).U32(99).U32(10).U32(20).U16(layout.Length).Ascii(layout, layout.Length).U16(0).Build(), 2);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.GumpResponse, 2, 99, 7, Player, 0, 0, 0);
        _host.ApplyAutomatic(action, 3, new byte[] { 0, 0, 0, 0 });
        Assert.Equal(Convert.FromHexString("B100170000000100000063000000070000000000000000"),
            _host.Effects.Outgoing(_host.Effects.OutgoingCount - 1).ToArray());
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4, new byte[] { 0, 0, 0, 0 }));
    }

    [Fact]
    public void RecordedTargetCallbackMutatesTargetStateAndAuditsResponse()
    {
        Start(0x1B, 0x6C); Enter();
        _host.Dispatch(new PacketBuilder(0x6C, false).U8(0).U32(0x1234).U8(0).Zero(12).Build(), 2);
        Assert.True(_world.TargetManager.IsTargeting);
        int before = _host.Effects.OutgoingCount;
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.TargetResponse, 2, Player, 0, 0x1234, 0, 0, 0);
        _host.ApplyAutomatic(action, 3, new byte[] { 0, 0, 0, 0 });
        Assert.False(_world.TargetManager.IsTargeting);
        Assert.Equal(before + 2, _host.Effects.OutgoingCount);
        Assert.Equal(0x6C, _host.Effects.Outgoing(before)[0]);
        Assert.Equal(0x34, _host.Effects.Outgoing(before + 1)[0]);
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4, new byte[] { 0, 0, 0, 0 }));
    }

    [Fact]
    public void LocalActionSuppliesOutgoingCause()
    {
        Start(0x1B); Enter();
        _host.BeginClientAction(10);
        GameActions.SingleClick(_world, Player);
        Assert.Equal(10UL, _host.Effects.OutgoingCause(_host.Effects.OutgoingCount - 1));
        Assert.Throws<InvalidDataException>(() => _host.BeginClientAction(10));
    }
    [Fact]
    public void OversizeCompressedGumpRejectedBeforeInflate()
    {
        Start(0x1B, 0xDD); Enter();
        var packet = new PacketBuilder(0xDD, true).U32(Player).U32(99).U32(0).U32(0)
            .U32(4).U32(1048577).U32(0).Build();
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(packet, 2));
    }
    [Fact]
    public void CorruptCompressedHouseRejectedRatherThanPublishingEmptyHouse()
    {
        Start(0x1B, 0xF3, 0xD8); Enter();
        _host.Dispatch(new PacketBuilder(0xF3, false).U16(1).U8(2).U32(Bag).U16(1).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build(), 2);
        _world.FindItem(Bag).MultiInfo = new Microsoft.Xna.Framework.Rectangle(-1, -1, 2, 2);
        var packet = new PacketBuilder(0xD8, true).U8(3).U8(0).U32(Bag).U32(42).U32(0).U8(1)
            .U32((5u << 16) | (1u << 8)).U8(0).Build();
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(packet, 3));
    }

    [Fact]
    public void FeaturesMayArriveBeforeEntryWithoutReplacingBootstrap()
    {
        Start(0x1B, 0xB9);
        _host.Dispatch(new byte[] { 0xB9, 0, 0, 0, 1 }, 1);
        _host.Dispatch(Entry(), 2);
        Assert.Equal(Player, _world.Player.Serial);
        Assert.Equal((LockedFeatureFlags)1, _world.ClientLockedFeatures.Flags);
    }
    [Fact]
    public void StatusResponseRunsProductionWriterWithoutProfileOrWindowIo()
    {
        Start(0x1B, 0x11); Enter();
        _host.Dispatch(new PacketBuilder(0x11, true).U32(Player).Ascii("Replay actor", 30).U16(31).U16(50).U8(0).U8(0).Build(), 2);
        Assert.Equal("Replay actor", _world.Player.Name);
        Assert.Equal((ushort)31, _world.Player.Hits);
        Assert.Equal((ushort)50, _world.Player.HitsMax);
    }

    [Fact]
    public void JournalPreservesMemoryEntryAndTerminatesPersistence()
    {
        Start(0x1B); Enter();
        ProfileManager.CurrentProfile.SaveJournalToFile = false;
        int before = ClassicUO.Game.Managers.JournalManager.Entries.Count;
        _world.Journal.Add("replay diagnostic", 2, "actor", Player, TextType.SYSTEM);
        Assert.Equal(before + 1, ClassicUO.Game.Managers.JournalManager.Entries.Count);
        Assert.Equal(1, _host.Effects.PersistenceCount);
    }

    [Fact]
    public void HostCreatesAndRegistersWorldInsideOfflineScope()
    {
        var previous = _seam.Game.UO.World;
        _host = new ReplayOfflineHost(null);
        _host.Begin(Header(0x1B));
        _host.Dispatch(Entry(), 1);
        Assert.Equal(Player, _seam.Game.UO.World.Player.Serial);
        _host.End();
        Assert.Same(previous, _seam.Game.UO.World);
    }

    [Fact]
    public void ServerCannotSelectClientOnlyTargetAction()
    {
        Start(0x1B, 0x6C); Enter();
        var packet = new PacketBuilder(0x6C, false).U8(0xEE).U32(0x1234).U8(0).Zero(12).Build();
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(packet, 2));
        Assert.False(_world.TargetManager.IsTargeting);
    }

    [Theory]
    [InlineData(0x70)]
    [InlineData(0xBF)]
    public void UnknownEffectOrExtendedVariantFailsBeforeHandler(byte id)
    {
        Start(0x1B, id); Enter();
        byte[] packet = id == 0x70
            ? new PacketBuilder(0x70, false).U8(4).Zero(26).Build()
            : new PacketBuilder(0xBF, true).U16(0x19).U8(0xFF).U32(Player).Build();
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(packet, 2));
    }

    [Fact]
    public void NonEmptyBorrowedWorldCannotEnterCleanReplay()
    {
        _world.Writer.UpsertWorldItem(Bag, 0xE75, 0, 1, 100, 120, 0, (Direction)0, 0, (Flags)0, 0,
            out _, out var placement);
        _world.Writer.PlaceWorldItem(placement);
        _host = new ReplayOfflineHost(_world);
        Assert.Throws<InvalidOperationException>(() => _host.Begin(Header(0x1B)));
    }
    [Fact]
    public void AudioWindowCallbacksTerminateAtOfflineService()
    {
        Start(0x1B); Enter();
        int before = _host.Effects.AudioCount;
        foreach (string name in new[] { "OnWindowActivated", "OnWindowDeactivated" })
            typeof(ClassicUO.Game.Managers.AudioManager).GetMethod(name,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(_seam.Game.Audio, new object[] { null, EventArgs.Empty });
        Assert.Equal(before + 2, _host.Effects.AudioCount);
    }

    private static byte[] ServerGump(uint sender, uint id, string layout, bool emptyLine = false)
    {
        var p = new PacketBuilder(0xB0, true).U32(sender).U32(id).U32(10).U32(20)
            .U16(layout.Length).Ascii(layout, layout.Length).U16(emptyLine ? 1 : 0);
        if (emptyLine) p.U16(0);
        return p.Build();
    }
    private static byte[] Deflate(byte[] plain)
    {
        using var output = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.SmallestSize, true)) z.Write(plain);
        return output.ToArray();
    }
    private static byte[] CompressedGump(byte[] layout, int decoded, uint lineCount = 0, byte[] text = null)
    {
        var p = new PacketBuilder(0xDD, true).U32(Player).U32(99).U32(10).U32(20)
            .U32((uint)layout.Length + 4).U32((uint)decoded).Bytes(layout).U32(lineCount);
        if (lineCount != 0)
        {
            byte[] compressed = Deflate(text);
            p.U32((uint)compressed.Length + 4).U32((uint)text.Length).Bytes(compressed);
        }
        return p.Build();
    }
    [Fact]
    public void EmptyUncompressedGumpLineIsValid()
    {
        Start(0x1B, 0xB0); Enter();
        _host.Dispatch(ServerGump(Player, 99, "{ page 0 }", true), 2);
        Assert.Equal(string.Empty, Assert.Single(_host.Effects.FindGump(Player, 99).Lines));
    }
    [Fact]
    public void CorruptCompressedGumpLayoutIsRejected()
    {
        Start(0x1B, 0xDD); Enter();
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(CompressedGump(new byte[] { 0 }, 1), 2));
    }
    [Fact]
    public void DeclaredGumpInflationSizeMustMatch()
    {
        Start(0x1B, 0xDD); Enter();
        byte[] layout = System.Text.Encoding.UTF8.GetBytes("{ page 0 }");
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(CompressedGump(Deflate(layout), layout.Length + 1), 2));
    }
    [Fact]
    public void MissingCompressedGumpTextLineIsRejected()
    {
        Start(0x1B, 0xDD); Enter();
        byte[] layout = System.Text.Encoding.UTF8.GetBytes("{ page 0 }");
        Assert.Throws<InvalidDataException>(() => _host.Dispatch(CompressedGump(Deflate(layout), layout.Length, 2, new byte[] { 0, 1, 0, 65 }), 2));
    }
    [Theory]
    [InlineData(false, 100, 176, 139)] [InlineData(true, 100, 176, 139)]
    [InlineData(false, 200, 181, 149)] [InlineData(true, 200, 181, 149)]
    public void OpenContainerClampsIncomingItemThroughProductionBounds(bool list, int scale, int x, int y)
    {
        Start(0x1B, 0x1A, 0x24, 0x25, 0x3C); Enter();
        ProfileManager.CurrentProfile.ContainersScale = (byte)scale;
        ClassicUO.Game.Managers.UIManager.ContainerScale = scale / 100f;
        _seam.ResidentArt(0x1000, 10, 20);
        _host.Dispatch(Item(Bag), 2);
        _host.Dispatch(new PacketBuilder(0x24, false).U32(Bag).U16(0x3C).U16(0).Build(), 3);
        var p = new PacketBuilder(list ? (byte)0x3C : (byte)0x25, list);
        if (list) p.U16(1);
        p.U32(Child).U16(0x1000).U8(0);
        p.U16(1).U16(500).U16(500).U8(0).U32(Bag).U16(0);
        _host.Dispatch(p.Build(), 4);
        Assert.Equal((ushort)x, _world.FindItem(Child).X);
        Assert.Equal((ushort)y, _world.FindItem(Child).Y);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void CorpseOpenBookkeepingOrExplicitGridRejection(int grid)
    {
        Start(0x1B, 0xF3, 0x24); Enter();
        _host.Dispatch(new PacketBuilder(0xF3, false).U16(1).U8(0).U32(Bag).U16(0x2006).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build(), 2);
        ProfileManager.CurrentProfile.GridLootType = grid;
        _world.PlayerState.ManualOpenedCorpses.Add(Bag);
        byte[] p = new PacketBuilder(0x24, false).U32(Bag).U16(9).U16(0).Build();
        if (grid == 0)
        {
            _host.Dispatch(p, 3);
            Assert.DoesNotContain(Bag, _world.PlayerState.ManualOpenedCorpses);
        }
        else
        {
            Assert.StartsWith("UNSUPPORTED_INPUT:", Assert.Throws<InvalidDataException>(() => _host.Dispatch(p, 3)).Message);
            Assert.Contains(Bag, _world.PlayerState.ManualOpenedCorpses);
        }
        Assert.Empty(ClassicUO.Game.Managers.UIManager.Gumps);
    }
    [Fact]
    public void LocalContainerCannotEmitServerGumpResponse()
    {
        Start(0x1B, 0x1A, 0x24); Enter(); _host.Dispatch(Item(Bag), 2);
        _host.Dispatch(new PacketBuilder(0x24, false).U32(Bag).U16(0x3C).U16(0).Build(), 3);
        int before = _host.Effects.OutgoingCount;
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.GumpResponse, 3, 0x3C, 7, Bag, 0, 0, 0);
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4, new byte[] { 0, 0, 0, 0 }));
        Assert.Equal(before, _host.Effects.OutgoingCount);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ServerGumpResponseClosesItemViewAndHandlesPosition(bool noMove)
    {
        Start(0x1B, 0x1A, 0x24, 0xB0); Enter(); _host.Dispatch(Item(Bag), 2);
        _host.Dispatch(new PacketBuilder(0x24, false).U32(Bag).U16(0x3C).U16(0).Build(), 3);
        _host.Dispatch(ServerGump(Bag, 99, (noMove ? "{ nomove }" : "") + "{ button 1 2 3 4 1 0 7 }"), 4);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.GumpResponse, 4, 99, 7, Bag, 0, 0, 0);
        _host.ApplyAutomatic(action, 5, new byte[] { 0, 0, 0, 0 });
        Assert.False(_world.FindItem(Bag).Opened);
        Assert.Equal(!noMove, ClassicUO.Game.Managers.UIManager.GetGumpCachePosition(99, out var position));
        if (!noMove) Assert.Equal(new Microsoft.Xna.Framework.Point(10, 20), position);
    }
    [Fact]
    public void ZeroSenderCannotEmitServerGumpResponse()
    {
        Start(0x1B, 0xB0); Enter(); _host.Dispatch(ServerGump(0, 99, "{ page 0 }"), 2);
        int before = _host.Effects.OutgoingCount;
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.GumpResponse, 2, 99, 7, 0, 0, 0, 0);
        Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 3, new byte[] { 0, 0, 0, 0 }));
        Assert.Equal(before, _host.Effects.OutgoingCount);
    }
    [Fact]
    public void UnsupportedItemPropertyLayoutIsNotSilentlyStored()
    {
        Start(0x1B, 0xB0); Enter();
        var ex = Assert.Throws<InvalidDataException>(() => _host.Dispatch(ServerGump(Player, 99,
            "{ button 1 2 3 4 1 0 7 }{ itemproperty 1 }"), 2));
        Assert.StartsWith("UNSUPPORTED_INPUT:", ex.Message);
        Assert.Contains("itemproperty", ex.Message);
    }
    [Fact]
    public void HarmfulTargetConfirmationNeverCreatesInteractiveUi()
    {
        Start(0x1B, 0x78, 0x6C); Enter();
        _world.Writer.SetNotoriety(_world.Player, NotorietyFlag.Innocent);
        ProfileManager.CurrentProfile.EnabledCriminalActionQuery = true;
        _host.Dispatch(new PacketBuilder(0x78, true).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(0).U8(0).U8(1).U32(0).Build(), 2);
        _host.Dispatch(new PacketBuilder(0x6C, false).U8(0).U32(0x1234).U8(1).Zero(12).Build(), 3);
        var action = new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
            ReplayCallbackId.TargetResponse, 3, 2, 0, 0x1234, 0, 0, 0);
        Assert.StartsWith("UNSUPPORTED_INPUT:", Assert.Throws<InvalidDataException>(() => _host.ApplyAutomatic(action, 4, new byte[] { 0, 0, 0, 0 })).Message);
        Assert.Empty(ClassicUO.Game.Managers.UIManager.Gumps);
    }
    [Fact]
    public void ReplayCursorDoesNotMutatePreviousHeldItem()
    {
        var oldCursor = _seam.Game.UO.GameCursor;
        var priorWorld = new World();
        var held = priorWorld.Writer.UpsertWorldItem(Bag, 0xE75, 0, 1, 100, 120, 0, (Direction)0, 0, (Flags)0, 0, out _, out var placement);
        priorWorld.Writer.PlaceWorldItem(placement);
        oldCursor.ItemHold.Set(held, 1);
        oldCursor.ItemHold.Dropped = true;
        try
        {
            Start(0x1B, 0x1A); Enter(); _host.Dispatch(Item(Bag), 2);
            Assert.NotSame(oldCursor, _seam.Game.UO.GameCursor);
            Assert.True(oldCursor.ItemHold.Enabled);
            Assert.True(oldCursor.ItemHold.Dropped);
            priorWorld.Clear();
            _host.End();
            Assert.Same(oldCursor, _seam.Game.UO.GameCursor);
            Assert.True(oldCursor.ItemHold.Enabled);
        }
        finally
        {
            oldCursor.ItemHold.Clear();
            if (ReplayOfflineHost.Active == _host) priorWorld.Clear();
        }
    }
    [Fact]
    public void BorrowedContainerConfigurationIsCanonicalized()
    {
        var data = (System.Collections.Generic.Dictionary<ushort, ContainerData>)typeof(ClassicUO.Game.Managers.ContainerManager)
            .GetField("_data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(_world.ContainerManager);
        data[0x3C] = new ContainerData(0x3C, 0, 0, 1, 2, 3, 4);
        Start(0x1B);
        Assert.Equal(new Microsoft.Xna.Framework.Rectangle(44, 65, 186, 159), _world.ContainerManager.Get(0x3C).Bounds);
    }
    [Fact]
    public void RealWeatherPacketProducesJournalEntryAfterLogin()
    {
        Start(0x1B, 0x55, 0x65); Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
        int before = ClassicUO.Game.Managers.JournalManager.Entries.Count;
        _host.Dispatch(new byte[] { 0x65, 0, 10, 20 }, 3);
        Assert.Equal(before + 1, ClassicUO.Game.Managers.JournalManager.Entries.Count);
        Assert.True(_host.Effects.PersistenceCount > 0);
    }
    [Fact]
    public void UnknownOplDiscriminatorFailsAdmission()
    {
        Start(0x1B, 0xD6); Enter();
        var p = new PacketBuilder(0xD6, true).U16(2).U32(Bag).U16(0).U32(1).U32(0).Build();
        var ex = Assert.Throws<InvalidDataException>(() => _host.Dispatch(p, 2));
        Assert.StartsWith("UNSUPPORTED_INPUT:", ex.Message);
        Assert.Contains("0xD6", ex.Message);
    }
    [Fact]
    public void UnknownHousePlaneModeFailsAdmission()
    {
        Start(0x1B, 0xF3, 0xD8); Enter();
        _host.Dispatch(new PacketBuilder(0xF3, false).U16(1).U8(2).U32(Bag).U16(1).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build(), 2);
        _world.FindItem(Bag).MultiInfo = new Microsoft.Xna.Framework.Rectangle(-1, -1, 2, 2);
        byte[] plane = Deflate(new byte[] { 0, 0x64, 1, 0, 7 });
        var p = new PacketBuilder(0xD8, true).U8(3).U8(0).U32(Bag).U32(42).U32(0).U8(1)
            .U32((3u << 28) | (5u << 16) | ((uint)plane.Length << 8)).Bytes(plane).Build();
        var ex = Assert.Throws<InvalidDataException>(() => _host.Dispatch(p, 3));
        Assert.StartsWith("UNSUPPORTED_INPUT:", ex.Message);
        Assert.Contains("0xD8", ex.Message);
    }

    [Fact]
    public void HostConstructionNeverCreatesOrReadsContainerCustomization()
    {
        string output = Environment.GetEnvironmentVariable("CUO_REPLAY_TEST_OUTPUT") ?? Path.GetTempPath();
        string root = Path.GetFullPath(Path.Combine(output, "container-probe-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        // The child compares root with its current directory, which the OS reports with links resolved (macOS: /var -> /private/var).
        root = ResolveLinks(root);
        string program = "using System; using System.Reflection; public static class Entry { public static int Main(string[] args) { try { Assembly.LoadFrom(args[0]).GetType(\"ClassicUO.UnitTests.Replay.ReplayOfflineHostTests\").GetMethod(\"RunContainerConfigurationProbe\").Invoke(null, new object[] { args[1] }); return 0; } catch (Exception e) { Console.Error.WriteLine(e); return 1; } } }";
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
            .Select(f => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(f));
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("ReplayContainerProbe",
            new[] { Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(program) }, refs,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.ConsoleApplication));
        string assembly = Path.Combine(root, "ReplayContainerProbe.dll");
        using (var stream = File.Create(assembly))
        {
            var emit = compilation.Emit(stream);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        }
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ClassicUO.UnitTests.runtimeconfig.json"),
            Path.Combine(root, "ReplayContainerProbe.runtimeconfig.json"));
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add(typeof(ReplayOfflineHostTests).Assembly.Location);
        start.ArgumentList.Add(root);
        using var process = System.Diagnostics.Process.Start(start);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        bool done = process.WaitForExit(30000);
        if (!done) process.Kill(true);
        Assert.True(done, "CPU container probe timed out");
        string diagnostic = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(root, "probe.log"), diagnostic);
        Assert.True(process.ExitCode == 0, diagnostic);
    }

    private static string ResolveLinks(string directory)
    {
        string resolved = Path.GetPathRoot(directory);

        foreach (string part in directory.Substring(resolved.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, part);
            resolved = new DirectoryInfo(resolved).ResolveLinkTarget(true)?.FullName ?? resolved;
        }

        return resolved;
    }

    public static void RunContainerConfigurationProbe(string root)
    {
        using var seam = new GameSeam(mapBlocks: 16);
        string owned = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        Assert.Equal(owned, Path.GetFullPath(CUOEnviroment.ExecutablePath).TrimEnd(Path.DirectorySeparatorChar));
        string data = Path.GetFullPath(Path.Combine(owned, "Data"));
        Assert.True(data.StartsWith(owned + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (Directory.Exists(data)) Directory.Delete(data, true); // only this fresh child process's owned fixture directory
        using (var host = new ReplayOfflineHost())
        {
            host.Begin(Header(0x1B));
            Assert.Equal(new Microsoft.Xna.Framework.Rectangle(44, 65, 186, 159), host.World.ContainerManager.Get(0x3C).Bounds);
        }
        Assert.False(Directory.Exists(data), "offline Begin created a customization directory");
        File.WriteAllText(data, "a file deliberately blocks the customization directory");
        using (var host = new ReplayOfflineHost())
        {
            host.Begin(Header(0x1B));
            host.World.ContainerManager.BuildContainerFile(true);
            Assert.Equal(new Microsoft.Xna.Framework.Rectangle(44, 65, 186, 159), host.World.ContainerManager.Get(0x3C).Bounds);
        }
        Assert.True(File.Exists(data));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Rereview_PreviousJournalMustBePreserved(bool full)
    {
        var entries = ClassicUO.Game.Managers.JournalManager.Entries;
        var saved = entries.ToArray();
        entries.Clear();
        var sentinel = new ClassicUO.Game.Managers.JournalEntry { Text = "previous tool journal" };
        for (int i = 0; i < (full ? ClassicUO.Game.Constants.MAX_JOURNAL_HISTORY_COUNT : 0); i++)
            entries.AddToBack(i == 0 ? sentinel : new ClassicUO.Game.Managers.JournalEntry { Text = "previous " + i });
        var before = entries.ToArray();
        try
        {
            _host = new ReplayOfflineHost(_world);
            var rejection = Xunit.Record.Exception(() => _host.Begin(Header(0x1B, 0x55, 0x65)));
            if (rejection == null)
            {
                _world.MapIndex = 0;
                _world.Map.LoadEmptyChunkForTest(12, 15);
                Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
                _host.Dispatch(new byte[] { 0x65, 0, 10, 20 }, 3);
                _host.End();
            }
            else Assert.IsType<InvalidOperationException>(rejection);
            Assert.Equal("previous tool journal", sentinel.Text);
            Assert.Equal(before, entries.ToArray());
        }
        finally { entries.Clear(); foreach (var entry in saved) entries.AddToBack(entry); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreviousProcessModelsSurviveReplayAndTeardownFailure(bool failClear)
    {
        ulong sequence = ClassicUO.Game.Map.TileOrder.NextSeq;
        long pushes = ClassicUO.Game.WorldEcs.InputPushes;
        var random = ClassicUO.Utility.RandomHelper.Save();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var clearField = typeof(World).GetField("_effectManager", flags);
        var effectManager = clearField.GetValue(_world);
        var previousJournal = ClassicUO.Game.Managers.JournalManager.Entries;
        var previousRequests = PacketHandlers.OldRequests;
        PacketHandlers.AddMegaClilocRequest(0x40000099);
        int requests = previousRequests.PendingCount;
        try
        {
            Start(0x1B, 0x55, 0x65); Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
            _host.Dispatch(new byte[] { 0x65, 0, 10, 20 }, 3);
            Assert.NotSame(previousJournal, ClassicUO.Game.Managers.JournalManager.Entries);
            Assert.NotSame(previousRequests, PacketHandlers.OldRequests);
            if (failClear) clearField.SetValue(_world, null);
            var error = Xunit.Record.Exception(() => _host.End());
            if (failClear) Assert.IsType<NullReferenceException>(error);
            else Assert.Null(error);
            Assert.Same(previousJournal, ClassicUO.Game.Managers.JournalManager.Entries);
            Assert.Same(previousRequests, PacketHandlers.OldRequests);
            Assert.Equal(requests, previousRequests.PendingCount);
            Assert.Equal(sequence, ClassicUO.Game.Map.TileOrder.NextSeq);
            Assert.Equal(pushes, ClassicUO.Game.WorldEcs.InputPushes);
            Assert.Equal(random, ClassicUO.Utility.RandomHelper.Save());
        }
        finally
        {
            clearField.SetValue(_world, effectManager);
            _host?.End();
            PacketHandlers.ResetMegaClilocRequestsForTests();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JournalStartsEmptyAndRestoresExactStorageAfterOverflow(bool full)
    {
        var entries = ClassicUO.Game.Managers.JournalManager.Entries;
        var saved = entries.ToArray();
        entries.Clear();
        var sentinel = new ClassicUO.Game.Managers.JournalEntry { Text = "previous tool journal", Hue = 12 };
        if (full)
            for (int i = 0; i < ClassicUO.Game.Constants.MAX_JOURNAL_HISTORY_COUNT; i++) entries.AddToBack(sentinel);
        var before = entries.ToArray();
        try
        {
            Start(0x1B, 0x55, 0x65);
            Assert.NotSame(entries, ClassicUO.Game.Managers.JournalManager.Entries);
            Assert.Empty(ClassicUO.Game.Managers.JournalManager.Entries);
            Enter(); _host.Dispatch(new byte[] { 0x55 }, 2);
            _host.Dispatch(new byte[] { 0x65, 0, 10, 20 }, 3);
            Assert.Contains(ClassicUO.Game.Managers.JournalManager.Entries, e => e.Text == "It begins to rain.");
            for (int i = 0; i <= ClassicUO.Game.Constants.MAX_JOURNAL_HISTORY_COUNT; i++)
                _world.Journal.Add("replay " + i, 4, "replay", null, TextType.SYSTEM);
            Assert.Equal("previous tool journal", sentinel.Text);
            Assert.Equal((ushort)12, sentinel.Hue);
            Assert.Equal(before, entries.ToArray());
            _host.End(); _host.End(); _host.Dispose();
            Assert.Same(entries, ClassicUO.Game.Managers.JournalManager.Entries);
            Assert.Equal(before, ClassicUO.Game.Managers.JournalManager.Entries.ToArray());
        }
        finally
        {
            _host?.End();
            entries.Clear();
            foreach (var entry in saved) entries.AddToBack(entry);
        }
    }

    [Fact]
    public void ReplayDetachesObserversAndRestoresPoolsAndAssetCaches()
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var poolField = typeof(WornCache).GetField("_pool", flags);
        var pool = poolField.GetValue(null);
        var callback = ClassicUO.Game.Map.FirstSightArt.PlacedForTests;
        var spanMode = SpanBuffers.ModeOverride;
        bool traceAny = ClassicUO.Network.Harness.NetTrace.Any;
        var maps = _seam.Game.UO.FileManager.Maps;
        var cacheField = maps.GetType().GetField("_regions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var mapCache = cacheField.GetValue(maps);
        bool prefetch = ClassicUO.Assets.MapLoader.PrefetchEnabled;
        int observed = 0;
        Action<ushort> observer = _ => observed++;
        ClassicUO.Game.Map.FirstSightArt.PlacedForTests = observer;
        SpanBuffers.ModeOverride = SpanBufferMode.CheckNew;
        ClassicUO.Network.Harness.NetTrace.Any = true;
        try
        {
            Start(0x1B, 0x2D); Enter();
            Assert.Null(ClassicUO.Game.Map.FirstSightArt.PlacedForTests);
            Assert.False(ClassicUO.Network.Harness.NetTrace.Any);
            Assert.Equal(SpanBufferMode.New, SpanBuffers.Mode);
            Assert.NotSame(pool, poolField.GetValue(null));
            Assert.NotSame(mapCache, cacheField.GetValue(maps));
            Assert.False(ClassicUO.Assets.MapLoader.PrefetchEnabled);
            _host.Dispatch(new PacketBuilder(0x2D, false).U32(Player).U16(100).U16(73).U16(90).U16(80).U16(70).U16(60).Build(), 2);
            Assert.Equal((ushort)73, _world.Player.Hits);
            Assert.Equal((byte)73, _world.Player.HitsPercentage);
            Assert.Equal(0, observed);
            _host.End();
            Assert.Same(observer, ClassicUO.Game.Map.FirstSightArt.PlacedForTests);
            Assert.True(ClassicUO.Network.Harness.NetTrace.Any);
            Assert.Equal(SpanBufferMode.CheckNew, SpanBuffers.Mode);
            Assert.Same(pool, poolField.GetValue(null));
            Assert.Same(mapCache, cacheField.GetValue(maps));
            Assert.Equal(prefetch, ClassicUO.Assets.MapLoader.PrefetchEnabled);
        }
        finally
        {
            _host?.End();
            ClassicUO.Game.Map.FirstSightArt.PlacedForTests = callback;
            SpanBuffers.ModeOverride = spanMode;
            ClassicUO.Network.Harness.NetTrace.Any = traceAny;
        }
    }

    [Fact]
    public void BusyMapLoaderRefusesBeginWithoutChangingPreviousGlobals()
    {
        var maps = _seam.Game.UO.FileManager.Maps;
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var pending = (System.Collections.IDictionary)maps.GetType().GetField("_pending", flags).GetValue(maps);
        var valueType = pending.GetType().GetGenericArguments()[1];
        var table = NetClient.Socket.PacketsTable;
        var dispatcher = PacketHandlers.Handler;
        var journal = ClassicUO.Game.Managers.JournalManager.Entries;
        var profile = ProfileManager.CurrentProfile;
        pending.Add(1L, Activator.CreateInstance(valueType)); // no task is started
        try
        {
            _host = new ReplayOfflineHost(_world);
            Assert.Throws<InvalidOperationException>(() => _host.Begin(Header(0x1B)));
            Assert.Same(table, NetClient.Socket.PacketsTable);
            Assert.Same(dispatcher, PacketHandlers.Handler);
            Assert.Same(journal, ClassicUO.Game.Managers.JournalManager.Entries);
            Assert.Same(profile, ProfileManager.CurrentProfile);
            Assert.Null(ReplayOfflineHost.Active);
            Assert.Null(_seam.Game.Scene);
            Assert.Single(pending.Keys.Cast<object>());
        }
        finally { pending.Remove(1L); }
    }

    private sealed class ReviewHealthBar : ClassicUO.Game.UI.Gumps.BaseHealthBarGump
    {
        public ReviewHealthBar(World world) : base(world, 123u, 0u) { }
        protected override void BuildGump() { }
    }
    [Fact]
    public void Review_EndMustPreservePreviousUiModels()
    {
        var bar = new ReviewHealthBar(new World());
        ClassicUO.Game.Managers.UIManager.Gumps.AddLast(bar);
        var profile = ProfileManager.CurrentProfile;
        _host = new ReplayOfflineHost(_world);
        Assert.Throws<InvalidOperationException>(() => _host.Begin(Header(0x1B)));
        Assert.Null(ReplayOfflineHost.Active);
        Assert.Null(_seam.Game.Scene);
        Assert.Same(profile, ProfileManager.CurrentProfile);
        _host.End();
        Assert.Same(bar, ClassicUO.Game.Managers.UIManager.GetGump<ReviewHealthBar>());
        Assert.False(bar.IsDisposed);
    }
    [Fact]
    public void Review_ClearFailureMustDetachOfflineScene()
    {
        Start(0x1B);
        var field = typeof(World).GetField("_effectManager", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var previous = field.GetValue(_world);
        var scene = _seam.Game.Scene;
        var profile = ProfileManager.CurrentProfile;
        field.SetValue(_world, null); // fault injection: World.Clear fails after its initial removals
        bool leftInstalled;
        try
        {
            Assert.Throws<NullReferenceException>(() => _host.End());
            Assert.Null(ReplayOfflineHost.Active);
            Assert.NotSame(profile, ProfileManager.CurrentProfile);
            leftInstalled = ReferenceEquals(scene, _seam.Game.Scene) && !scene.IsDestroyed;
        }
        finally
        {
            field.SetValue(_world, previous);
            _seam.Game.SetSceneForTests(null); // avoid executing live Unload against restored globals
        }
        Assert.False(leftInstalled, "End removed the offline guard but left its loaded scene installed; subsequent Dispose would run live Unload");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TeardownFailureStillResetsDispatcherAndReturnsOwnedBuffers(bool failScene)
    {
        var previousProfile = ProfileManager.CurrentProfile;
        Start(0x1B);
        Enter();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var owner = failScene ? (object)_seam.Game.Scene : _world;
        var field = owner.GetType().GetField(failScene ? "_useItemQueue" : "_effectManager", flags);
        var previous = field.GetValue(owner);
        var buffer = (System.Collections.Generic.List<uint>)typeof(PacketHandlers).GetField("_customHouseRequests", flags).GetValue(PacketHandlers.Handler);
        // Seed dispatcher state independently of the world and fail either Clear or scene Unload.
        buffer.Add(1);
        field.SetValue(owner, null);
        try
        {
            Assert.Throws<NullReferenceException>(() => _host.Dispose());
            Assert.Null(_seam.Game.Scene);
            Assert.Null(ReplayOfflineHost.Active);
            Assert.Same(previousProfile, ProfileManager.CurrentProfile);
            Assert.Empty(buffer);
            Assert.Null(typeof(ReplayOfflineHost).GetField("_callbacks", flags).GetValue(_host));
            _host.Dispose();
        }
        finally
        {
            field.SetValue(owner, previous);
            _seam.Game.SetSceneForTests(null);
        }
    }

}
#endif
