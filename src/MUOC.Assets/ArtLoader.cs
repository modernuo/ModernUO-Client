// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using Uo.Pack;

namespace MUOC.Assets
{
    public sealed class ArtLoader : UOFileLoader
    {
        public const int MAX_LAND_DATA_INDEX_COUNT = 0x4000;
        public const int MAX_STATIC_DATA_INDEX_COUNT = 0x14000;

        private static ArtEntry _invalid;

        private SpriteEntry[] _sprites = Array.Empty<SpriteEntry>();
        // a table and the pages its places are in, always read together
        private sealed record ArtSource(SpriteEntry[] Table, PackPages Pages, bool IsLayout);
        private volatile ArtSource _source;
        private ArtSource _packSource;
        private readonly object _packSourceLock = new object();
        private ArtEntry[] _entries = Array.Empty<ArtEntry>();

        public ArtLoader(UOFileManager fileManager) : base(fileManager)
        {
        }

        public int Count => _sprites.Length;

        public SpriteEntry[] PackSpriteEntries => _sprites;

        /// <summary>Per-sprite draw state (anchor offsets, animated-static frame offset), indexed like the sprite table.</summary>
        public ArtEntry[] Entries => _entries;

        public override void Load()
        {
            _sprites = PackAssets.ReadFile(System.IO.Path.Combine(FileManager.Pack.ArtDir, "sprites.bin"), SpriteTable.Read);
            _entries = new ArtEntry[_sprites.Length];
            _source = new ArtSource(_sprites, FileManager.Pack.Art, FileManager.Pack.ArtDir != FileManager.Pack.PathOf("art"));
#if MUOC_DEVTOOLS
            LayoutCheck = Environment.GetEnvironmentVariable("MUOC_ART_LAYOUT_CHECK") == "1" ? new ArtLayoutCheck(FileManager.Pack) : null;
#endif
        }

        /// <summary>Tests: the sprite table without a pack on disk.</summary>
        internal void SetTablesForTests(SpriteEntry[] sprites)
        {
            _sprites = sprites;
            _source = new ArtSource(sprites, FileManager?.Pack?.Art, false);
            _entries = new ArtEntry[sprites.Length];
        }

        public bool Exists(int idx) => (uint)idx < (uint)_sprites.Length && _sprites[idx].OrigW != 0 && _sprites[idx].OrigH != 0;

        /// <summary>Sprite <paramref name="idx"/>'s untrimmed size (false and 0 x 0 when absent).</summary>
        public bool TrySize(int idx, out int width, out int height)
        {
            if (!Exists(idx))
            {
                width = height = 0;

                return false;
            }

            width = _sprites[idx].OrigW;
            height = _sprites[idx].OrigH;

            return true;
        }

        public ref ArtEntry GetEntry(int idx)
        {
            if (!Exists(idx))
            {
                _invalid = default;

                return ref _invalid;
            }

            return ref _entries[idx];
        }

        public ArtInfo GetArt(uint idx) => GetArt(idx, null);

        /// <summary>Texels in sprite <paramref name="idx"/>'s untrimmed image (0 when absent), the buffer size <see cref="GetArt(uint, uint[])"/> needs.</summary>
        public int PixelCount(uint idx) => Exists((int)idx) ? _sprites[idx].OrigW * _sprites[idx].OrigH : 0;

        /// <summary>Decodes into <paramref name="buffer"/> (at least <see cref="PixelCount"/> long; null = a new array).</summary>
        public ArtInfo GetArt(uint idx, uint[] buffer)
        {
            if (!Exists((int)idx))
            {
                return default;
            }

            var source = _source;
            ref readonly var sprite = ref source.Table[idx];
            var pixels = buffer == null ? new uint[sprite.OrigW * sprite.OrigH] : buffer.AsSpan(0, sprite.OrigW * sprite.OrigH);

            if (source.IsLayout)
            {
                DecodeFromLayout(source, idx, pixels);
            }
            else
            {
                PackSprites.DecodeColor(source.Pages, in sprite, pixels);
            }

            CheckLayout(idx, in sprite, pixels);
            var trim = PackSprites.Trim(in sprite);

            return new ArtInfo()
            {
                Pixels = pixels,
                Width = sprite.OrigW,
                Height = sprite.OrigH,
                TrimX = trim.X,
                TrimY = trim.Y,
                TrimW = trim.W,
                TrimH = trim.H
            };
        }

