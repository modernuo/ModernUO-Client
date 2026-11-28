// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uo.Replay;

namespace ClassicUO.Replay;

internal static class ReplayIdentityEnvelope
{
    // Source identity only. Configuration belongs to CUOARM; semantic effects are measured by the domains.
    internal static ReplayHash Hash(ReplayHeader header, SnapshotSelector selector, ReplayVariantPolicy policy)
    {
        var canonical = header with
        {
            Settings = Array.Empty<ReplaySetting>(),
            Profile = Array.Empty<ReplaySetting>()
        };
        using var stream = new MemoryStream();
        stream.Write("CUOIDENTITY3"u8);
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(selector.RecordingSha256));
        WriteField(stream, JsonSerializer.SerializeToUtf8Bytes(canonical, ReplayIdentityJsonContext.Default.ReplayHeader));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(FormattableString.Invariant(
            $"{selector.Epoch}:{selector.FrameId}:{selector.LastSequence}:{(byte)selector.Tier}:{(byte)selector.FreezePolicy}")));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(selector.CameraVariant));
        // The supplied source selector and effective playback variant are independently pinned.
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(FormattableString.Invariant(
            $"{(byte)policy.Tier}:{(byte)policy.FreezePolicy}")));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(policy.CameraVariant));
        WriteField(stream, JsonSerializer.SerializeToUtf8Bytes(policy.Geometry, ReplayIdentityJsonContext.Default.ReplayGeometry));
        return ReplayHash.Read(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }

    internal static string ReferenceKey(ReplayHash sharedInputHash, string featureArm, ReplayVariantPolicy policy, params byte[][] inventories)
    {
        using var stream = new MemoryStream();
        stream.Write("CUOARM1"u8);
        Span<byte> hash = stackalloc byte[32]; sharedInputHash.Write(hash); stream.Write(hash);
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(featureArm));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(policy.ReferenceKey));
        foreach (var inventory in inventories) WriteField(stream, inventory);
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
[JsonSerializable(typeof(ReplayGeometry))]
internal partial class ReplayIdentityJsonContext : JsonSerializerContext;
#endif
