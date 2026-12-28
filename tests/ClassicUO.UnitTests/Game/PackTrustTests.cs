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
using ClassicUO.Utility.Logging;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // pack_signature / pack_keys / pack_report (settings.json): the decision at start and the one manifest read behind it.
    // The log is one per process: the test that reads it runs with the other tests that start it.
    [Collection("CachePool")]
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
                string expected = string.Format(ResGeneral.ResourceManager.GetString(text), "settings.json");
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

            PackTrust.Decide(PackSignatureMode.Require, result, keys).Refusal.Should().Contain(string.Format(ResGeneral.PackSignaturePlayAnyway, "settings.json"));
            PackTrust.Decide(PackSignatureMode.Warn, result, keys).Line.Should().NotContain(string.Format(ResGeneral.PackSignaturePlayAnyway, "settings.json"));
        }

        [Fact]
        public void The_Texts_Name_The_Settings_File_In_Use()
        {
            var result = new PackSignatureResult(PackSignatureState.Unsigned, null);

            string said = PackTrust.Decide(PackSignatureMode.Require, result, Array.Empty<string>(), "shard.json").Refusal;

            said.Should().Contain("shard.json").And.NotContain("settings.json").And.NotContain("{0}");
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

            PackTrust.CheckAtStart(settings, _dir, snapshot.Sha256).Refusal.Should().StartWith(string.Format(ResGeneral.PackSignatureNoKeys, "settings.json"));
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

        private Settings For(string mode, string directory) =>
            new() { PackDirectory = directory, PackSignatureSetting = mode, PackKeys = Array.Empty<string>() };

        [Fact]
        public void The_Manifest_Read_At_Start_Is_The_One_Used_Later()
        {
            var written = WritePack();
            AssetSource.TryReadManifest(_dir, out var start, out _).Should().BeTrue();
            start.Sha256.Should().Equal(written.Sha256);
            AssetSource.KeepForLoad(_dir, start);
            File.WriteAllText(ManifestPath, "changed after the start");

            AssetSource.TryTakeForLoad(For("off", _dir), out var path, out var load, out var error).Should().BeTrue(error);

            path.Should().Be(_dir);
            load.Should().BeSameAs(start);

            // once: a later load reads the file again
            AssetSource.TryTakeForLoad(For("off", _dir), out _, out _, out _).Should().BeFalse();
        }

        [Fact]
        public void The_Pack_That_Was_Checked_Is_The_One_Loaded()
        {
            var snapshot = WritePack();
            AssetSource.KeepForLoad(_dir, snapshot);

            // what the settings would resolve to now is not asked again
            AssetSource.TryTakeForLoad(For("require", Path.Combine(_dir, "other")), out var path, out var load, out var error)
                .Should().BeTrue(error);

            path.Should().Be(_dir);
            load.Should().BeSameAs(snapshot);
        }

        [Fact]
        public void A_Pack_That_Was_Not_Checked_Goes_Through_The_Check()
        {
            var snapshot = WritePack();
            AssetSource.KeepForLoad(_dir, snapshot);
            AssetSource.TryTakeForLoad(For("require", _dir), out _, out _, out _).Should().BeTrue();

            AssetSource.TryTakeForLoad(For("require", _dir), out _, out var load, out var error).Should().BeFalse();

            load.Should().BeNull();
            error.Should().StartWith(string.Format(ResGeneral.PackSignatureNoKeys, "settings.json"));
        }

        [Fact]
        public void The_Warning_Is_Logged_And_Kept()
        {
            var snapshot = WritePack();
            TextWriter console = Console.Out;
            using var output = new StringWriter();
            string line;

            try
            {
                Log.Stop();
                Console.SetOut(TextWriter.Synchronized(output));
                Log.Start(LogTypes.All);
                line = PackTrust.CheckAtStart(For("warn", _dir), _dir, snapshot.Sha256).Line;
                Log.Flush(5000).Should().BeTrue();
            }
            finally
            {
                Log.Stop();
                Console.SetOut(console);
            }

            line.Should().NotBeNullOrEmpty();
            output.ToString().Should().Contain(line);
            PackNotices.StartLine.Should().Be(line);
        }

        [Fact]
        public void A_Start_Without_A_Warning_Keeps_None()
        {
            var snapshot = WritePack();
            PackNotices.StartLine = "left over";

            PackTrust.CheckAtStart(For("off", _dir), _dir, snapshot.Sha256);

            PackNotices.StartLine.Should().BeNull();
        }

        [Fact]
        public void The_Art_Layout_Key_Is_That_Of_The_Checked_Manifest()
        {
            var snapshot = WritePack();
            CompleteThePack();

            using var pack = PackAssets.Open(_dir, snapshot);
            File.WriteAllText(ManifestPath, "replaced after the check");
            using var cache = new ArtLayoutCache(pack, Path.Combine(_dir, "layouts"));
            cache.Open();

            string key = Convert.ToHexStringLower(snapshot.Sha256.AsSpan(0, 16));
            pack.ManifestKey.Should().Be(key);
            Path.GetFileName(cache.Folder).Should().StartWith(key);
        }

        private void CompleteThePack()
        {
            foreach (var file in new[] { TableConst.TileDataFile, "hues_raw.bin", "radarcol.bin", "multis.bin", "lights.bin", "tileart.bin",
                                         "equipconv.bin", "art/sprites.bin", "tex/texmaps.bin", "anim/anim.bin", "anim/palettes.bin",
                                         "anim/animdata.bin", MiscConst.SkillsFile })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_dir, file)));
                File.WriteAllBytes(Path.Combine(_dir, file), Array.Empty<byte>());
            }
        }

        [Fact]
        public void The_Pack_Opens_From_The_Manifest_Already_Read()
        {
            var snapshot = WritePack();

            CompleteThePack();

            File.WriteAllText(ManifestPath, "not read again");

            using var pack = PackAssets.Open(_dir, snapshot);

            pack.Manifest.Should().BeSameAs(snapshot.Manifest);
        }
    }
}
