#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// Keep this corpus independent of Coverage: a policy addition must supply a real fixture here.
public sealed partial class ReplayOfflineHostTests
{
    internal void DriveStaticStateCorpus()
    {
        byte[] ids = Enumerable.Range(0, 256).Select(i => (byte)i).Where(i => ReplayPacketPolicy.Coverage(i) != null).ToArray();
        var seen = new HashSet<byte>();
        var callbacks = new HashSet<ReplayCallbackId>();
        ulong sequence = 0;
        _host = new ReplayOfflineHost(_world);
        _host.Begin(Header(ids));
        void Send(byte[] packet)
        {
            _host.Dispatch(packet, ++sequence);
            seen.Add(packet[0]);
        }
        void Callback(ReplayCallbackId kind, ulong cause, uint subject, byte flags = 0, long a = 0,
            long b = 0, long c = 0, long d = 0, byte[] data = null)
        {
            _host.ApplyAutomatic(new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
                kind, cause, subject, flags, a, b, c, d), ++sequence, data ?? Array.Empty<byte>());
            callbacks.Add(kind);
        }
        Send(Entry());
        _world.Map.LoadEmptyChunkForTest(12, 15);
        Send(new byte[] { 0x55 });
        Callback(ReplayCallbackId.LoginDoubleClick, sequence, Player);
        Send(Item(Bag));
        _seam.Game.GetScene<GameScene>().DoubleClickDelayed(Bag);
        Callback(ReplayCallbackId.AutoOpen, sequence, Bag);
        Send(new PacketBuilder(0x2E, false).U32(Bag).U16(1).U8(0).U8((int)Layer.OneHanded).U32(Player).U16(0).Build());
        Send(new PacketBuilder(0x11, true).U32(Player).Ascii("tripwire", 30).U16(30).U16(50).U8(0).U8(0).Build());
        Send(new PacketBuilder(0x2D, false).U32(Player).U16(100).U16(73).U16(90).U16(80).U16(70).U16(60).Build());
        Send(new PacketBuilder(0x25, false).U32(Child).U16(1).U8(0).U16(7).U16(12).U16(13).U8(0).U32(Bag).U16(2).Build());
        Send(new PacketBuilder(0x3C, true).U16(1).U32(Child).U16(1).U8(0).U16(8).U16(12).U16(13).U8(0).U32(Bag).U16(2).Build());
        Send(new PacketBuilder(0x24, false).U32(Bag).U16(0x3C).U16(0).Build());
        Send(new PacketBuilder(0x78, true).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(3).U8(0).U8(1).U32(0).Build());
        Send(new PacketBuilder(0x77, false).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(3).U8(0).U8(1).Build());
        Send(new PacketBuilder(0xD2, false).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(3).U8(0).U8(1).Zero(8).Build());
        Send(new PacketBuilder(0xD3, true).U32(2).U16(0x190).U16(101).U16(120).I8(0).U8(0).U16(3).U8(0).U8(1).Zero(6).U32(0).Build());
        Send(new PacketBuilder(0x20, false).U32(Player).U16(0x190).U8(0).U16(0).U8(0).U16(100).U16(120).U16(0).U8(0).I8(0).Build());
        Send(new PacketBuilder(0x21, false).U8(0).U16(100).U16(120).U8(0).I8(0).Build());
        Send(new byte[] { 0x22, 0, 1 });
        Send(new PacketBuilder(0xD6, true).U16(1).U32(Bag).U16(0).U32(42).U32(1042971).U16(0).U32(0).Build());
        Send(new PacketBuilder(0xDC, false).U32(Bag).U32(43).Build());
        byte[] NewItem(uint serial) => new PacketBuilder(0xF3, false).U16(1).U8(0).U32(serial).U16(0xE75).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build();
        Send(NewItem(Child));
        Send(new PacketBuilder(0xF7, true).U16(1).Bytes(NewItem(Child + 1)).Build());
        const uint foundation = 0x40000300;
        Send(new PacketBuilder(0xF3, false).U16(1).U8(2).U32(foundation).U16(1).U8(0)
            .U16(1).U16(1).U16(100).U16(120).I8(0).U8(0).U16(0).U8(0).U16(0).Build());
        _world.FindItem(foundation).MultiInfo = new Microsoft.Xna.Framework.Rectangle(-1, -1, 2, 2);
        byte[] plane = Deflate(new byte[] { 0, 0x64, 1, 0, 7 });
        Send(new PacketBuilder(0xD8, true).U8(3).U8(0).U32(foundation).U32(42).U32(0).U8(1)
            .U32((5u << 16) | ((uint)plane.Length << 8)).Bytes(plane).Build());
        foreach (bool position in new[] { false, true })
        {
            Send(new PacketBuilder(0x6C, false).U8(position ? 1 : 0).U32(0x1234).U8(0).Zero(12).Build());
            Callback(ReplayCallbackId.TargetResponse, sequence, Player, position ? (byte)1 : (byte)0,
                0x1234, 100, 120, 0, new byte[4]);
        }
        Send(new PacketBuilder(0x6C, false).U8(0).U32(0x1234).U8(0).Zero(12).Build());
        Callback(ReplayCallbackId.TargetResponse, sequence, Player, 2, 0x1234, data: new byte[4]);
        const string layout = "{ page 0 }{ button 1 2 3 4 1 0 7 }";
        Send(new PacketBuilder(0xB0, true).U32(Player).U32(99).U32(10).U32(20).U16(layout.Length).Ascii(layout, layout.Length).U16(0).Build());
        Callback(ReplayCallbackId.GumpResponse, sequence, 99, flags: 7, a: Player, data: new byte[4]);
        byte[] raw = Encoding.UTF8.GetBytes(layout), compressed = Deflate(raw);
        Send(new PacketBuilder(0xDD, true).U32(Player).U32(99).U32(10).U32(20)
            .U32((uint)compressed.Length + 4).U32((uint)raw.Length).Bytes(compressed).U32(0).Build());
        Callback(ReplayCallbackId.GumpResponse, sequence, 99, flags: 7, a: Player, data: new byte[4]);
        Send(new PacketBuilder(0xBF, true).U16(1).Zero(24).Build());
        Send(new PacketBuilder(0xBF, true).U16(2).U32(42).Build());
        Send(new PacketBuilder(0xBF, true).U16(8).U8(0).Build());
        foreach (byte version in new byte[] { 0, 2, 5 })
            Send(new PacketBuilder(0xBF, true).U16(0x19).U8(version).U32(Player).U8(0).U8(0).Build());
        Send(new PacketBuilder(0xBF, true).U16(0x1B).U16(0).U32(Bag).U16(0xEFA).U16(0).Zero(8).Build());
        Send(new PacketBuilder(0xBF, true).U16(0x1D).U32(foundation).U32(43).Build());
        Send(new PacketBuilder(0xBF, true).U16(0x21).Build());
        Send(new PacketBuilder(0x4E, false).U32(Player).U8(12).Build());
        Send(new byte[] { 0x4F, 15 });
        Send(new PacketBuilder(0x54, false).U8(1).U16(1).U16(100).U16(100).U16(120).U16(0).Build());
        Send(new byte[] { 0x5B, 12, 34, 56 });
        Send(new byte[] { 0x65, 0, 10, 20 });
        Send(new PacketBuilder(0x6D, false).U16(1).Build());
        Send(new PacketBuilder(0x6E, false).U32(Player).U16(0).U16(5).U16(1).U8(0).U8(0).U8(1).Build());
        Send(new PacketBuilder(0xE2, false).U32(Player).U16(0).U16(0).U8(0).Build());
        foreach (byte id in new byte[] { 0x70, 0xC0, 0xC7 })
        {
            var effect = new PacketBuilder(id, false).U8(0).U32(Player).U32(2).U16(1).U16(100).U16(120).I8(0)
                .U16(101).U16(120).I8(0).U8(1).U8(1).U16(0).U8(0).U8(0);
            if (id != 0x70) effect.U32(2).U32(0);
            if (id == 0xC7) effect.Zero(13);
            Send(effect.Build());
        }
        Send(new byte[] { 0x72, 1, 0, 0x32, 0 });
        Send(new PacketBuilder(0xAF, false).U32(2).U32(0x40000400).U32(1).Build());
        Send(new byte[] { 0xBC, 1, 0 });
        Send(new byte[] { 0xC8, 18 });
        Send(new byte[] { 0xB9, 0, 0, 0, 1 });
        Send(new PacketBuilder(0xBD, true).Build());
        Send(new PacketBuilder(0x1D, false).U32(Child).Build());
        Assert.Equal(ids, seen.OrderBy(i => i).ToArray());
        Assert.Equal(Enum.GetValues<ReplayCallbackId>().Where(i => i != ReplayCallbackId.None).OrderBy(i => i), callbacks.OrderBy(i => i));
        Console.WriteLine($"Corpus: {seen.Count} packet ids, {callbacks.Count} callbacks, {_host.PacketCount} dispatches, {_host.CallbackCount} callbacks executed");
        _host.End();
        _host.Dispose();
        _world.ReleasePools();
    }
}
#endif
