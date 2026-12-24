// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using ClassicUO.Utility.Logging;
using System;
using System.IO;
using System.Threading;
using Uo.Pack;

namespace ClassicUO.Assets
{
    /// <summary>
    /// CUO_ART_LAYOUT_CHECK=1: decodes every sprite the client decodes from the pack too and compares (art_layout_cache).
    /// Goes with the switch.
    /// </summary>
    internal sealed class ArtLayoutCheck
    {
        private const int MaxLogged = 20, SummaryEvery = 1000;
        private readonly PackPages _pages;
        private readonly SpriteEntry[] _table;
        private readonly bool _on;
        private int _checked, _mismatches;

        public ArtLayoutCheck(PackAssets pack)
        {
            string dir = pack.PathOf("art");
            _on = pack.ArtDir != dir;
            _pages = new PackPages(dir, 48 << 20);
            _table = SpriteTable.Read(Path.Combine(dir, "sprites.bin"));
        }

        public int Checked => Volatile.Read(ref _checked);
        public int Mismatches => Volatile.Read(ref _mismatches);

        public void Compare(uint id, in SpriteEntry used, ReadOnlySpan<uint> pixels)
        {
            ref readonly var e = ref _table[id];
            var expected = new uint[e.OrigW * e.OrigH];
            PackSprites.DecodeColor(_pages, in e, expected);
            bool same = used.OrigW == e.OrigW && used.OrigH == e.OrigH && used.TrimX == e.TrimX && used.TrimY == e.TrimY &&
                        used.W == e.W && used.H == e.H && used.Flags == e.Flags && pixels.SequenceEqual(expected);

            if (!same && Interlocked.Increment(ref _mismatches) <= MaxLogged)
            {
                Log.Warn($"[art-layout-check] sprite 0x{id:X} differs from the pack: page {used.Page} at {used.X},{used.Y}, pack page {e.Page} at {e.X},{e.Y}");
            }

            if (Interlocked.Increment(ref _checked) % SummaryEvery == 0)
            {
                Log.Info($"[art-layout-check] art_layout_cache={(_on ? "in use" : "not in use")} sprites {Checked} mismatches {Mismatches}");
            }
        }
    }
}
#endif
