using System;

namespace MUOC.Game.Managers
{
    /// <summary>
    /// Snow on the land in winter with the newer season art, by the EA client's rule: a tile turns into the snow or the edge
    /// that the eight tiles around it ask for. Part of season_blocking (<see cref="SeasonBlocking"/>).
    /// </summary>
    internal static class SeasonalLand
    {
        internal const ushort OUTSIDE_MAP = 0x8001;
        private const int LAND_IDS = 0x4000;

        // Inclusive. Land that counts as snow next to a tile.
        private static readonly (ushort First, ushort Last)[] _snow =
        [
            (0x0003, 0x0006), (0x0009, 0x0013), (0x0015, 0x0015), (0x0079, 0x00A7), (0x00C4, 0x00DB),
            (0x00EC, 0x00FB), (0x014C, 0x014F), (0x015D, 0x0174), (0x0324, 0x032F), (0x037B, 0x037E),
            (0x06AF, 0x06BE), (0x3DC0, 0x3DE8), (0x3DED, 0x3DF1)
        ];

        // Inclusive. Land winter knows. Any other tile stays, and the snow beside it gets an edge.
        private static readonly (ushort First, ushort Last)[] _known =
        [
            (0x0000, 0x0006), (0x0009, 0x0015), (0x001A, 0x003E), (0x0071, 0x00A6), (0x00A8, 0x00DB),
            (0x00EC, 0x00FB), (0x0136, 0x0137), (0x014C, 0x0174), (0x01A4, 0x01A7), (0x01B1, 0x01B2),
            (0x0231, 0x0243), (0x027E, 0x0281), (0x0324, 0x032F), (0x0367, 0x037E), (0x03CB, 0x03CE),
            (0x03E9, 0x03EC), (0x03F6, 0x0556), (0x0579, 0x058C), (0x0637, 0x063A), (0x06A1, 0x06A4),
            (0x06AF, 0x06C2), (0x06DE, 0x06E1), (0x0709, 0x0720), (0x07AE, 0x07B1), (0x3DC0, 0x3DE8),
            (0x3DED, 0x3DF1), (0x3FF4, 0x3FFB)
        ];

        // Inclusive. Tiles that turn into one run of snow tiles, whatever is around them.
        private static readonly (ushort First, ushort Last, ushort Shown)[] _fixed =
        [
            (0x001C, 0x003E, 0x386B), (0x00EC, 0x00ED, 0x0116), (0x00EE, 0x00EF, 0x0114), (0x00F0, 0x00F0, 0x0131),
            (0x00F1, 0x00F3, 0x012E), (0x00F4, 0x00F7, 0x0110), (0x0231, 0x023C, 0x010C), (0x0709, 0x0720, 0x0745)
        ];

        // Tiles whose snow has another edge than grass has: dark rock and dirt
        private static readonly (ushort First, ushort Last)[] _rock =
        [
            (0x0071, 0x007C), (0x0084, 0x00A6), (0x014C, 0x0174), (0x027E, 0x0281), (0x0324, 0x032F),
            (0x0367, 0x037A), (0x03E9, 0x03EC), (0x03F6, 0x0405), (0x0547, 0x0556), (0x0637, 0x063A),
            (0x07AE, 0x07B1), (0x3FF4, 0x3FFB)
        ];

        private static readonly (ushort First, ushort Last)[] _dirt =
        [
            (0x00F8, 0x00FB), (0x023D, 0x0243)
        ];

        // Which of the nine tiles around an unknown one (by its place) can still be snow
        private static readonly int[] _sides = [0x1E4, 0x1C0, 0x1C9, 0x124, 0x000, 0x049, 0x127, 0x007, 0x04F];

        private static readonly ushort[] _edges =
        [
            0x0000, 0x010C, 0x010D, 0x010E, 0x010F, 0x0114, 0x0115, 0x0116,
            0x0117, 0x011A, 0x05BF, 0x05C0, 0x05C1, 0x05C2, 0x05C3, 0x05C4,
            0x05C5, 0x05C6, 0x05C7, 0x05C8, 0x05C9, 0x05CA
        ];

        private const int GrassEdge = 0x05BF; // the first of 12
        private static readonly ushort[] _rockEdges = [0x0388, 0x0387, 0x0386, 0x0385, 0x038D, 0x038E, 0x038F, 0x0390, 0x0389, 0x038A, 0x038B, 0x038C];
        private static readonly ushort[] _dirtEdges = [0x0116, 0x0115, 0x0117, 0x0114, 0x0112, 0x0110, 0x0113, 0x0111, 0x0130, 0x012E, 0x0131, 0x012F];

        // By the nine snow bits: 'A' + an index into _edges. The second is for tiles beside mountain (0x021F-0x0243).
        private const string Shapes =
            "AONNQNNNMMTTTTTTJJJJJJJJJJJJJJJJLVVVLVVVJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "RMTTJTTTMMTTTTTTJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "KUJJSJJJUUJJJJJJJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "KUJJSJJJUUJJJJJJJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "PJVVLVVVUUJJJJJJJJJJJJJJJJJJJJJJLVVVLVVVJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "KUJJSJJJUUJJJJJJJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "KUJJSJJJUUJJJJJJJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "KUJJSJJJUUJJJJJJJJJJJJJJJJJJJJJJSJJJSJJJJJJJJJJJJJJJJJJJJJJJJJJJ";

