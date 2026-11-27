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
    internal static ReplayHash Hash(ReplayHeader header, string recordingSha256, string featureArm, ReplayVariantPolicy policy)
    {
        var canonical = header with
        {
            Settings = header.Settings.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray(),
            Profile = header.Profile.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray()
        };
        using var stream = new MemoryStream();
        stream.Write("CUOIDENTITY1"u8);
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(recordingSha256));
        WriteField(stream, JsonSerializer.SerializeToUtf8Bytes(canonical, ReplayIdentityJsonContext.Default.ReplayHeader));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(featureArm));
        WriteField(stream, ReplayAdmission.StrictUtf8.GetBytes(policy.ReferenceKey));
        return ReplayHash.Read(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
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
