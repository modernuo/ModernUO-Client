// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uo.Replay;

namespace ClassicUO.Replay;

internal static class ReplayIdentityEnvelope
{
    // Setup only. Settings inventories are maps; all other pinned header arrays preserve their declared order.
    internal static ReplayHash Hash(ReplayHeader header, SnapshotSelector selector, ReplayVariantPolicy policy)
    {
        var canonical = header with
        {
            Settings = header.Settings.Where(s => !RenderingOnly(s)).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray(),
            Profile = header.Profile.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray()
        };
        using var stream = new MemoryStream();
        stream.Write("CUOIDENTITY2"u8);
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(selector.RecordingSha256));
        WriteField(stream, JsonSerializer.SerializeToUtf8Bytes(canonical, ReplayIdentityJsonContext.Default.ReplayHeader));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(FormattableString.Invariant(
            $"{selector.Epoch}:{selector.FrameId}:{selector.LastSequence}:{(byte)selector.Tier}:{(byte)selector.FreezePolicy}")));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(selector.CameraVariant));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(policy.InputKey));
        return ReplayHash.Read(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }

    // These controls change drawing of an unchanged world/traversal. CommonFeatures is conservative:
    // every other setting overlay changes input; action rewrites carry their own ChangesInput declaration.
    internal static bool RenderingOnly(ReplaySetting s) => s.Key is "world_renderer" or "world_renderer_resolved" or
        "world_renderer_override" or "gpu_shadow_source_parity" or "legacy_chunk_items";

    internal static string ReferenceKey(ReplayHash sharedInputHash, string featureArm, ReplayVariantPolicy policy)
    {
        using var stream = new MemoryStream();
        stream.Write("CUOARM1"u8);
        Span<byte> hash = stackalloc byte[32]; sharedInputHash.Write(hash); stream.Write(hash);
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(featureArm));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(policy.ReferenceKey));
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }

    private static void WriteField(Stream stream, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, value.Length);
        stream.Write(length);
        stream.Write(value);
    }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Serialization)]
[JsonSerializable(typeof(ReplayHeader))]
internal partial class ReplayIdentityJsonContext : JsonSerializerContext;
#endif
