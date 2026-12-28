// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Utility.Logging;
using ClassicUO.UnitTests.Network;
using ClassicUO.UnitTests.Network.Packets;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>The marker manager and the player's own marker file, which is in a temporary folder here.</summary>
    [Collection(nameof(SpanBuffersCollection))]
    public sealed class UserMarkerSaveTests : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const int Edit = 0, Remove = 1;
        private const string A = "10,20,0,A,,red,4", B = "30,40,0,B,,blue,4";

        private sealed class EmptyScene : Scene;

        private readonly GameSeam _seam = new(mapBlocks: 16);
        private readonly World _world = new();
        private readonly string _folder = Directory.CreateTempSubdirectory("cuo-markers-").FullName;
        private readonly string _oldPath = WorldMapGump.UserMarkersFilePath;
        private readonly string _file;

        public UserMarkerSaveTests()
        {
            _file = Path.Combine(_folder, WorldMapGump.USER_MARKERS_FILE + ".usr");
            WorldMapGump.UserMarkersFilePath = _file;
            _world.MapIndex = 0;
            _seam.Game.SetSceneForTests(new EmptyScene());
            File.WriteAllLines(_file, new[] { A, B });
            Read();
        }

        public void Dispose()
        {
            UIManager.GetGump<UserMarkersGump>()?.Dispose();
            WorldMapGump._markerFiles.Clear();
            WorldMapGump.UserMarkersFilePath = _oldPath;
            Directory.Delete(_folder, true);
            _seam.Dispose();
        }

        // the lists as LoadMarkers makes them: the player's file first, then one of another file
        private static void Read()
        {
            WorldMapGump._markerFiles.Clear();
            WorldMapGump._markerFiles.Add(new WorldMapGump.WMapMarkerFile
            {
                Name = WorldMapGump.USER_MARKERS_FILE, FullPath = WorldMapGump.UserMarkersFilePath, IsEditable = true,
                Markers = WorldMapGump.LoadUserMarkers() ?? [] // as LoadMarkers does
            });
            WorldMapGump._markerFiles.Add(new WorldMapGump.WMapMarkerFile
            {
                Name = "towns", FullPath = "towns.csv", Markers = [WorldMapGump.ParseCsvMarker("1,2,0,Town,,green,4")]
            });
        }

        private static void Click(MarkersManagerGump manager, int row, int button)
        {
            var area = (ScrollArea)typeof(MarkersManagerGump).GetField("_scrollArea", Any).GetValue(manager);
            area.Children.Where(c => c.GetType().Name == "MakerManagerControl").ElementAt(row).OnButtonClick(button);
        }

        private static void Confirm(UserMarkersGump edit, string name)
        {
            ((StbTextBox)typeof(UserMarkersGump).GetField("_markerName", Any).GetValue(edit)).Text = name;
            edit.OnButtonClick(1);
        }

        private void AddOnMap(UserMarkersGump window, string name)
        {
            ((StbTextBox)typeof(UserMarkersGump).GetField("_markerName", Any).GetValue(window)).Text = name;
            window.OnButtonClick(0);
        }

        private UserMarkersGump AddWindow() => new(_world, 50, 60, WorldMapGump._markerFiles[0].Markers);

        private string[] Names() => File.ReadAllLines(_file).Where(line => line.Length != 0).Select(line => line.Split(',')[3]).ToArray();

        [Fact]
        public void ADelete_IsSavedAtOnce_AndATabChangeBeforeClosingDoesNotMatter()
        {
            var manager = new MarkersManagerGump(_world);
            Click(manager, 0, Remove);
            Assert.Equal(new[] { B }, File.ReadAllLines(_file));
            manager.OnButtonClick(1);
            manager.Dispose();
            Assert.Equal(new[] { B }, File.ReadAllLines(_file));
        }

        [Fact]
        public void AnEdit_IsSavedAtOnce_AndTheRowStillWorks()
        {
            var manager = new MarkersManagerGump(_world);
            Click(manager, 0, Edit);
            Confirm(UIManager.GetGump<UserMarkersGump>(), "New");
            Assert.Equal(new[] { "New", "B" }, Names());
            Click(manager, 0, Remove);
            Assert.Equal(new[] { "B" }, Names());
            manager.OnButtonClick(1);
            manager.Dispose();
            Assert.Equal(new[] { "B" }, Names());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnEditThatEndsAfterATabChange_IsSavedToThePlayersFile(bool closed)
        {
            var manager = new MarkersManagerGump(_world);
            Click(manager, 1, Edit);
            UserMarkersGump edit = UIManager.GetGump<UserMarkersGump>();
            manager.OnButtonClick(1);
            if (closed) manager.Dispose();
            Confirm(edit, "New");
            Assert.Equal(new[] { "A", "New" }, Names());
            manager.Dispose();
            Assert.Equal(new[] { "A", "New" }, Names());
        }

        [Fact]
        public void ClosingAfterAReload_KeepsTheChangeAndTheMarkerAddedOnTheMap()
        {
            var manager = new MarkersManagerGump(_world);
            Click(manager, 0, Remove);
            Read();
            AddOnMap(AddWindow(), "C");
            manager.Dispose();
            Assert.Equal(new[] { "B", "C" }, Names());
        }

        [Fact]
        public void AfterAReload_TheManagerChangesTheNewList()
        {
            var manager = new MarkersManagerGump(_world);
            Read();
            AddOnMap(AddWindow(), "C");
            Click(manager, 0, Remove); // the row is from before the reload
            Assert.Equal(new[] { "B", "C" }, Names());
            manager.Dispose();
        }

        [Fact]
        public void AnAddWindowThatIsOlderThanAReload_AddsToTheNewList()
        {
            UserMarkersGump window = AddWindow();
            Read();
            var manager = new MarkersManagerGump(_world);
            AddOnMap(window, "C");
            manager.OnButtonClick(0);
            Click(manager, 0, Remove);
            manager.Dispose();
            Assert.Equal(new[] { "B", "C" }, Names());
        }

        [Fact]
        public void AnEditWindowStillEditsItsMarker_WhenAnEarlierOneWasDeleted()
        {
            File.WriteAllLines(_file, new[] { A, B, "50,60,0,C,,blue,4" });
            Read();
            var manager = new MarkersManagerGump(_world);
            Click(manager, 1, Edit);
            UserMarkersGump edit = UIManager.GetGump<UserMarkersGump>();
            Click(manager, 0, Remove);
            Confirm(edit, "New");
            manager.Dispose();
            Assert.Equal(new[] { "New", "C" }, Names());
        }

        private FileStream Lock() => new(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        private static string Logged(Action action)
        {
            TextWriter console = Console.Out;
            using var output = new StringWriter();

            try
            {
                Console.SetOut(output);
                Log.Start(LogTypes.All);
                action();
                Assert.True(Log.Flush(10000));
            }
            finally
            {
                Console.SetOut(console);
            }

            return output.ToString();
        }

        // the file could not be read when the lists were loaded, so the list holds only what was added since
        private void ReadWhileLockedThenAdd()
        {
            using (Lock()) Read();
            Assert.Empty(WorldMapGump._markerFiles[0].Markers);
            AddOnMap(AddWindow(), "C");
        }

        [Fact]
        public void AfterAFailedRead_ADeleteReadsTheFileAgain()
        {
            ReadWhileLockedThenAdd();
            var manager = new MarkersManagerGump(_world);
            Click(manager, 0, Remove);
            manager.Dispose();
            Assert.Equal(new[] { "A", "B" }, Names());
            Assert.Equal(new[] { "A", "B" }, WorldMapGump._markerFiles[0].Markers.Select(m => m.Name));
        }

        [Fact]
        public void AfterAFailedRead_WhileTheFileStaysUnreadable_ADeleteChangesNothing()
        {
            ReadWhileLockedThenAdd();
            var manager = new MarkersManagerGump(_world);
            string output;
            using (Lock()) output = Logged(() => Click(manager, 0, Remove));
            manager.Dispose();
            Assert.Equal(new[] { "A", "B", "C" }, Names());
            Assert.Equal("C", Assert.Single(WorldMapGump._markerFiles[0].Markers).Name);
            Assert.Contains("could not read the user markers", Assert.Single(output.Split('\n'), line => line.Contains("Error")));
        }

        [Fact]
        public void AfterAFailedRead_WhileTheFileStaysUnreadable_TheEditWindowStaysOpen()
        {
            ReadWhileLockedThenAdd();
            var manager = new MarkersManagerGump(_world);
            Click(manager, 0, Edit);
            UserMarkersGump edit = UIManager.GetGump<UserMarkersGump>();
            using (Lock()) Confirm(edit, "New");
            Assert.False(edit.IsDisposed);
            Assert.Equal("C", Assert.Single(WorldMapGump._markerFiles[0].Markers).Name);
            Confirm(edit, "New");
            Assert.True(edit.IsDisposed);
            Assert.Equal(new[] { "A", "B", "New" }, Names());
            manager.Dispose();
        }

        [Fact]
        public void WithoutAListOfThePlayersFile_NothingIsWritten()
        {
            var manager = new MarkersManagerGump(_world);
            WorldMapGump._markerFiles.RemoveAt(0);
            string output = Logged(() => WorldMapGump.ChangeUserMarker(WorldMapGump.ParseCsvMarker(A), null));
            manager.Dispose();
            Assert.Equal(new[] { "A", "B" }, Names());
            Assert.Single(output.Split('\n'), line => line.Contains("Error"));
        }

        [Fact]
        public void AFailedWrite_IsLogged()
        {
            var manager = new MarkersManagerGump(_world);
            File.Delete(_file);
            Directory.CreateDirectory(_file); // cannot be replaced by a file
            TextWriter console = Console.Out;
            using var output = new StringWriter();

            try
            {
                Console.SetOut(output);
                Log.Start(LogTypes.All);
                Click(manager, 0, Remove);
                Assert.False(WorldMapGump.AddUserMarker(WorldMapGump.ParseCsvMarker(A), 4));
                manager.Dispose();
                Assert.True(Log.Flush());
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.Contains($"could not save {_file}", output.ToString()); // AtomicFile logs a failed replace itself
            Assert.Contains("could not save the marker:", output.ToString());
            Assert.Single(WorldMapGump._markerFiles[0].Markers);
        }
    }
}
