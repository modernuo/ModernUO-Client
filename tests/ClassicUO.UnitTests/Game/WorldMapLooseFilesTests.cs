// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>The user's own markers with loose_files off: no icon of MapIcons is there.</summary>
    [Collection(nameof(SpanBuffersCollection))]
    public sealed class WorldMapLooseFilesTests : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const string Icon = "exit";

        private sealed class EmptyScene : Scene;

        private readonly GameSeam _seam = new(mapBlocks: 16);
        private readonly World _world = new();
        private readonly string _markers = Path.Combine(WorldMapFiles.DataFolder(CUOEnviroment.ExecutablePath), WorldMapGump.USER_MARKERS_FILE + ".usr");
        private readonly byte[] _before;

        public WorldMapLooseFilesTests()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_markers));
            _before = File.Exists(_markers) ? File.ReadAllBytes(_markers) : null;
            _world.MapIndex = 0;
            typeof(GameController).GetProperty("Gfx", Any).SetValue(_seam.Game, new RecordingGfxDevice());
            _seam.Game.SetSceneForTests(new EmptyScene());
            WorldMapGump._markerIcons.Clear();
            WorldMapGump._markerFiles.Clear();
        }

        public void Dispose()
        {
            WorldMapGump._markerIcons.Clear();
            WorldMapGump._markerFiles.Clear();
            if (_before == null) File.Delete(_markers);
            else File.WriteAllBytes(_markers, _before);
            _seam.Dispose();
        }

        private void LooseFiles(bool on)
        {
            typeof(UOFileManager).GetField("<LooseFiles>k__BackingField", Any).SetValue(_seam.Game.UO.FileManager, on);
            WorldMapGump._markerIcons.Clear();
            if (on) WorldMapGump._markerIcons[Icon] = GameSeam.TextureWithoutDevice();
        }

        private void Read()
        {
            WorldMapGump._markerFiles.Clear();
            WorldMapGump._markerFiles.Add(new WorldMapGump.WMapMarkerFile
            {
                Name = WorldMapGump.USER_MARKERS_FILE, FullPath = _markers, IsEditable = true, Markers = WorldMapGump.LoadUserMarkers()
            });
        }

        // what a click on the button of the first marker opens, with another name
        private static void Rename(MarkersManagerGump manager, string name)
        {
            var area = (ScrollArea)typeof(MarkersManagerGump).GetField("_scrollArea", Any).GetValue(manager);
            area.Children.First(c => c.GetType().Name == "MakerManagerControl").OnButtonClick(0);
            UserMarkersGump edit = UIManager.GetGump<UserMarkersGump>();
            ((StbTextBox)typeof(UserMarkersGump).GetField("_markerName", Any).GetValue(edit)).Text = name;
            edit.OnButtonClick(1);
        }

        [Fact]
        public void AMarkerThatIsRenamedWithoutLooseFiles_KeepsItsIcon()
        {
            File.WriteAllText(_markers, $"10,20,0,Old,{Icon},red,4\n30,40,0,Other,{Icon},blue,4\n50,60,0,Plain,,blue,4\n");
            LooseFiles(false);
            Read();
            var manager = new MarkersManagerGump(_world);
            Rename(manager, "New");
            manager.Dispose();
            Assert.Equal(new[] { $"10,20,0,New,{Icon},red,4", $"30,40,0,Other,{Icon},blue,4", "50,60,0,Plain,,blue,4" }, File.ReadAllLines(_markers));

            LooseFiles(true);
            Read();
            WorldMapGump.WMapMarker marker = WorldMapGump._markerFiles[0].Markers[0];
            Assert.Equal(("New", Icon), (marker.Name, marker.MarkerIconName));
            Assert.Same(WorldMapGump._markerIcons[Icon], marker.MarkerIcon);
        }

        // "exit" is only what the list of icons starts with
        [Fact]
        public void ANewMarkerWithoutLooseFiles_HasNoIcon()
        {
            File.WriteAllText(_markers, "");
            LooseFiles(false);
            Read();
            new UserMarkersGump(_world, 10, 20, WorldMapGump._markerFiles[0].Markers).OnButtonClick(0);
            Assert.Equal("", Assert.Single(File.ReadAllLines(_markers).Where(line => line.Length != 0)).Split(',')[4]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheIconFolder_IsMadeOnlyWithLooseFiles(bool looseFiles)
        {
            string folder = WorldMapFiles.IconFolder(CUOEnviroment.ExecutablePath), aside = folder + "." + Guid.NewGuid().ToString("N");
            bool there = Directory.Exists(folder);
            if (there) Directory.Move(folder, aside);

            try
            {
                LooseFiles(looseFiles);
                typeof(WorldMapGump).GetMethod("LoadMarkerIcons", Any).Invoke(null, null);
                Assert.Equal(looseFiles, Directory.Exists(folder));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder);
                if (there) Directory.Move(aside, folder);
            }
        }
    }
}