        private const string MountainShapes =
            "AOFFQFFFIIBBBBBBJJJJJJJJJJJJJJJJGCCCGCCCJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "RIBBJBBBIIBBBBBBJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "HEJJDJJJEEJJJJJJJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "HEJJDJJJEEJJJJJJJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "PJCCGCCCEEJJJJJJJJJJJJJJJJJJJJJJGCCCGCCCJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "HEJJDJJJEEJJJJJJJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "HEJJDJJJEEJJJJJJJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ" +
            "HEJJDJJJEEJJJJJJJJJJJJJJJJJJJJJJDJJJDJJJJJJJJJJJJJJJJJJJJJJJJJJJ";

        [Flags]
        private enum Kind : byte
        {
            None = 0,
            Known = 1,
            Snow = 2,
            Changes = 4,
            Rock = 8,
            Dirt = 16
        }

        private static readonly Kind[] _kinds = BuildKinds();
        private static readonly ushort[] _fixedShown = BuildFixed();

        /// <summary>The land graphic that tile (<paramref name="x"/>, <paramref name="y"/>), <paramref name="id"/> on the map, shows.</summary>
        internal static ushort Snow(int map, int x, int y, ushort id)
        {
            if ((KindOf(id) & Kind.Changes) == 0)
            {
                return id;
            }

            Span<ushort> near = stackalloc ushort[9];
            var maps = Client.Game.UO.FileManager.Maps;

            for (int i = 0; i < 9; i++)
            {
                int nx = x + i % 3 - 1, ny = y + i / 3 - 1;
                near[i] = nx >= 0 && ny >= 0 && maps.TryGetBlock(map, nx >> 3, ny >> 3, out var block)
                    ? block.Land[((ny & 7) << 3) + (nx & 7)].TileId
                    : OUTSIDE_MAP;
            }

            near[4] = id;

            return Snow(near);
        }

        private static Kind[] BuildKinds()
        {
            var kinds = new Kind[LAND_IDS];
            Add(_known, Kind.Known | Kind.Changes);
            Add(_snow, Kind.Snow);
            Add(_rock, Kind.Rock);
            Add(_dirt, Kind.Dirt);

            for (int id = 0; id < kinds.Length; id++)
            {
                if (id is <= 2 or >= 0x406 and <= 0x546)
                {
                    kinds[id] &= ~Kind.Changes;
                }

                // unknown land never counts as snow
                if ((kinds[id] & Kind.Known) == 0)
                {
                    kinds[id] = Kind.None;
                }
            }

            return kinds;

            void Add((ushort First, ushort Last)[] runs, Kind kind)
            {
                foreach (var (first, last) in runs)
                {
                    for (int id = first; id <= last; id++)
                    {
                        kinds[id] |= kind;
                    }
                }
            }
        }

        private static ushort[] BuildFixed()
        {
            var shown = new ushort[LAND_IDS];

            foreach (var (first, last, to) in _fixed)
            {
                for (int id = first; id <= last; id++)
                {
                    shown[id] = (ushort)(to + id - first);
                }
            }

            return shown;
        }

        internal static bool CanChange(ushort id) => (KindOf(id) & Kind.Changes) != 0;

        private static Kind KindOf(ushort id) => id < _kinds.Length ? _kinds[id] : Kind.None;

        /// <summary>The middle one of three rows of three map tiles.</summary>
        internal static ushort Snow(ReadOnlySpan<ushort> tiles)
        {
            var id = tiles[4];
            var kind = KindOf(id);
            if ((kind & Kind.Changes) == 0)
            {
                return id;
            }

            var snow = 0;
            var sides = 0x1FF;
            var unknown = false;
            var mountain = false;
            for (var i = 0; i < 9; i++)
            {
                var near = tiles[i];
                var nearKind = KindOf(near);
                if ((nearKind & Kind.Snow) != 0)
                {
                    snow |= 1 << i;
                }
                else if ((nearKind & Kind.Known) == 0)
                {
                    sides &= _sides[i];
                    mountain |= !unknown && near is >= 0x21F and <= 0x243;
                    unknown = true;
                }
            }

            if (snow == 0)
            {
                return id;
            }

            if (_fixedShown[id] != 0)
            {
                return _fixedShown[id];
            }

            var shown = _edges[(mountain ? MountainShapes : Shapes)[snow & sides] - 'A'];
            if (shown == 0)
            {
                return id;
            }

            var edge = shown - GrassEdge;
            if (edge is >= 0 and < 12)
            {
                if ((kind & Kind.Rock) != 0)
                {
                    return _rockEdges[edge];
                }

                if ((kind & Kind.Dirt) != 0)
                {
                    return _dirtEdges[edge];
                }
            }

            return shown;
        }
    }
}
