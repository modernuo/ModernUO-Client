// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Utility;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>A facet whose image the device cannot hold as one texture is drawn from tiles.</summary>
    public sealed class WorldMapTextureLimitTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "cuo-map-limit", Guid.NewGuid().ToString("N"));
        private readonly PackAssets _pack;
        private readonly UOFileManager _files;
        private readonly int _oldMapsCount = MapLoader.MAPS_COUNT;
        private readonly Settings _oldSettings = Settings.GlobalSettings;

        public WorldMapTextureLimitTests()
        {
            Settings.GlobalSettings = new Settings { WorldMapTiles = false }; // else every facet is
            Directory.CreateDirectory(_root);
            _pack = PackAssets.OpenForTests(_root);
            // the image has a border of one pixel on each side
            Add(0, 7168, 4096);
            Add(1, 2304, 1600);
            Add(2, 4096, 1024);
            Add(3, 4088, 4088);
            Add(4, 1024, 4096);
            _files = new UOFileManager(ClientVersion.CV_70130, _root, _pack);
            _files.Maps.Load();
        }

        private void Add(int index, int width, int height) =>
            _pack.Manifest.Facets.Add(new FacetInfo { Index = index, Width = width, Height = height, BlocksX = width / 8, BlocksY = height / 8 });

        public void Dispose()
        {
            MapLoader.MAPS_COUNT = _oldMapsCount;
            Settings.GlobalSettings = _oldSettings;
            _pack.Dispose();
            Directory.Delete(_root, true);
        }

        [Theory]
        [InlineData(0, 4096, true)]
        [InlineData(1, 4096, false)]
        [InlineData(2, 4096, true)]
        [InlineData(3, 4096, false)]
        [InlineData(4, 4096, true)]
        [InlineData(0, 8192, false)]
        [InlineData(0, 16384, false)]
        [InlineData(1, 2048, true)]
        public void AnImageOverTheLimit_IsDrawnFromTiles(int facet, int limit, bool tiles) =>
            Assert.Equal(tiles, WorldMapGump.DrawsFromTiles(_files.Maps, facet, limit));
    }
}
