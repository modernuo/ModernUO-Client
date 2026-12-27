using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets
{
    public sealed class PackSignatureTests : IDisposable
    {
        private static readonly byte[] Manifest = Encoding.UTF8.GetBytes("{\"version\":1,\"files\":[]}");
        private static readonly byte[] Hash = SHA256.HashData(Manifest);

        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsa _other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public void Dispose()
        {
            _key.Dispose();
            _other.Dispose();
        }

        private static string Print(ECDsa key) => PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo());

        private static PackSignatureResult Verify(byte[] file, params string[] trusted) => PackSignature.Verify(Hash, file, trusted);

        private static JsonObject Parse(byte[] file) => JsonNode.Parse(file)!.AsObject();

        private static JsonArray Signatures(JsonObject file) => file["signatures"]!.AsArray();

        private static byte[] Bytes(JsonNode file) => Encoding.UTF8.GetBytes(file.ToJsonString());

        private static JsonObject Entry(string algorithm, string key, byte[] publicKey, byte[] signature) => new()
        {
            ["algorithm"] = algorithm,
            ["key"] = key,
            ["publicKey"] = Convert.ToBase64String(publicKey),
            ["signature"] = Convert.ToBase64String(signature),
        };

        private static byte[] File(params JsonObject[] entries) =>
            Bytes(new JsonObject { ["version"] = 1, ["signatures"] = new JsonArray(entries.Select(e => (JsonNode)e.DeepClone()).ToArray()) });

        private JsonObject Signed(ECDsa key) => Signatures(Parse(PackSignature.Sign(Hash, [key])))[0]!.AsObject();

        [Fact]
        public void The_Fingerprint_Is_The_Sha256_Of_The_Public_Key()
        {
            byte[] spki = _key.ExportSubjectPublicKeyInfo();
            PackSignature.Fingerprint(spki).Should().Be("p256:" + Convert.ToHexStringLower(SHA256.HashData(spki)));
        }

        [Fact]
        public void A_Signed_Manifest_Verifies()
        {
            byte[] file = PackSignature.Sign(Hash, [_key]);

            Verify(file, Print(_key)).Should().Be(new PackSignatureResult(PackSignatureState.Valid, Print(_key)));
            Verify(file, Print(_key).ToUpperInvariant()).State.Should().Be(PackSignatureState.Valid, "a fingerprint typed in capitals is the same key");
            var entry = Signatures(Parse(file)).Should().ContainSingle().Subject!;
            ((string)entry["algorithm"]).Should().Be("ecdsa-p256-sha256");
            ((string)entry["key"]).Should().Be(Print(_key));
            Convert.FromBase64String((string)entry["publicKey"]).Should().Equal(_key.ExportSubjectPublicKeyInfo());
            Convert.FromBase64String((string)entry["signature"]).Should().HaveCount(64);
            ((int)Parse(file)["version"]).Should().Be(1);
        }

        [Fact]
        public void The_Signed_Message_Is_The_Prefix_And_The_Manifest_Hash()
        {
            byte[] signature = Convert.FromBase64String((string)Signed(_key)["signature"]);
            byte[] message = [.. "UOPACK-MANIFEST-1\n"u8, .. Hash];

            _key.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation).Should().BeTrue();
        }

        [Fact]
        public void One_Changed_Manifest_Byte_Is_Refused()
        {
            byte[] file = PackSignature.Sign(Hash, [_key]);
            byte[] changed = (byte[])Manifest.Clone();
            changed[3] ^= 1;

            PackSignature.Verify(SHA256.HashData(changed), file, [Print(_key)])
                         .Should().Be(new PackSignatureResult(PackSignatureState.Invalid, Print(_key)));
        }

        [Fact]
        public void One_Changed_Signature_Byte_Is_Refused()
        {
            var entry = Signed(_key);
            byte[] signature = Convert.FromBase64String((string)entry["signature"]);
            signature[10] ^= 1;
            entry["signature"] = Convert.ToBase64String(signature);

            Verify(File(entry), Print(_key)).State.Should().Be(PackSignatureState.Invalid);
            entry["signature"] = Convert.ToBase64String(signature.AsSpan(0, 63));
            Verify(File(entry), Print(_key)).State.Should().Be(PackSignatureState.Malformed, "a signature has 64 bytes");
        }

        [Fact]
        public void A_Right_Signature_By_A_Key_Not_In_The_List_Is_Unknown()
        {
            byte[] file = PackSignature.Sign(Hash, [_key]);

            Verify(file, Print(_other)).Should().Be(new PackSignatureResult(PackSignatureState.UnknownKey, Print(_key)));
            Verify(file).State.Should().Be(PackSignatureState.UnknownKey);
        }

        [Fact]
        public void A_Key_That_Does_Not_Fit_The_Claimed_Fingerprint_Is_Refused()
        {
            // The other key's good signature under the trusted key's name.
            var forged = Signed(_other);
            forged["key"] = Print(_key);
            Verify(File(forged), Print(_key)).State.Should().Be(PackSignatureState.Invalid);
            Verify(File(forged), Print(_other)).State.Should().Be(PackSignatureState.Invalid, "the entry contradicts itself");

            var renamed = Signed(_key);
            renamed["key"] = Print(_other);
            Verify(File(renamed), Print(_key)).State.Should().Be(PackSignatureState.Invalid);
        }

        [Fact]
        public void A_P384_Key_Is_Refused()
        {
            using var large = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            byte[] spki = large.ExportSubjectPublicKeyInfo();
            byte[] signature = large.SignData([.. "UOPACK-MANIFEST-1\n"u8, .. Hash], HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            var entry = Entry("ecdsa-p256-sha256", PackSignature.Fingerprint(spki), spki, signature);

            Verify(File(entry), PackSignature.Fingerprint(spki)).State.Should().Be(PackSignatureState.Malformed);
            Verify(File(entry), Print(_key)).State.Should().Be(PackSignatureState.Malformed);
            Action sign = () => PackSignature.Sign(Hash, [large]);
            sign.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void An_Unknown_Algorithm_Is_Skipped()
        {
            var unknown = new JsonObject { ["algorithm"] = "ml-dsa-99", ["key"] = "x:1", ["extra"] = 5 };

            Verify(File(unknown, Signed(_key)), Print(_key)).State.Should().Be(PackSignatureState.Valid);
            Verify(File(unknown), Print(_key)).Should().Be(new PackSignatureResult(PackSignatureState.Unsigned, null));
            Verify(File(), Print(_key)).State.Should().Be(PackSignatureState.Unsigned);
        }

        [Fact]
        public void One_Trusted_Signature_Of_Two_Is_Enough()
        {
            byte[] file = PackSignature.Sign(Hash, [_key, _other]);

            Signatures(Parse(file)).Should().HaveCount(2);
            Verify(file, Print(_key)).Should().Be(new PackSignatureResult(PackSignatureState.Valid, Print(_key)));
            Verify(file, Print(_other)).Should().Be(new PackSignatureResult(PackSignatureState.Valid, Print(_other)));

            var broken = Signed(_key);
            broken["signature"] = Convert.ToBase64String(new byte[64]);
            Verify(File(broken, Signed(_other)), Print(_key), Print(_other)).Should().Be(new PackSignatureResult(PackSignatureState.Valid, Print(_other)));
            Verify(File(broken, Signed(_other)), Print(_key)).Should().Be(new PackSignatureResult(PackSignatureState.Invalid, Print(_key)));
        }

        [Fact]
        public void Signing_Takes_One_To_Four_P256_Keys()
        {
            Action none = () => PackSignature.Sign(Hash, []);
            Action five = () => PackSignature.Sign(Hash, [_key, _key, _key, _key, _key]);
            Action shortHash = () => PackSignature.Sign(new byte[31], [_key]);

            none.Should().Throw<ArgumentException>();
            five.Should().Throw<ArgumentException>();
            shortHash.Should().Throw<ArgumentException>();
            byte[] four = PackSignature.Sign(Hash, [_key, _key, _key, _other]);
            four.Length.Should().BeLessThanOrEqualTo(8192);
            Verify(four, Print(_other)).State.Should().Be(PackSignatureState.Valid);
        }

        public static IEnumerable<object[]> BadFiles()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] good = PackSignature.Sign(Hash, [key]);
            var entry = Signatures(Parse(good))[0]!.AsObject();
            byte[] padded = new byte[9 * 1024];
            padded.AsSpan().Fill((byte)' ');
            good.CopyTo(padded, 0);

            var noKey = (JsonObject)entry.DeepClone();
            noKey.Remove("publicKey");
            var badBase64 = (JsonObject)entry.DeepClone();
            badBase64["signature"] = "!!!";

            yield return ["empty", Array.Empty<byte>()];
            yield return ["cut off", good[..(good.Length / 2)]];
            yield return ["9 kB", padded];
            yield return ["five signatures", File(entry, entry, entry, entry, entry)];
            yield return ["null", "null"u8.ToArray()];
            yield return ["an array", "[]"u8.ToArray()];
            yield return ["no signatures field", "{\"version\":1}"u8.ToArray()];
            yield return ["another version", "{\"version\":2,\"signatures\":[]}"u8.ToArray()];
            yield return ["a null entry", "{\"version\":1,\"signatures\":[null]}"u8.ToArray()];
            yield return ["a number for a string", "{\"version\":1,\"signatures\":[{\"algorithm\":1}]}"u8.ToArray()];
            yield return ["invalid UTF-8", new byte[] { (byte)'{', (byte)'"', 0xFF, 0xFE, (byte)'"', (byte)':', (byte)'1', (byte)'}' }];
            yield return ["a missing public key", File(noKey)];
            yield return ["bad base64", File(badBase64)];
        }

        [Theory]
        [MemberData(nameof(BadFiles))]
        public void A_Bad_File_Is_Malformed(string what, byte[] file)
        {
            Verify(file, Print(_key)).Should().Be(new PackSignatureResult(PackSignatureState.Malformed, null), what);
        }

        [Fact]
        public void Random_And_Damaged_Bytes_Never_Throw()
        {
            var random = new Random(12);
            for (int i = 0; i < 500; i++)
            {
                var noise = new byte[random.Next(0, 600)];
                random.NextBytes(noise);
                Verify(noise, Print(_key)).State.Should().Be(PackSignatureState.Malformed);
            }

            byte[] good = PackSignature.Sign(Hash, [_key]);
            for (int i = 0; i < good.Length; i++)
            {
                byte[] damaged = (byte[])good.Clone();
                damaged[i] ^= 0x15;
                Action verify = () => Verify(damaged, Print(_key));
                verify.Should().NotThrow($"byte {i} was changed");
            }
        }

        [Fact]
        public void A_Public_Key_That_Is_No_Point_Is_Refused()
        {
            byte[] spki = _key.ExportSubjectPublicKeyInfo();
            spki[^1] ^= 1;
            var entry = Entry("ecdsa-p256-sha256", PackSignature.Fingerprint(spki), spki, new byte[64]);

            Verify(File(entry), PackSignature.Fingerprint(spki)).State.Should().Be(PackSignatureState.Invalid);
        }

        public static IEnumerable<object[]> DamagedEntries() =>
        [
            ["{\"algorithm\":\"ecdsa-p256-sha256\",\"key\":\"p256:00\",\"signature\":\"AAAA\"}"],
            ["{\"algorithm\":\"ecdsa-p256-sha256\",\"key\":\"p256:00\",\"publicKey\":\"AAAA\",\"signature\":\"!!!\"}"],
            ["{\"algorithm\":\"ecdsa-p256-sha256\",\"key\":5,\"publicKey\":\"AAAA\",\"signature\":\"AAAA\"}"],
            ["{\"algorithm\":7}"],
            ["null"],
            ["3"],
        ];

        private static byte[] Raw(params string[] entries) =>
            Encoding.UTF8.GetBytes("{\"version\":1,\"signatures\":[" + string.Join(",", entries) + "]}");

        [Theory]
        [MemberData(nameof(DamagedEntries))]
        public void A_Damaged_Entry_Counts_The_Same_In_Any_Order(string damaged)
        {
            string good = Signed(_key).ToJsonString();
            var other = Signed(_other);
            var bad = Signed(_key);
            bad["signature"] = Convert.ToBase64String(new byte[64]);

            foreach (var (first, second, state) in new[]
                     {
                         (good, damaged, PackSignatureState.Valid),
                         (bad.ToJsonString(), damaged, PackSignatureState.Invalid),
                         (other.ToJsonString(), damaged, PackSignatureState.Malformed),
                     })
            {
                Verify(Raw(first, second), Print(_key)).State.Should().Be(state);
                Verify(Raw(second, first), Print(_key)).State.Should().Be(state);
            }
        }

        [Fact]
        public void The_Named_Key_Does_Not_Depend_On_The_Order()
        {
            string[] trusted = [Print(_key), Print(_other)];
            var a = Signed(_key);
            var b = Signed(_other);

            Verify(File(a, b), trusted).Should().Be(Verify(File(b, a), trusted));
            a["signature"] = Convert.ToBase64String(new byte[64]);
            b["signature"] = Convert.ToBase64String(new byte[64]);
            Verify(File(a, b), trusted).Should().Be(Verify(File(b, a), trusted));
        }

        [Theory]
        [InlineData("publicKey", 90)]
        [InlineData("signature", 63)]
        [InlineData("signature", 65)]
        public void A_Key_Or_Signature_Of_A_Wrong_Length_Is_Damaged_Trusted_Or_Not(string field, int length)
        {
            var entry = Signed(_key);
            byte[] bytes = Convert.FromBase64String((string)entry[field]!);
            Array.Resize(ref bytes, length);
            entry[field] = Convert.ToBase64String(bytes);
            if (field == "publicKey") entry["key"] = PackSignature.Fingerprint(bytes);

            Verify(File(entry), (string)entry["key"]!).State.Should().Be(PackSignatureState.Malformed);
            Verify(File(entry), Print(_other)).State.Should().Be(PackSignatureState.Malformed);
        }

        [Fact]
        public void A_Contradicting_Entry_With_No_Trusted_Key_Is_Damaged()
        {
            var entry = Signed(_other);
            entry["key"] = Print(_key);
            using var third = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            Verify(File(entry), Print(third)).State.Should().Be(PackSignatureState.Malformed);
        }

        [Fact]
        public void Fields_Of_An_Unknown_Algorithm_Are_Not_Read()
        {
            string unknown = "{\"algorithm\":\"later\",\"key\":{\"id\":1},\"publicKey\":5,\"signature\":[1]}";

            Verify(Raw(unknown, Signed(_key).ToJsonString()), Print(_key)).State.Should().Be(PackSignatureState.Valid);
            Verify(Raw(unknown), Print(_key)).State.Should().Be(PackSignatureState.Unsigned);
        }

        [Fact]
        public void A_Property_Given_Twice_Makes_The_File_Malformed()
        {
            string good = Signed(_key).ToJsonString();
            foreach (string json in new[]
                     {
                         "{\"version\":1,\"signatures\":[],\"signatures\":[" + good + "]}",
                         "{\"version\":2,\"version\":1,\"signatures\":[" + good + "]}",
                         "{\"version\":1,\"signatures\":[{\"algorithm\":\"later\"," + good[1..] + "]}",
                     })
                Verify(Encoding.UTF8.GetBytes(json), Print(_key)).State.Should().Be(PackSignatureState.Malformed, json);
        }

        [Fact]
        public void The_Largest_File_Is_8192_Bytes()
        {
            byte[] good = PackSignature.Sign(Hash, [_key]);
            var file = new byte[8192];
            file.AsSpan().Fill((byte)' ');
            good.CopyTo(file, 0);

            Verify(file, Print(_key)).State.Should().Be(PackSignatureState.Valid);
            Verify([.. file, (byte)' '], Print(_key)).State.Should().Be(PackSignatureState.Malformed);
        }

        // Made once with a throwaway key that was not kept: a signature from one system must verify on every other.
        private const string VectorPublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEVA90kzEwEa1gj51Es37OOsRCLZa0S/R/jpW5PuCAbF4otq4e63j+WbRgrOstpLJtFPavVFUUda6vJfuY23mw+A==";
        private const string VectorHash = "8eaf926b46ebb2a2f8a30acb9fd497bd268914976dbde74e90203af426862b01";
        private const string VectorSignature = "78cuiSdStvQmFij8IvKN5khTCqMffY2BKcQwQjC4uqVxKAvJvTypKA1MRehdzmaBMx1ohcXZsySy1yr0OPDyJQ==";

        [Fact]
        public void The_Stored_Vector_Verifies()
        {
            byte[] spki = Convert.FromBase64String(VectorPublicKey);
            string fingerprint = PackSignature.Fingerprint(spki);
            var entry = Entry("ecdsa-p256-sha256", fingerprint, spki, Convert.FromBase64String(VectorSignature));

            PackSignature.Verify(Convert.FromHexString(VectorHash), File(entry), [fingerprint])
                         .Should().Be(new PackSignatureResult(PackSignatureState.Valid, fingerprint));
        }
    }
}
