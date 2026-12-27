using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Resources;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // pack_signature / pack_keys / pack_report (settings.json): the decision at start and the one manifest read behind it.
    public sealed class PackTrustTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-packtrust-" + Guid.NewGuid().ToString("N"));
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public PackTrustTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            _key.Dispose();

            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private string Print => PackSignature.Fingerprint(_key.ExportSubjectPublicKeyInfo());
        private string ManifestPath => Path.Combine(_dir, "manifest.json");
        private string SignaturePath => Path.Combine(_dir, PackSignature.FileName);

        private ManifestSnapshot WritePack()
        {
            ManifestFileIo.Write(ManifestPath, new Manifest { SourceClientVersion = "7.0.103.0" });

            return ManifestFileIo.ReadSnapshot(ManifestPath);
        }

        // ---- the decision: every mode, result and key list ----

        public enum Outcome { Silent, Line, Refused }

        public static IEnumerable<object[]> Table()
        {
            foreach (var state in Enum.GetValues<PackSignatureState>())
            {
                foreach (bool keys in new[] { false, true })
                {
                    // without keys nothing can be valid or invalid; the rows are still decided
                    yield return new object[] { "off", state, keys, Outcome.Silent, null };

                    string text = state switch
                    {
                        PackSignatureState.Unsigned => nameof(ResGeneral.PackSignatureMissing),
                        PackSignatureState.Malformed => nameof(ResGeneral.PackSignatureDamaged),
                        PackSignatureState.UnknownKey => keys ? nameof(ResGeneral.PackSignatureUnknownKey) : nameof(ResGeneral.PackSignatureNoKeys),
                        PackSignatureState.Invalid => nameof(ResGeneral.PackSignatureWrong),
                        _ => null
                    };

                    yield return new object[] { "warn", state, keys, text == null ? Outcome.Silent : Outcome.Line, text };

                    // require with an empty list refuses whatever the file says, and says that the list is empty
                    string refused = keys ? text : nameof(ResGeneral.PackSignatureNoKeys);
                    yield return new object[] { "require", state, keys, refused == null ? Outcome.Silent : Outcome.Refused, refused };
                }
            }
        }

        [Theory]
        [MemberData(nameof(Table))]
        public void The_Decision_Table(string mode, PackSignatureState state, bool keys, Outcome outcome, string text)
        {
            var parsed = PackTrust.ParseMode(mode, out bool unknown);
            unknown.Should().BeFalse();

            var decision = PackTrust.Decide(parsed, new PackSignatureResult(state, "p256:x"), keys ? new[] { "p256:y" } : Array.Empty<string>());

            decision.GoOn.Should().Be(outcome != Outcome.Refused);
            (decision.Line != null).Should().Be(outcome == Outcome.Line);
            (decision.Refusal != null).Should().Be(outcome == Outcome.Refused);

            if (text != null)
            {
                string expected = ResGeneral.ResourceManager.GetString(text);
                expected.Should().NotBeNullOrWhiteSpace();
                string said = decision.Line ?? decision.Refusal;
                said.Should().StartWith(expected);
                said.Length.Should().BeGreaterThan(expected.Length, "the text also says what to do");
                said.Should().NotContain("p256:", "no key is offered for copying into the settings");
            }
        }

        [Fact]
        public void Only_A_Refusal_Offers_To_Play_With_Warn()
        {
            var result = new PackSignatureResult(PackSignatureState.Unsigned, null);
            string[] keys = { "p256:y" };

            PackTrust.Decide(PackSignatureMode.Require, result, keys).Refusal.Should().Contain(ResGeneral.PackSignaturePlayAnyway);
            PackTrust.Decide(PackSignatureMode.Warn, result, keys).Line.Should().NotContain(ResGeneral.PackSignaturePlayAnyway);
        }

        [Theory]
        [InlineData(null, "Off", false)]
        [InlineData("", "Off", false)]
        [InlineData("off", "Off", false)]
        [InlineData(" Warn ", "Warn", false)]
        [InlineData("REQUIRE", "Require", false)]
        [InlineData("required", "Warn", true)]
        [InlineData("on", "Warn", true)]
        public void An_Unknown_Mode_Counts_As_Warn(string word, string mode, bool unknown)
        {
            PackTrust.ParseMode(word, out bool said).ToString().Should().Be(mode);
            said.Should().Be(unknown);
        }

        // ---- at start ----

        private static byte[] NoRead(string path) => throw new Xunit.Sdk.XunitException($"'{path}' was opened");

        [Fact]
        public void With_Off_The_Signature_File_Is_Not_Opened()
        {
            var snapshot = WritePack();
            var settings = new Settings();

            var decision = PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256, NoRead);

            decision.Should().Be(new PackTrustDecision(true, null, null));
        }

        [Fact]
        public void With_Warn_The_Signature_File_Is_Opened()
        {
            var snapshot = WritePack();
            var read = new List<string>();
            var settings = new Settings { PackSignatureSetting = "warn" };

            var decision = PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256, path => { read.Add(path); return null; });

            read.Should().Equal(SignaturePath);
            decision.GoOn.Should().BeTrue();
            decision.Line.Should().StartWith(ResGeneral.PackSignatureMissing);
        }

        [Fact]
        public void A_Signed_Pack_Passes_Require_And_A_Changed_Manifest_Does_Not()
        {
            var snapshot = WritePack();
            var settings = new Settings { PackSignatureSetting = "require", PackKeys = new[] { null, "  " + Print.ToUpperInvariant().Replace("P256:", "p256:") + " " } };

            PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256).Refusal.Should().StartWith(ResGeneral.PackSignatureMissing);

            File.WriteAllBytes(SignaturePath, PackSignature.Sign(snapshot.Sha256, [_key]));
            PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256).Should().Be(new PackTrustDecision(true, null, null));

            byte[] other = SHA256.HashData(new byte[] { 1 });
            PackTrust.CheckAtStart(settings, _dir, other).Refusal.Should().StartWith(ResGeneral.PackSignatureWrong);
        }

        [Fact]
        public void A_Signature_File_That_Cannot_Be_Read_Counts_As_Damaged()
        {
            var snapshot = WritePack();
            Directory.CreateDirectory(SignaturePath);
            var settings = new Settings { PackSignatureSetting = "require", PackKeys = new[] { Print } };

            PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256).Refusal.Should().StartWith(ResGeneral.PackSignatureDamaged);
        }

        [Fact]
        public void No_Key_List_Is_An_Empty_One()
        {
            var snapshot = WritePack();
            var settings = new Settings { PackSignatureSetting = "require", PackKeys = null };

            PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256).Refusal.Should().StartWith(ResGeneral.PackSignatureNoKeys);
        }

        // ---- settings.json ----

        [Fact]
        public void A_Settings_File_Without_The_Keys_Has_Everything_Off()
        {
            string path = Path.Combine(_dir, "settings.json");
            File.WriteAllText(path, "{ \"username\": \"a\" }");

            var settings = ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings);

            settings.PackSignatureSetting.Should().Be("off");
            settings.PackKeys.Should().BeEmpty();
            settings.PackReport.Should().BeFalse();
        }

        [Fact]
        public void The_Settings_Survive_Saving()
        {
            string path = Path.Combine(_dir, "settings.json");
            ConfigurationResolver.Save(new Settings { PackSignatureSetting = "require", PackKeys = new[] { "p256:a", "p256:b" }, PackReport = true },
                path, SettingsJsonContext.RealDefault.Settings);

            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                document.RootElement.GetProperty("pack_signature").GetString().Should().Be("require");
                document.RootElement.GetProperty("pack_keys").GetArrayLength().Should().Be(2);
                document.RootElement.GetProperty("pack_report").GetBoolean().Should().BeTrue();
            }

            var loaded = ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings);

            loaded.PackSignatureSetting.Should().Be("require");
            loaded.PackKeys.Should().Equal("p256:a", "p256:b");
            loaded.PackReport.Should().BeTrue();
        }

        // ---- one manifest read ----

        [Fact]
        public void The_Manifest_Read_At_Start_Is_The_One_Used_Later()
        {
            var written = WritePack();
            AssetSource.TryReadManifest(_dir, out var start, out _).Should().BeTrue();
            start.Sha256.Should().Equal(written.Sha256);
            AssetSource.KeepForLoad(_dir, start);
            File.WriteAllText(ManifestPath, "changed after the start");

            AssetSource.TryReadForLoad(_dir, out var load, out var error).Should().BeTrue(error);

            load.Should().BeSameAs(start);

            // once: a later load reads the file again
            AssetSource.TryReadForLoad(_dir, out _, out _).Should().BeFalse();
        }

        [Fact]
        public void A_Kept_Manifest_Is_Not_Used_For_Another_Pack()
        {
            var snapshot = WritePack();
            AssetSource.KeepForLoad(Path.Combine(_dir, "other"), snapshot);

            AssetSource.TryReadForLoad(_dir, out var load, out _).Should().BeTrue();

            load.Should().NotBeSameAs(snapshot);
        }

        [Fact]
        public void The_Pack_Opens_From_The_Manifest_Already_Read()
        {
            var snapshot = WritePack();

            foreach (var file in new[] { TableConst.TileDataFile, "hues_raw.bin", "radarcol.bin", "multis.bin", "lights.bin", "tileart.bin",
                                         "equipconv.bin", "art/sprites.bin", "tex/texmaps.bin", "anim/anim.bin", "anim/palettes.bin",
                                         "anim/animdata.bin", MiscConst.SkillsFile })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_dir, file)));
                File.WriteAllBytes(Path.Combine(_dir, file), Array.Empty<byte>());
            }

            File.WriteAllText(ManifestPath, "not read again");

            using var pack = PackAssets.Open(_dir, snapshot);

            pack.Manifest.Should().BeSameAs(snapshot.Manifest);
        }
    }
}
