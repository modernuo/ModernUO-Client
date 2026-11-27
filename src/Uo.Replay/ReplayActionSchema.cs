using System.Text;

namespace Uo.Replay;

/// <summary>V1 action slots are a closed wire union. The field table is frozen in the T1 schema report.
/// All slot and extension rules live here, including header-typed settings and callback-specific payloads.</summary>
internal static class ReplayActionSchema
{
    internal static void Validate(in ReplayAction a, ReadOnlySpan<byte> data, ReplayHeader header)
    {
        bool valid;
        switch (a.Kind)
        {
            case ReplayActionKind.PredictMove:
                valid = a.Subject != 0 && a.Flags <= 1 && a.A is >= 0 and <= 7 && a.B is >= 0 and <= 255 &&
                    a.C is >= 0 and <= uint.MaxValue && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.ResetMoveSequence:
                valid = a.Subject != 0 && a.Flags == 0 && a.A is >= 0 and <= 255 && a.B == 0 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.Turn:
                valid = a.Subject != 0 && a.Flags == 0 && a.A is >= 0 and <= 7 && a.B == 0 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.Camera:
                valid = a.Flags == 0 && IsInt32(a.A) && IsInt32(a.B) && IsInt32(a.C) && a.D >= 0 && data.IsEmpty; break;
            case ReplayActionKind.Zoom:
                valid = a.Subject == 0 && a.Flags == 0 && PositiveFloat(a.A) && a.B >= 0 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.Window:
                valid = a.Flags == 0 && PositiveFloat(a.Subject) && Dimension(a.A) && Dimension(a.B) && Dimension(a.C) && Dimension(a.D) && data.Length == 16;
                if (valid) valid = ReplayFormat.U32(data) <= a.C && ReplayFormat.U32(data, 4) <= a.D &&
                    ReplayFormat.U32(data, 8) > 0 && ReplayFormat.U32(data, 12) > 0 &&
                    (ulong)ReplayFormat.U32(data) + ReplayFormat.U32(data, 8) <= (ulong)a.C &&
                    (ulong)ReplayFormat.U32(data, 4) + ReplayFormat.U32(data, 12) <= (ulong)a.D;
                break;
            case ReplayActionKind.Renderer:
                valid = a.Subject == 0 && a.Flags == 0 && a.A is 0 or 1 && a.B == 0 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.Tier:
                valid = a.Subject == 0 && a.Flags == 0 && a.A is >= 0 and <= 2 && a.B == 0 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.Target:
                valid = Target(a, data); break;
            case ReplayActionKind.Selection:
                valid = a.Flags == 0 && a.A is >= 0 and <= uint.MaxValue && a.B is >= 0 and <= 2 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.LocalEffect:
                valid = a.Flags <= 3 && a.A is >= 0 and <= ushort.MaxValue && a.B >= 0 && a.C is >= 0 and <= byte.MaxValue &&
                    a.D is >= 0 and <= ushort.MaxValue && data.Length == 24; break;
            case ReplayActionKind.Profile:
            case ReplayActionKind.Setting:
                valid = a.Flags == 0 && a.B == 0 && a.C == 0 && a.D == 0 && Setting(a, data, header); break;
            case ReplayActionKind.Feature:
                valid = a.Subject == 0 && a.Flags == 0 && a.B is 0 or 1 && a.C == 0 && a.D == 0 && data.IsEmpty; break;
            case ReplayActionKind.AutomaticCallback:
                valid = a.Callback switch
                {
                    ReplayCallbackId.LoginDoubleClick or ReplayCallbackId.AutoOpen => a.Subject != 0 && a.Flags == 0 && a.A == 0 && a.B == 0 && a.C == 0 && a.D == 0 && data.IsEmpty,
                    ReplayCallbackId.TargetResponse => Target(a, data),
                    ReplayCallbackId.GumpResponse => a.A is >= 0 and <= uint.MaxValue && a.B == 0 && a.C == 0 && a.D == 0 && Gump(data),
                    _ => false
                }; break;
            default: valid = false; break;
        }
        ReplayFormat.Require(valid, "client action slot/extension schema");
    }
    private static bool Setting(in ReplayAction a, ReadOnlySpan<byte> data, ReplayHeader header)
    {
        var inventory = a.Kind == ReplayActionKind.Setting ? header.Settings : header.Profile;
        if (a.Subject >= inventory.Length) return false;
        var setting = inventory[a.Subject];
        switch (setting.Type)
        {
            case ReplayValueType.Text:
                if (a.A != 0 || data.IsEmpty) return false;
                ValidateUtf8(data);
                return true;
            case ReplayValueType.Sha256:
                return a.A == 0 && data.Length == 32;
            case ReplayValueType.Boolean:
                return data.IsEmpty && a.A is 0 or 1;
            case ReplayValueType.FloatBits:
                return data.IsEmpty && a.A is >= 0 and <= uint.MaxValue;
            case ReplayValueType.Int64:
            case ReplayValueType.UInt64:
                return data.IsEmpty;
            default:
                return false;
        }
    }
    private static void ValidateUtf8(ReadOnlySpan<byte> bytes)
    {
        ReplayFormat.Require(bytes.Length <= 4096, "action text limit");
        try
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                var status = Rune.DecodeFromUtf8(bytes[offset..], out var rune, out int consumed);
                ReplayFormat.Require(status == System.Buffers.OperationStatus.Done && !Rune.IsControl(rune), "action UTF-8"); offset += consumed;
            }
        }
        catch (ArgumentException ex) { throw new InvalidDataException("INVALID_INPUT: action text", ex); }
    }
    private static bool Target(in ReplayAction a, ReadOnlySpan<byte> data) => a.Flags <= 2 && a.A is >= 0 and <= uint.MaxValue &&
        IsInt32(a.B) && IsInt32(a.C) && IsInt32(a.D) && data.Length == 4 && ReplayFormat.U32(data) <= ushort.MaxValue;
    private static bool IsInt32(long value) => value is >= int.MinValue and <= int.MaxValue;
    private static bool Dimension(long value) => value is > 0 and <= 65536;
    private static bool PositiveFloat(long value) => value is >= 0 and <= uint.MaxValue &&
        float.IsFinite(BitConverter.UInt32BitsToSingle((uint)value)) && BitConverter.UInt32BitsToSingle((uint)value) > 0;
    private static bool Gump(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return false;
        int switches = ReplayFormat.U16(data), offset = 2 + switches * 4;
        if (switches > 4096 || offset > data.Length - 2) return false;
        int textEntries = ReplayFormat.U16(data, offset); offset += 2;
        if (textEntries > 4096) return false;
        for (int i = 0; i < textEntries; i++)
        {
            if (offset > data.Length - 4) return false;
            int size = ReplayFormat.U16(data, offset + 2); offset += 4;
            if (size > 4096 || size > data.Length - offset) return false;
            var text = data.Slice(offset, size);
            while (!text.IsEmpty)
            {
                if (Rune.DecodeFromUtf8(text, out var rune, out int used) != System.Buffers.OperationStatus.Done || Rune.IsControl(rune)) return false;
                text = text[used..];
            }
            offset += size;
        }
        return offset == data.Length;
    }
}
