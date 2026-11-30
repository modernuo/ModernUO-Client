#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Fact]
    public void PredictiveMoveAckReject()
    {
        using var fixture = new SessionFixture();
        var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1);
        host.World.Map.LoadEmptyChunkForTest(12, 15);
        for (ushort x = 98; x <= 103; x++)
            for (ushort y = 118; y <= 123; y++) Land.Create(host.World, 0).SetInWorldTile(x, y, 0);
        var actions = new ReplayClientActions(host, header);
        // Face east, then make a real predicted tile move. Ack keeps prediction; reject rewinds through WorldWriter.
        ApplyAction(actions, 2, new(ReplayActionKind.PredictMove, 0, 0, 0, 1, 0, 2, 0, 0, 0));
        Assert.Equal(1, host.World.Player.Walker.StepsCount);
        Assert.Equal((ushort)100, host.World.Player.Walker.StepInfos[0].X);
        host.Dispatch(new byte[] { 0x22, 0, 1 }, 3);
        Assert.True(host.World.Player.Walker.StepInfos[0].Accepted);
        clock.Latch(500000);
        ApplyAction(actions, 4, new(ReplayActionKind.PredictMove, 0, 0, 0, 1, 0, 2, 1, 0, 0));
        Assert.Equal((ushort)101, host.World.Player.Walker.StepInfos[1].X);
        Assert.Equal(2, host.World.Player.Walker.UnacceptedPacketsCount + 1);
        host.Dispatch(new PacketBuilder(0x21, false).U8(1).U16(100).U16(120).U8(2).I8(0).Build(), 5);
        Assert.Equal((ushort)100, host.World.Player.X);
        Assert.Equal(0, host.World.Player.Walker.StepsCount);
        Assert.Equal(0, host.World.Player.Steps.Count);
        Assert.Equal(1, host.World.Player.Walker.ServerDenies);
    }

    [Fact]
    public void PredictMoveRejectsMissingSequenceHistory()
    {
        using var fixture = new SessionFixture();
        var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1);
        var actions = new ReplayClientActions(host, header);
        int outgoing = host.Effects.OutgoingCount;
        Assert.Throws<InvalidDataException>(() => ApplyAction(actions, 2, new(ReplayActionKind.PredictMove, 0, 0, 0, 1, 0, 2, 7, 0, 0)));
        Assert.Equal(outgoing, host.Effects.OutgoingCount);
        Assert.Equal(0, host.World.Player.Steps.Count);
    }

    [Fact]
    public void TurnNeverBecomesAnUnrecordedTranslation()
    {
        using var fixture = new SessionFixture(); var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header); host.Dispatch(EntryPacket(), 1);
        host.World.Map.LoadEmptyChunkForTest(12, 15);
        for (ushort x = 98; x <= 103; x++)
            for (ushort y = 118; y <= 123; y++) Land.Create(host.World, 0).SetInWorldTile(x, y, 0);
        var actions = new ReplayClientActions(host, header);
        ApplyAction(actions, 2, new(ReplayActionKind.Turn, 0, 0, 0, 1, 0, 2, 0, 0, 0));
        clock.Latch(500000);
        Assert.Throws<InvalidDataException>(() => ApplyAction(actions, 3, new(ReplayActionKind.Turn, 0, 0, 0, 1, 0, 2, 0, 0, 0)));
        Assert.Equal((ushort)100, host.World.Player.Walker.StepInfos[0].X);
        Assert.Equal(1, host.World.Player.Walker.StepsCount);
    }

    [Fact]
    public void TypedSelectionAndSettingsPreserveMutationsWithoutOutgoingPackets()
    {
        using var fixture = new SessionFixture();
        var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1);
        var actions = new ReplayClientActions(host, header);
        int outgoing = host.Effects.OutgoingCount;
        ApplyAction(actions, 2, new(ReplayActionKind.Selection, 0, 0, 0, 1, 0, 1, 0, 0, 0));
        Assert.Same(host.World.Player, SelectedObject.Object);
        int slot = Array.FindIndex(header.Settings, s => s.Key == "mobile_fade_in");
        ApplyAction(actions, 3, new(ReplayActionKind.Setting, 0, 0, 0, (uint)slot, 0, 1, 0, 0, 0));
        Assert.True(Settings.GlobalSettings.MobileFadeIn);
        Assert.Equal(outgoing, host.Effects.OutgoingCount);
    }

    [Fact]
    public void CameraRendererTierWindowAndStructuredProfileUseTypedState()
    {
        using var fixture = new SessionFixture(); var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1); var actions = new ReplayClientActions(host, header);
        ApplyAction(actions, 2, new(ReplayActionKind.Camera, 0, 0, 0, 0, 0, 101, 121, 3, 2));
        ApplyAction(actions, 3, new(ReplayActionKind.Zoom, 0, 0, 0, 0, 0, 0x3fc00000, 3, 0, 0));
        Span<byte> viewport = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(viewport[8..], 800); BinaryPrimitives.WriteUInt32LittleEndian(viewport[12..], 600);
        ApplyAction(actions, 4, new(ReplayActionKind.Window, 0, 0, 0, 0x3f800000, 0, 800, 600, 800, 600), viewport);
        Assert.Equal(800u, actions.Geometry.Width); Assert.Equal(1.5f, Client.Game.Scene.Camera.Zoom);
        Assert.Equal(800, Client.Game.Scene.Camera.Bounds.Width);
        ApplyAction(actions, 5, new(ReplayActionKind.Renderer, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        ApplyAction(actions, 6, new(ReplayActionKind.Tier, 0, 0, 0, 0, 0, 2, 0, 0, 0));
        Assert.Equal(ReplayRenderer.Legacy, actions.Renderer); Assert.Equal(ReplayTier.High, actions.Tier);
        int slot = Array.FindIndex(header.Profile, p => p.Key == "GameWindowSize");
        Assert.True(slot >= 0);
        ApplyAction(actions, 7, new(ReplayActionKind.Profile, 0, 0, 0, (uint)slot, 0, 0, 0, 0, 0), "[700,500]"u8);
        Assert.Equal(new Microsoft.Xna.Framework.Point(700, 500), ProfileManager.CurrentProfile.GameWindowSize);
    }

    private static void ApplyAction(ReplayClientActions actions, ulong sequence, ReplayAction action, ReadOnlySpan<byte> extension = default)
    {
        Span<byte> payload = stackalloc byte[128];
        int n = ReplayPayloads.ClientAction(payload, action, extension);
        actions.Apply(new ReplayEvent(ReplayEventKind.ClientAction, sequence, 0, 1, ReplayPhase.LocalInput, payload[..n]));
    }

    [Fact]
    public void CameraActionsDoNotAllocateAfterWarmup()
    {
        using var fixture = new SessionFixture(); var header = MovementHeader();
        using var clock = new ReplayClock(header, ReplayClockMode.Replay);
        using var host = new ReplayOfflineHost(new World { WarmupDone = true }); host.Begin(header);
        host.Dispatch(EntryPacket(), 1); var actions = new ReplayClientActions(host, header);
        ulong sequence = 2;
        ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
        {
            sequence++;
            ApplyAction(actions, sequence, new(ReplayActionKind.Camera, 0, 0, 0, 0, 0, 101, 121, 3, (long)sequence));
        });
    }

    private static byte[] EntryPacket() => new PacketBuilder(0x1B, false).U32(1).U32(0).U16(0x190)
        .U16(100).U16(120).U16(0).U8(3).Zero(19).Build();

    private static ReplayHeader MovementHeader()
    {
        var header = HostHeader();
        var table = new PacketsTable(PacketPipe.Version);
        var rows = new[] { (byte)0x1B, (byte)0x21, (byte)0x22 }.Select(id =>
            new ReplayPacketDefinition(ReplayPacketDirection.Server, id, table.GetPacketLength(id))).ToArray();
        return header with { PacketTable = rows, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(rows) };
    }
}
#endif
