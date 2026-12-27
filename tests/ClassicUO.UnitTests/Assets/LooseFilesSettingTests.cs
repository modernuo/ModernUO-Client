using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.IO;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets
{
    // loose_files (settings.json): off, the client reads nothing from files_override, the UO folder or beside the client;
    // the pack's own loose/ folder still is read.
    public sealed class LooseFilesSettingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-loosefiles-" + Guid.NewGuid().ToString("N"));
        private readonly string _uo, _pack;

        public LooseFilesSettingTests()
        {
            _uo = Path.Combine(_dir, "uo");
            _pack = Path.Combine(_dir, "pack");
            Directory.CreateDirectory(_uo);
            Directory.CreateDirectory(_pack);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        // every text or def file the client takes through GetLooseFilePath
        private static readonly string[] Tables =
        {
            "Prof.txt", "citytext.enu", "stitchin.def", "Anim1.def", "Anim2.def", "walls.txt", "floors.txt", "doors.txt",
            "misc.txt", "stairs.txt", "teleprts.txt", "roof.txt", "suppinfo.txt"
        };

        private static string Put(string folder, string name, byte[] bytes = null)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, bytes ?? Encoding.UTF8.GetBytes("x"));

            return path;
        }

        private UOFileManager Manager(bool looseFiles, UOFilesOverrideMap overrides = null) =>
            new(ClientVersion.CV_7090, _uo, overrides ?? new UOFilesOverrideMap(), PackAssets.OpenForTests(_pack), looseFiles);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Text_Tables_Of_The_Uo_Folder_Are_Read_Only_With_Loose_Files(bool looseFiles)
        {
            // a pack converted before loose/ existed: the tables come from the folder
            foreach (string name in Tables) Put(_uo, name);
            var files = Manager(looseFiles);

            foreach (string name in Tables)
            {
                string path = files.GetLooseFilePath(name);
                File.Exists(path).Should().Be(looseFiles, name);
                File.Exists(files.GetUOFilePath(name)).Should().Be(looseFiles, name);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_Packs_Own_Loose_Folder_Is_Read_Either_Way(bool looseFiles)
        {
            foreach (string name in Tables)
            {
                Put(_uo, name);
                Put(_pack, MiscConst.LoosePath(name));
            }

            var files = Manager(looseFiles);

            foreach (string name in Tables)
            {
                files.GetLooseFilePath(name).Should().Be(files.Pack.PathOf(MiscConst.LoosePath(name)));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Files_Override_Is_Used_Only_With_Loose_Files(bool looseFiles)
        {
            Put(_pack, MiscConst.LoosePath("walls.txt"));
            string target = Put(_dir, "my-walls.txt");
            var overrides = new UOFilesOverrideMap { ["walls.txt"] = target };
            var files = Manager(looseFiles, overrides);

            files.GetLooseFilePath("walls.txt").Should().Be(looseFiles ? target : files.Pack.PathOf(MiscConst.LoosePath("walls.txt")));
            (files.GetUOFilePath("walls.txt") == target).Should().Be(looseFiles);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Clilocs_Txt_Is_Read_Only_With_Loose_Files(bool looseFiles)
        {
            Put(_uo, ClilocOverrides.FileName, Encoding.UTF8.GetBytes("3100001\tBreed\n"));
            byte[] payload = ClilocTable.Build(new List<(int, byte[])> { (1000, Encoding.UTF8.GetBytes("packed")) });
            var writer = new RecordStoreWriter(1);
            var (m0, m1) = ClilocTable.PackLanguage("enu");
            var stored = RecordStoreWriter.Encode(payload, StoreConst.CodecRaw);
            writer.Slots[0] = new StoreSlot { Record = (uint)writer.Add(stored, (uint)payload.Length, StoreConst.CodecRaw, m0, m1, ClilocStore.KindLanguage) + 1 };
            writer.Write(Path.Combine(_dir, "cliloc.bin"), TextConst.MagicCliloc, 0);
            var clilocs = Manager(looseFiles).Clilocs;
            clilocs.PackFile = Path.Combine(_dir, "cliloc.bin");

            clilocs.Load("enu");

            clilocs.TryGetString(1000, out string packed).Should().BeTrue();
            packed.Should().Be("packed");
            clilocs.TryGetString(3100001, out _).Should().Be(looseFiles);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Loose_Sounds_Are_Listed_Only_With_Loose_Files(bool looseFiles)
        {
            Put(_uo, Path.Combine("Sounds", "7.wav"), Wave());
            var sounds = Manager(looseFiles).Sounds;

            sounds.LoadOurs();

            sounds.TryGetSoundSource(7, out _, out _).Should().Be(looseFiles);
        }

        // 22,050 Hz mono 16-bit, the one form the client plays
        private static byte[] Wave()
        {
            var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8); w.Write(40); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(4); w.Write(0);

            return ms.ToArray();
        }

        // what the world map reads from Data/Client beside the client, and from its MapIcons folder
        private string PutMapFiles()
        {
            string client = Path.Combine(_dir, "client");
            string data = Path.Combine(client, "Data", "Client");

            foreach (string name in new[] { "a.map", "b.csv", "c.xml", "d.zones.json", "userMarkers.usr", "walls.txt" }) Put(data, name);
            foreach (string name in new[] { "e.cur", "f.ico", "g.png", "h.jpg" }) Put(data, Path.Combine("MapIcons", name));
            Put(data, Path.Combine("MapsCache", "map0.png"));

            return client;
        }

        private static string[] Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void World_Map_Files_Are_Read_Only_With_Loose_Files(bool looseFiles)
        {
            string client = PutMapFiles();

            Names(WorldMapFiles.Markers(client, looseFiles)).Should().Equal(looseFiles ? new[] { "a.map", "b.csv", "c.xml" } : Array.Empty<string>());
            Names(WorldMapFiles.Zones(client, looseFiles)).Should().Equal(looseFiles ? new[] { "d.zones.json" } : Array.Empty<string>());
            Names(WorldMapFiles.CursorIcons(client, looseFiles)).Should().Equal(looseFiles ? new[] { "e.cur", "f.ico" } : Array.Empty<string>());
            Names(WorldMapFiles.ImageIcons(client, looseFiles)).Should().Equal(looseFiles ? new[] { "g.png", "h.jpg" } : Array.Empty<string>());
        }

        [Fact]
        public void The_World_Map_Takes_Its_Files_Through_The_Switch()
        {
            // no listing of its own; MapsCache is the client's own cache, userMarkers.usr the player's markers
            string gumps = Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client", "Game", "UI", "Gumps");

            foreach (string file in Directory.GetFiles(gumps, "WorldMapGump*.cs"))
            {
                File.ReadAllLines(file)
                    .Where(line => line.Contains("Directory.GetFiles") || line.Contains("Directory.EnumerateFiles"))
                    .Where(line => !line.Contains("_mapsCachePath"))
                    .Should().BeEmpty(Path.GetFileName(file));
            }
        }

        [Fact]
        public void The_Line_Counts_The_World_Map_Files()
        {
            var files = Manager(false);
            files.ClientFolder = PutMapFiles();

            files.IgnoredLooseFiles().Should().Contain("8 world map file(s) in Data/Client");
        }

        [Fact]
        public void The_Line_Counts_Each_Valid_Sound_Id_Once()
        {
            foreach (string name in new[] { "7.wav", "007.wav", "8.wav", "65535.wav", "-1.wav", "x.wav" })
            {
                Put(_uo, Path.Combine("Sounds", name));
            }

            Manager(false).IgnoredLooseFiles().Should().Contain("2 sound(s)");
        }

        [Fact]
        public void One_Line_Names_What_Was_Ignored()
        {
            string overrideFile = Put(_dir, "overrides.txt");
            Put(_uo, ClilocOverrides.FileName);
            Put(_uo, Path.Combine("Sounds", "7.wav"));
            Put(_uo, Path.Combine("Sounds", "8.wav"));
            Put(_uo, "walls.txt");

            string line = Manager(false, new UOFilesOverrideMap(overrideFile)).IgnoredLooseFiles();

            line.Should().StartWith("loose_files is off").And.Contain("files_override").And.Contain("overrides.txt")
                .And.Contain(ClilocOverrides.FileName).And.Contain("2 sound(s)").And.Contain("walls.txt")
                .And.NotContain("floors.txt").And.NotContain("\n");
        }

        [Fact]
        public void A_Table_The_Pack_Holds_Is_Not_Named_As_Ignored()
        {
            // the folder's copy was not read with loose files either
            Put(_uo, "walls.txt");
            Put(_pack, MiscConst.LoosePath("walls.txt"));

            Manager(false).IgnoredLooseFiles().Should().StartWith("loose_files is off").And.NotContain("walls.txt");
        }

        [Fact]
        public void With_Loose_Files_There_Is_No_Line()
        {
            Put(_uo, ClilocOverrides.FileName);

            Manager(true).IgnoredLooseFiles().Should().BeNull();
        }

        [Fact]
        public void A_Settings_File_Without_The_Key_Keeps_Loose_Files()
        {
            string path = Put(_dir, "settings.json", Encoding.UTF8.GetBytes("{ \"username\": \"a\" }"));

            ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings).LooseFiles.Should().BeTrue();
        }

        [Fact]
        public void The_Setting_Survives_Saving()
        {
            string path = Path.Combine(_dir, "settings.json");
            ConfigurationResolver.Save(new Settings { LooseFiles = false }, path, SettingsJsonContext.RealDefault.Settings);

            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                document.RootElement.GetProperty("loose_files").GetBoolean().Should().BeFalse();
            }

            ConfigurationResolver.Load(path, SettingsJsonContext.RealDefault.Settings).LooseFiles.Should().BeFalse();
        }
    }
}
