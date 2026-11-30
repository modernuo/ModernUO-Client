// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
#nullable enable
using System;
using System.IO;
using System.Globalization;
using Uo.Buffers;
using ClassicUO.Replay;
using Uo.Replay;
namespace Uo.Net.Cli;
internal sealed class ReplayHeadlessTapAdapter : IDisposable
{
    private readonly ReplayRecordingSink _sink;
    private readonly ReplayNormalizedPacketSource _source;
    private bool _entered;
    private ReplayPhase _phase;

    internal ReplayHeadlessTapAdapter(Stream output, ReplayHeader header, bool encrypted = false)
    {
        if (encrypted || header.Provenance != ReplayProvenance.Normalized || header.CaptureMode != ReplayCaptureMode.Headless)
            throw new InvalidDataException("UNSUPPORTED_INPUT: headless recording requires an unencrypted normalized source");
        var lengths = Lengths(header);
        _sink = new ReplayRecordingSink(output, ReplayNormalizedPacketSource.Metadata(header), id => lengths[id]);
        try { _source = new ReplayNormalizedPacketSource(_sink); }
        catch { _sink.Dispose(); throw; }
    }

    internal static PacketLengths Lengths(ReplayHeader header)
    {
        var v = header.WireVersion;
        if (header.ProtocolDialect != "uo-classic" || header.DecodingPolicy != "decoded-full-packets-v1" ||
            v.Major > 255 || v.Minor > 255 || v.Build > 255 || v.Revision > 255)
            throw new InvalidDataException("UNSUPPORTED_INPUT: headless dialect/decoding/version");
        return new PacketLengths(PacketLengths.Pack(v.Major, v.Minor, v.Build, v.Revision));
    }

    // ClassicClient invokes its inbound tap before dispatch, including packets its world sink does not handle.
    internal void Observe(bool outgoing, ReadOnlySpan<byte> packet, bool handled)
    {
        if (!_entered && (outgoing || packet.IsEmpty || packet[0] != 0x1B)) return;
        if (!outgoing) { _source.Packet(packet); _entered = true; _phase = ReplayPhase.Packet; }
        else _sink.Outgoing(packet, TimeUs, _source.Count, _phase);
    }

    private ulong TimeUs => checked(_sink.Header.InitialTimeUs + (_source.Count - 1) * 16000);
    internal void Action(in ReplayAction action, ReadOnlySpan<byte> data = default)
    {
        _sink.Action(action, TimeUs, _source.Count, data); _phase = ReplayPhase.LocalInput;
    }
    internal void Drain() => _sink.Drain();
    internal void Complete() => _source.Complete();
    public void Dispose() { _source.Dispose(); _sink.Dispose(); }
}
internal static class ReplayRecordCommand
{
    internal static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("replay-record" or "replay-import")) return 2;
        string? metadata = null, input = null, output = null;
        int connection = -1;
        for (int i = 1; i < args.Length; i++)
        {
            if (i + 1 == args.Length) return 2;
            switch (args[i])
            {
                case "--metadata": metadata = args[++i]; break;
                case "--input": input = args[++i]; break;
                case "--output": output = args[++i]; break;
                case "--connection":
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out connection)) return 2;
                    break;
                default: return 2;
            }
        }
        if (metadata == null || input == null || output == null || args[0] == "replay-import" && connection < 0) return 2;
        try
        {
            // A finalized metadata template uses T1's own bounded codec, with no parallel JSON schema or credentials.
            using var template = File.OpenRead(metadata);
            using var reader = ReplayReader.Open(template, new());
            var header = reader.Header with
            {
                Provenance = ReplayProvenance.Normalized,
                CaptureMode = args[0] == "replay-import" ? ReplayCaptureMode.Imported : ReplayCaptureMode.Headless,
                ProtocolDialect = reader.Header.ProtocolDialect,
                UpdatePolicy = "normalized-16000us-v1", DrawPolicy = "none",
                InputPolicy = "normalized-decoded-prefix-v1"
            };
            var lengths = ReplayHeadlessTapAdapter.Lengths(header);
            using var source = File.OpenRead(input);
            if (source.Length > 268435456) throw new InvalidDataException("INVALID_INPUT: source bound");
            using var target = new FileStream(output, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            Console.Error.WriteLine("NORMALIZED: fixed 16000us packet/update schedule; no historical source-frame identity. Template observations are not copied.");
            if (args[0] == "replay-import")
                ReplayTransportImporter.Import(source, target, header, id => lengths[id], new ReplayClientTransportDecoder(), connection);
            else
            {
                using var adapter = new ReplayHeadlessTapAdapter(target, header);
                using var binary = new BinaryReader(source);
                byte[] packet = BufferPool.Rent<byte>(65536);
                try
                {
                    bool first = true;
                    while (source.Position != source.Length)
                    {
                        int length = binary.ReadInt32();
                        if (length is < 1 or > 65535) throw new InvalidDataException("INVALID_INPUT: decoded packet bound");
                        source.ReadExactly(packet.AsSpan(0, length));
                        if (first && packet[0] != 0x1B) throw new InvalidDataException("INVALID_INPUT: missing clean entry prefix");
                        first = false; adapter.Observe(false, packet.AsSpan(0, length), false); adapter.Drain();
                    }
                    adapter.Complete();
                }
                finally { packet.AsSpan().Clear(); BufferPool.Return(packet); }
            }
            return 0;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or OverflowException)
        {
            Console.Error.WriteLine("Replay recording refused: " + e.Message); return 1;
        }
    }
}
#endif