        // art_layout_cache: sizes, trims and flags are the pack's, only the place of the texels differs
        private void DecodeFromLayout(ArtSource source, uint idx, Span<uint> pixels)
        {
            if (!FileManager.Pack.ArtLayoutDamaged)
            {
                try
                {
                    PackSprites.DecodeColor(source.Pages, in source.Table[idx], pixels);

                    return;
                }
                catch (Exception e) // a page deleted or damaged since the start
                {
                    FileManager.Pack.ArtLayoutDamaged = true;
                    MUOC.Utility.Logging.Log.Warn($"[art-layout] '{FileManager.Pack.ArtDir}': {e.Message}; art comes from the pack");
                }
            }

            var pack = PackSource();
            PackSprites.DecodeColor(pack.Pages, in pack.Table[idx], pixels);
        }

        private ArtSource PackSource()
        {
            lock (_packSourceLock)
            {
                string dir = FileManager.Pack.PathOf("art");

                return _packSource ??= new ArtSource(SpriteTable.Read(System.IO.Path.Combine(dir, "sprites.bin")), new PackPages(dir, 48 << 20), false);
            }
        }

        /// <summary>
        /// Before a Gpu world is created over <see cref="PackSpriteEntries"/>: goes back to the pack's own table and pages when
        /// the layout is damaged or pages of it are gone. Never while a Gpu world exists: it holds the places of its table.
        /// </summary>
        public void LeaveBrokenLayout()
        {
            var source = _source;

            if (source == null || !source.IsLayout)
            {
                return;
            }

            int pages = 0;

            foreach (ref readonly var e in source.Table.AsSpan())
            {
                if (e.Present)
                {
                    pages = Math.Max(pages, e.Page + 1);
                }
            }

            bool whole = !FileManager.Pack.ArtLayoutDamaged;

            for (int p = 0; whole && p < pages; p++)
            {
                whole = System.IO.File.Exists(PackConst.PagePath(FileManager.Pack.ArtDir, p));
            }

            if (whole)
            {
                return;
            }

            MUOC.Utility.Logging.Log.Warn($"[art-layout] '{FileManager.Pack.ArtDir}' is damaged; the world's art comes from the pack");
            var pack = PackSource();
            FileManager.Pack.UseArtDir(FileManager.Pack.PathOf("art"));
            _source = pack;
            _sprites = pack.Table;
        }

        [System.Diagnostics.Conditional("MUOC_DEVTOOLS")]
        private void CheckLayout(uint idx, in SpriteEntry sprite, ReadOnlySpan<uint> pixels)
        {
#if MUOC_DEVTOOLS
            LayoutCheck?.Compare(idx, in sprite, pixels);
#endif
        }

#if MUOC_DEVTOOLS
        internal ArtLayoutCheck LayoutCheck { get; private set; }
#endif
    }

    public struct ArtEntry
    {
        public int Width;
        public int Height;
        public sbyte AnimOffset;
        // Canonical animation state, not a per-instance phase. Zero is unavailable/suppressed.
        public byte AnimFramePlusOne;
    }

    public ref struct ArtInfo
    {
        public Span<uint> Pixels;
        public int Width;
        public int Height;

        /// <summary>The pack trim rect: every texel outside it is 0 (W = H = 0 when the sprite has no texels).</summary>
        public int TrimX, TrimY, TrimW, TrimH;
    }
}
