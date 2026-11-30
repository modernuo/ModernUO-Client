// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Security.Cryptography;
using ClassicUO.Game;
using ClassicUO.IO;

namespace ClassicUO.Replay;

// Identify retained looks before backend resolution, without atlas textures, residency or pool identities.
internal static class ReplayMobileLook
{
    internal static ReplayHash Capture(ReadOnlySpan<DynamicSprite> sprites, ReadOnlySpan<byte> kinds,
        ReadOnlySpan<float> adds, int baseX, int baseY)
    {
        Span<byte> hash = stackalloc byte[32];
        Span<byte> scratch = stackalloc byte[256];
        var bytes = new SpanWriter(scratch);
        bytes.WriteLE(8); bytes.Write("CUOLOOK1"u8); bytes.WriteLE(sprites.Length);
        SHA256.HashData(bytes.Span, hash);
        for (int i = 0; i < sprites.Length; i++)
        {
            ref readonly var s = ref sprites[i];
            bytes = new SpanWriter(scratch); bytes.WriteLE(32); bytes.Write(hash);
            bytes.Write((byte)s.Kind); bytes.Write((byte)s.Flags); bytes.Write(s.Rank);
            bytes.Write(s.Group); bytes.Write(s.Dir); bytes.Write(s.Frame); bytes.WriteLE(s.Body); bytes.WriteLE(s.Id);
            bytes.WriteLE(s.X - baseX); bytes.WriteLE(s.Y - baseY);
            bytes.WriteLE(s.SrcX); bytes.WriteLE(s.SrcW); bytes.WriteLE(s.SrcY); bytes.WriteLE(s.SrcH);
            WriteFloat(ref bytes, s.Hue.X); WriteFloat(ref bytes, s.Hue.Y); WriteFloat(ref bytes, s.Hue.Z);
            bytes.Write(kinds[i]); WriteFloat(ref bytes, adds[i]); bytes.WriteLE(s.ObjX);
            WriteFloat(ref bytes, s.SitMod.X); WriteFloat(ref bytes, s.SitMod.Y); WriteFloat(ref bytes, s.SitMod.Z);
            SHA256.HashData(bytes.Span, hash);
        }
        return ReplayHash.Read(hash);
    }

    private static void WriteFloat(ref SpanWriter bytes, float value) => bytes.WriteLE(BitConverter.SingleToUInt32Bits(value));

    internal static void Write(ReplayCanonicalBuffer bytes, MobileFrameCache cache, bool parity = false)
    {
        bytes.Value(cache?.HoldSince ?? 0); bytes.Value(cache?.HoldCapped ?? false);
        bytes.Value(cache?.FirstSightSince ?? 0); bytes.Value(cache?.FirstSightCapped ?? false);
        bytes.Value(cache?.EverComplete ?? false); bytes.Value(cache?.EmitIncomplete ?? 0);
        var look = cache?.ReplayPresentedLook ?? default;
        WriteHash(bytes, look);
        // Validity changes whether a later missing look holds or takes the first-sight path.
        var emit = (Identity: cache?.ReplayEmitLook ?? default, Valid: cache?.EmitValid ?? false, Populated: cache?.Count > 0,
            Facts: cache?.EmitPoseHasFacts ?? false, Authored: cache?.EmitPoseAuthored ?? false);
        var legacy = (Identity: cache?.ReplayLegacyLook ?? default, Valid: cache?.LegacyValid ?? false, Populated: cache?.LegacyCount > 0,
            Facts: cache?.LegacyPoseHasFacts ?? false, Authored: cache?.LegacyPoseAuthored ?? false);
        ReplayAdmission.Require((!emit.Valid || emit.Identity != default) && (!legacy.Valid || legacy.Identity != default),
            "UNSUPPORTED_INPUT: retained mobile look has no recorded presentation identity");
        if (!parity)
        {
            // Exact renderer actions are source-owned; even equal looks have different future availability.
            bytes.Value((byte)3); WriteRetention(bytes, emit); WriteRetention(bytes, legacy);
            return;
        }
        // A sole/equal retained look is backend-neutral. Different looks or eligibility retain their
        // backend mapping so swapping them cannot hide a future hold change.
        if (emit.Identity == default) emit = legacy;
        if (legacy.Identity == default || legacy == emit)
        {
            bytes.Value(emit.Identity == default ? (byte)0 : (byte)1);
            if (emit.Identity != default) WriteRetention(bytes, emit);
        }
        else
        {
            bytes.Value((byte)2);
            WriteRetention(bytes, emit); WriteRetention(bytes, legacy);
        }
    }

    private static void WriteHash(ReplayCanonicalBuffer bytes, ReplayHash hash)
    { bytes.Value(hash.A); bytes.Value(hash.B); bytes.Value(hash.C); bytes.Value(hash.D); }

    private static void WriteRetention(ReplayCanonicalBuffer bytes, (ReplayHash Identity, bool Valid, bool Populated, bool Facts, bool Authored) look)
    { WriteHash(bytes, look.Identity); bytes.Value(look.Valid); bytes.Value(look.Populated); bytes.Value(look.Facts); bytes.Value(look.Authored); }
}
#endif
