using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.IO;
using ClassicUO.Resources;
using ClassicUO.UnitTests.Network;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The first load of a pack that is not whole (an update that did not finish): the player gets the file's name and what
    // to do. The pack is the least one that loads, of empty tables.
    [Collection(nameof(SpanBuffersCollection))] // the loaders write process-wide tables
    public sealed class PackLoadTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "cuo-packload-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> _boxes = new();
        private List<string> _professions;
        private readonly int _maps = MapLoader.MAPS_COUNT;
        private readonly LandTiles[] _land;
        private readonly StaticTiles[] _statics;

        public PackLoadTests()
        {
            Directory.CreateDirectory(_root);
            var tiles = new UOFileManager(ClientVersion.CV_7090, _root, null).TileData;
            _land = tiles.LandData;
            _statics = tiles.StaticData;
            WritePack();
        }

        public void Dispose()
        {
            MapLoader.MAPS_COUNT = _maps;
            var tiles = new UOFileManager(ClientVersion.CV_7090, _root, null).TileData;
            tiles.LandData = _land;
            tiles.StaticData = _statics;

            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private string At(string file) => Path.Combine(_root, file);

        private void WritePack()
        {
            foreach (string dir in new[] { "art", "tex", "anim", "gumps", "text" })
            {
                Directory.CreateDirectory(At(dir));
            }

            ManifestFileIo.Write(At("manifest.json"), new Manifest
            {
                SourceClientVersion = "7.0.103.0",
                Facets = { new FacetInfo { Index = 0, Width = 64, Height = 64, BlocksX = 8, BlocksY = 8 } }
            });
            TileDataFile.Write(At(TableConst.TileDataFile), new LandTileInfo[PackConst.LandTileCount], new StaticTileInfo[PackConst.StaticTileCount], default);
            HueRawFile.Write(At(TableConst.HueRawFile), new HueEntry[8]);
            RadarColFile.Write(At(TableConst.RadarColFile), new ushort[8]);
            MultiFile.Write(At(TableConst.MultisFile), new MultiEntry[2], new MultiComponent[2]);
            LightFile.Write(At(TableConst.LightsFile), new LightEntry[2], new byte[4]);
            LightClassFile.Write(At(LightClassFile.FileName), new byte[4]);
            TileArtFile.Write(At(TableConst.TileArtFile), new TileArtAppearance[2]);
            EquipConvFile.Write(At(TableConst.EquipConvFile), new EquipConvEntry[1]);
            SpriteTable.Write(At("art/sprites.bin"), new SpriteEntry[4]);
            SpriteTable.Write(At("tex/texmaps.bin"), new SpriteEntry[4]);
            AnimTableFile.Write(At("anim/anim.bin"), new AnimBodyEntry[1], new AnimDirEntry[1], new AnimFrameEntry[1]);
            AnimPaletteFile.Write(At("anim/palettes.bin"), new uint[1], new ushort[AnimPaletteFile.Entries]);
            AnimDataFile.Write(At("anim/animdata.bin"), new AnimDataEntry[1]);
            StringListFile.Write(At(MiscConst.SkillsFile), MiscConst.MagicSkills, new[] { (0u, "Alchemy") }, false);
            StringListFile.Write(At(MiscConst.StringDictFile), MiscConst.MagicStringDict, new[] { (0u, "text") }, false);
            SpeechFile.Write(At(TextConst.SpeechFile), new (ushort, byte[])[] { (1, "*bank*"u8.ToArray()) });
            new RecordStoreWriter(4).Write(At(StoreConst.GumpsFile), StoreConst.MagicGumps, 0);
            new RecordStoreWriter(1).Write(At(TextConst.AsciiFontsFile), TextConst.MagicFontsAscii, 0);
            new RecordStoreWriter(TextConst.UnicodeSlots).Write(At(TextConst.UnicodeFontsFile), TextConst.MagicFontsUnicode, 0);

            var strings = new RecordStoreWriter(1);
            byte[] payload = ClilocTable.Build(new List<(int, byte[])> { (1000, "packed"u8.ToArray()) });
            var (m0, m1) = ClilocTable.PackLanguage("enu");
            strings.Slots[0] = new StoreSlot { Record = (uint)strings.Add(payload, (uint)payload.Length, StoreConst.CodecRaw, m0, m1, ClilocStore.KindLanguage) + 1 };
            strings.Write(At(TextConst.ClilocFile), TextConst.MagicCliloc, 0);
        }

        // as UltimaOnline.LoadUOFiles does
        private void Load() => PackLoad.Run(_root, () =>
        {
            using var pack = PackAssets.Open(_root, ManifestFileIo.ReadSnapshot(At("manifest.json")));
            var files = new UOFileManager(ClientVersion.CV_7090, _root, new UOFilesOverrideMap(), pack, false);

            try
            {
                files.Load("enu");
                _professions = files.Professions.Professions.Keys.Select(p => p.TrueName).ToList();
            }
            finally
            {
                files.Dispose();
            }
        }, _boxes.Add);

        private void Refused(string file)
        {
            FluentActions.Invoking(Load).Should().Throw<Exception>("the client does not go on");

            _boxes.Should().ContainSingle().Which.Should().Contain(file).And.EndWith(ResGeneral.PackSignatureRepair);
            _boxes.Clear();
        }

        [Fact]
        public void A_Whole_Pack_Loads_Without_A_Box()
        {
            Load();

            _boxes.Should().BeEmpty();
        }

        [Theory]
        [InlineData("gumps/gumps.bin")]
        [InlineData("text/fonts.bin")]
        [InlineData("text/cliloc.bin")]
        [InlineData("anim/palettes.bin")]
        [InlineData("skills.bin")]
        public void A_Missing_File_Is_Named(string file)
        {
            File.Delete(At(file));

            Refused(file);
        }

        [Fact]
        public void A_Missing_Folder_Is_Named()
        {
            Directory.Delete(At("gumps"), true);

            Refused("gumps/gumps.bin");
        }

        [Theory]
        [InlineData("gumps/gumps.bin")]
        [InlineData("text/fonts.bin")]
        [InlineData("text/unifont.bin")]
        [InlineData("tiledata.bin")]
        [InlineData("hues_raw.bin")]
        [InlineData("radarcol.bin")]
        [InlineData("multis.bin")]
        [InlineData("lights.bin")]
        [InlineData("lightclass.bin")]
        [InlineData("tileart.bin")]
        [InlineData("equipconv.bin")]
        [InlineData("art/sprites.bin")]
        [InlineData("tex/texmaps.bin")]
        [InlineData("anim/anim.bin")]
        [InlineData("anim/palettes.bin")]
        [InlineData("anim/animdata.bin")]
        [InlineData("skills.bin")]
        [InlineData("text/stringdict.bin")]
        public void A_Cut_Off_File_Is_Named(string file)
        {
            byte[] whole = File.ReadAllBytes(At(file));

            foreach (int length in new[] { 0, 6, 13, whole.Length / 2, whole.Length - 1 })
            {
                File.WriteAllBytes(At(file), whole[..length]);

                Refused(file);
            }
        }

        [Fact]
        public void A_File_That_Another_Program_Holds_Is_Named()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // elsewhere a lock does not stop a reader
            }

            using var held = new FileStream(At("gumps/gumps.bin"), FileMode.Open, FileAccess.Read, FileShare.None);

            Refused("gumps/gumps.bin");
        }

        [Fact]
        public void An_Art_Page_That_Another_Program_Holds_Is_Named()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // elsewhere a lock does not stop a reader
            }

            File.WriteAllBytes(At("art/page_0000.bin"), new byte[64]);
            using var held = new FileStream(At("art/page_0000.bin"), FileMode.Open, FileAccess.Read, FileShare.None);

            Refused("art/page_0000.bin");
        }

        [Fact]
        public void A_Pack_Of_A_Retired_Codec_Is_To_Be_Converted_Again()
        {
            byte[] page = new byte[64];
            MemoryMarshal.Write(page, new FileHeader { Kind = FileKind.RetiredChunkedBrotli });
            File.WriteAllBytes(At("art/page_0000.bin"), page);

            FluentActions.Invoking(Load).Should().Throw<InvalidDataException>();

            _boxes.Should().ContainSingle().Which.Should().Contain("Convert the client again").And.NotContain(ResGeneral.PackSignatureRepair);
        }

        private const string Warrior = "begin\nname Warrior\ntruename warrior\ndesc 1\ntoplevel true\ngump 5\ntype profession\nstat str 45\nend\n";

        // a cut at every place of the last entry: the entries before it stay, and no half of one is offered
        [Fact]
        public void Professions_That_Are_Cut_Off_Lose_The_Last_Entry_Only()
        {
            Directory.CreateDirectory(At("loose"));
            string mage = Warrior.Replace("arrior", "izard").TrimEnd('\n');

            for (int length = 0; length <= mage.Length; length++)
            {
                File.WriteAllText(At("loose/prof.txt"), Warrior + mage[..length]);

                Load();

                _professions.Should().Equal(length == mage.Length ? ["warrior", "wizard", "advanced"] : ["warrior", "advanced"], "cut at {0}", length);
            }

            _boxes.Should().BeEmpty();
        }

        [Fact]
        public void A_Profession_With_A_Keyword_Without_Its_Value_Is_Skipped()
        {
            Directory.CreateDirectory(At("loose"));
            File.WriteAllText(At("loose/prof.txt"), Warrior.Replace("name Warrior", "name").Replace("truename warrior", "truename broken") + Warrior);

            Load();

            _professions.Should().Equal("warrior", "advanced");
            _boxes.Should().BeEmpty();
        }

        [Fact]
        public void A_Pack_Of_A_Newer_Format_Is_Not_Called_Damaged()
        {
            File.WriteAllText(At("manifest.json"), File.ReadAllText(At("manifest.json")).Replace("\"version\": 1", "\"version\": 99"));

            FluentActions.Invoking(Load).Should().Throw<InvalidDataException>();

            _boxes.Should().ContainSingle().Which.Should().Contain("newer").And.NotContain(ResGeneral.PackSignatureRepair);
        }

        [Fact]
        public void A_Programming_Error_Goes_On_As_A_Crash()
        {
            foreach (var error in new Exception[] { new NullReferenceException(), new ArgumentException("x"), new InvalidOperationException("x") })
            {
                FluentActions.Invoking(() => PackLoad.Run(_root, () => throw error, _boxes.Add)).Should().Throw<Exception>().Which.Should().BeSameAs(error);
            }

            _boxes.Should().BeEmpty();
        }

        [Fact]
        public void The_Client_Loads_Its_Files_Through_It()
        {
            string client = File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client", "Client.cs"));

            int run = client.IndexOf("PackLoad.Run(packPath", StringComparison.Ordinal);
            run.Should().BePositive();
            client.IndexOf("PackAssets.Open(packPath, packSnapshot)", StringComparison.Ordinal).Should().BeGreaterThan(run);
            client.IndexOf("FileManager.Load(", StringComparison.Ordinal).Should().BeGreaterThan(run);
        }
    }
}
