// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using MUOC.Configuration;
using MUOC.Assets;
using MUOC.Renderer;
using MUOC.Utility;

namespace MUOC.Game.Data
{
    [Flags]
    internal enum STATIC_TILES_FILTER_FLAGS : byte
    {
        STFF_CAVE = 0x01,
        STFF_STUMP = 0x02,
        STFF_STUMP_HATCHED = 0x04,
        STFF_VEGETATION = 0x08,
        STFF_WATER = 0x10
    }

    internal static class StaticFilters
    {
        private static readonly STATIC_TILES_FILTER_FLAGS[] _filteredTiles = new STATIC_TILES_FILTER_FLAGS[ArtLoader.MAX_STATIC_DATA_INDEX_COUNT];

        public static readonly List<ushort> CaveTiles = new List<ushort>();
        public static readonly List<ushort> TreeTiles = new List<ushort>();

        private static readonly ushort[] _treeTiles =
        {
            0x0C95, 0x0C96, 0x0C99, 0x0C9B, 0x0C9C, 0x0C9D, 0x0C9E, 0x0CA6, 0x0CA8, 0x0CAA, 0x0CAB,
            0x0CC9, 0x0CCA, 0x0CCB, 0x0CCC, 0x0CCD, 0x0CD0, 0x0CD3, 0x0CD6, 0x0CD8, 0x0CDA, 0x0CDD,
            0x0CE0, 0x0CE3, 0x0CE6, 0x0CF8, 0x0CFB, 0x0CFE, 0x0D01, 0x0D37, 0x0D38, 0x0D41, 0x0D42,
            0x0D43, 0x0D44, 0x0D57, 0x0D58, 0x0D59, 0x0D5A, 0x0D5B, 0x0D6E, 0x0D6F, 0x0D70, 0x0D71,
            0x0D72, 0x0D84, 0x0D85, 0x0D86, 0x0D94, 0x0D98, 0x0D9C, 0x0DA0, 0x0DA4, 0x0DA8, 0x12B6,
            0x12B7, 0x12B8, 0x12B9, 0x12BA, 0x12BB, 0x12BC, 0x12BD
        };

        private static readonly ushort[] _vegetationTiles =
        {
            0x0D45, 0x0D46, 0x0D47, 0x0D48, 0x0D49, 0x0D4A, 0x0D4B, 0x0D4C, 0x0D4D, 0x0D4E, 0x0D4F,
            0x0D50, 0x0D51, 0x0D52, 0x0D53, 0x0D54, 0x0D5C, 0x0D5D, 0x0D5E, 0x0D5F, 0x0D60, 0x0D61,
            0x0D62, 0x0D63, 0x0D64, 0x0D65, 0x0D66, 0x0D67, 0x0D68, 0x0D69, 0x0D6D, 0x0D73, 0x0D74,
            0x0D75, 0x0D76, 0x0D77, 0x0D78, 0x0D79, 0x0D7A, 0x0D7B, 0x0D7C, 0x0D7D, 0x0D7E, 0x0D7F,
            0x0D80, 0x0D83, 0x0D87, 0x0D88, 0x0D89, 0x0D8A, 0x0D8B, 0x0D8C, 0x0D8D, 0x0D8E, 0x0D8F,
            0x0D90, 0x0D91, 0x0D93, 0x12B6, 0x12B7, 0x12BC, 0x12BD, 0x12BE, 0x12BF, 0x12C0, 0x12C1,
            0x12C2, 0x12C3, 0x12C4, 0x12C5, 0x12C6, 0x12C7, 0x0CB9, 0x0CBC, 0x0CBD, 0x0CBE, 0x0CBF,
            0x0CC0, 0x0CC1, 0x0CC3, 0x0CC5, 0x0CC6, 0x0CC7, 0x0CF3, 0x0CF4, 0x0CF5, 0x0CF6, 0x0CF7,
            0x0D04, 0x0D06, 0x0D07, 0x0D08, 0x0D09, 0x0D0A, 0x0D0B, 0x0D0C, 0x0D0D, 0x0D0E, 0x0D0F,
            0x0D10, 0x0D11, 0x0D12, 0x0D13, 0x0D14, 0x0D15, 0x0D16, 0x0D17, 0x0D18, 0x0D19, 0x0D28,
            0x0D29, 0x0D2A, 0x0D2B, 0x0D2D, 0x0D34, 0x0D36, 0x0DAE, 0x0DAF, 0x0DBA, 0x0DBB, 0x0DBC,
            0x0DBD, 0x0DBE, 0x0DC1, 0x0DC2, 0x0DC3, 0x0C83, 0x0C84, 0x0C85, 0x0C86, 0x0C87, 0x0C88,
            0x0C89, 0x0C8A, 0x0C8B, 0x0C8C, 0x0C8D, 0x0C8E, 0x0C93, 0x0C94, 0x0C98, 0x0C9F, 0x0CA0,
            0x0CA1, 0x0CA2, 0x0CA3, 0x0CA4, 0x0CA7, 0x0CAC, 0x0CAD, 0x0CAE, 0x0CAF, 0x0CB0, 0x0CB1,
            0x0CB2, 0x0CB3, 0x0CB4, 0x0CB5, 0x0CB6, 0x0C45, 0x0C46, 0x0C49, 0x0C47, 0x0C48, 0x0C4A,
            0x0C4B, 0x0C4C, 0x0C4D, 0x0C4E, 0x0C37, 0x0C38, 0x0CBA, 0x0D2F, 0x0D32, 0x0D33, 0x0D3F,
            0x0D40, 0x0CE9
        };



        private static readonly byte[] _canonicalMembership = BuildCanonicalMembership();
        private static byte[] BuildCanonicalMembership()
        {
            var table = new byte[0x10000];
            foreach (ushort g in _treeTiles) table[g] |= 1;
            foreach (ushort g in _vegetationTiles) table[g] |= 2;
            return table;
        }

        // passable tree tiles count as vegetation; impassable ones go to tree.txt as "graphic=flag"
        private static void BuildTreeTiles(Func<ushort, bool> isImpassable, out List<ushort> vegetation, out List<string> treeLines)
        {
            vegetation = new List<ushort>();
            treeLines = new List<string>();

            for (int i = 0; i < _treeTiles.Length; i++)
            {
                ushort graphic = _treeTiles[i];
                byte flag = 1;

                switch (graphic)
                {
                    case 0x0C9E:
                    case 0x0CA8:
                    case 0x0CAA:
                    case 0x0CAB:
                    case 0x0CC9:
                    case 0x0CF8:
                    case 0x0CFB:
                    case 0x0CFE:
                    case 0x0D01:
                    case 0x12B6:
                    case 0x12B7:
                    case 0x12B8:
                    case 0x12B9:
                    case 0x12BA:
                    case 0x12BB:
                        flag = 0;

                        break;
                }

                if (!isImpassable(graphic))
                {
                    vegetation.Add(graphic);
                }
                else
                {
                    treeLines.Add($"{graphic}={flag}");
                }
            }
        }

        /// <summary>
        /// Adds the graphics in <paramref name="wanted"/> that vegetation.txt does not list yet. The missing set is computed
        /// from the text read inside <see cref="AtomicFile.Update"/>, so an instance that finds another one's repair already
        /// published adds nothing (no duplicate entries).
        /// </summary>
        internal static void AppendMissingVegetation(string vegetationFile, List<ushort> wanted)
        {
            AtomicFile.Update(vegetationFile, existing =>
            {
                var have = new HashSet<ushort>();

                foreach (string raw in existing.Split('\n'))
                {
                    string line = raw.Trim();
                    int comment = line.IndexOfAny(new[] { '#', ';' });

                    if (comment >= 0)
                    {
                        line = line.Substring(0, comment).Trim();
                    }

                    bool hex = line.StartsWith("0x", StringComparison.OrdinalIgnoreCase);

                    if (hex ? ushort.TryParse(line.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out ushort g) : ushort.TryParse(line, out g))
                    {
                        have.Add(g);
                    }
                }

                var missing = new System.Text.StringBuilder();

                foreach (ushort g in wanted)
                {
                    if (have.Add(g))
                    {
                        missing.Append(g).Append(Environment.NewLine);
                    }
                }

                if (missing.Length == 0)
                {
                    return null;
                }

                if (existing.Length > 0 && existing[existing.Length - 1] != '\n' && existing[existing.Length - 1] != '\r')
                {
                    existing += Environment.NewLine;
                }

                return existing + missing;
            }, StartupWaitMs);
        }

        /// <summary>
        /// Writes cave.txt, vegetation.txt and tree.txt when missing. Every file is written whole in one atomic step and
        /// the later files are judged by content, so several instances starting together converge on the same files.
        /// </summary>
        // startup, not a frame: another instance doing the same first-run work may hold a file for a moment
        private const int StartupWaitMs = 3000;

        internal static void EnsureDefaultFiles(string path, Func<ushort, bool> isImpassable)
        {
            Directory.CreateDirectory(path);

            string cave = Path.Combine(path, "cave.txt");
            string vegetation = Path.Combine(path, "vegetation.txt");
            string trees = Path.Combine(path, "tree.txt");

            if (!File.Exists(cave))
            {
                using (StreamWriter writer = AtomicFile.CreateText(cave, out var atomic, StartupWaitMs))
                {
                    for (int i = 0x053B; i < 0x0553 + 1; i++)
                    {
                        if (i != 0x0550)
                        {
                            writer.WriteLine(i);
                        }
                    }
                    writer.Flush();
                    atomic.Commit();
                }
            }

            BuildTreeTiles(isImpassable, out List<ushort> treeVegetation, out List<string> treeLines);

            if (!File.Exists(vegetation))
            {
                using (StreamWriter writer = AtomicFile.CreateText(vegetation, out var atomic, StartupWaitMs))
                {
                    for (int i = 0; i < _vegetationTiles.Length; i++)
                    {
                        ushort g = _vegetationTiles[i];

                        if (isImpassable(g))
                        {
                            continue;
                        }

                        writer.WriteLine(g);
                    }

                    foreach (ushort g in treeVegetation)
                    {
                        writer.WriteLine(g);
                    }

                    writer.Flush();
                    atomic.Commit();
                }
            }

            if (!File.Exists(trees))
            {
                // vegetation.txt may predate tree.txt (or another instance just made it): add the tree entries it lacks, judged by
                // content, then write tree.txt last. Every step is idempotent, so two instances starting together converge.
                AppendMissingVegetation(vegetation, treeVegetation);

                using (StreamWriter writer = AtomicFile.CreateText(trees, out var atomic, StartupWaitMs))
                {
                    foreach (string line in treeLines)
                    {
                        writer.WriteLine(line);
                    }

                    writer.Flush();
                    atomic.Commit();
                }
            }
        }

        public static void Load(TileDataLoader tileData)
        {
            string path = Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client");

            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }

            string cave = Path.Combine(path, "cave.txt");
            string vegetation = Path.Combine(path, "vegetation.txt");
            string trees = Path.Combine(path, "tree.txt");


            EnsureDefaultFiles(path, g => tileData.StaticData[g].IsImpassable);

            TextFileParser caveParser = new TextFileParser(AtomicFile.ReadAllText(cave), new[] { ' ', '\t', ',' }, new[] { '#', ';' }, new[] { '"', '"' });

            while (!caveParser.IsEOF())
            {
                List<string> ss = caveParser.ReadTokens();

                if (ss != null && ss.Count != 0)
                {
                    if (ushort.TryParse(ss[0], out ushort graphic))
                    {
                        _filteredTiles[graphic] |= STATIC_TILES_FILTER_FLAGS.STFF_CAVE;
                        CaveTiles.Add(graphic);
                    }
                }
            }


            TextFileParser stumpsParser = new TextFileParser(AtomicFile.ReadAllText(trees), new[] { ' ', '\t', ',', '=' }, new[] { '#', ';' }, new[] { '"', '"' });

            while (!stumpsParser.IsEOF())
            {
                List<string> ss = stumpsParser.ReadTokens();

                if (ss != null && ss.Count >= 2)
                {
                    STATIC_TILES_FILTER_FLAGS flag = STATIC_TILES_FILTER_FLAGS.STFF_STUMP;

                    if (byte.TryParse(ss[1], out byte f) && f != 0)
                    {
                        flag |= STATIC_TILES_FILTER_FLAGS.STFF_STUMP_HATCHED;
                    }

                    if (ushort.TryParse(ss[0], out ushort graphic))
                    {
                        _filteredTiles[graphic] |= flag;
                        TreeTiles.Add(graphic);
                    }
                }
            }


            TextFileParser vegetationParser = new TextFileParser(AtomicFile.ReadAllText(vegetation), new[] { ' ', '\t', ',' }, new[] { '#', ';' }, new[] { '"', '"' });

            while (!vegetationParser.IsEOF())
            {
                List<string> ss = vegetationParser.ReadTokens();

                if (ss != null && ss.Count != 0)
                {
                    if (ushort.TryParse(ss[0], out ushort graphic))
                    {
                        _filteredTiles[graphic] |= STATIC_TILES_FILTER_FLAGS.STFF_VEGETATION;
                    }
                }
            }
        }

        public static void CleanCaveTextures()
        {
            //foreach (ushort graphic in CaveTiles)
            //{
            //    ArtTexture texture = Client.Game.UO.FileManager.Arts.GetTexture(graphic);

            //    if (texture != null)
            //    {
            //        texture.Ticks = 0;
            //    }
            //}

            //Client.Game.UO.FileManager.Arts.CleaUnusedResources(short.MaxValue);
        }

        public static void CleanTreeTextures()
        {
            //foreach (ushort graphic in TreeTiles)
            //{
            //    ArtTexture texture = Client.Game.UO.FileManager.Arts.GetTexture(graphic);

            //    if (texture != null)
            //    {
            //        texture.Ticks = 0;
            //    }
            //}

            //Client.Game.UO.FileManager.Arts.CleaUnusedResources(short.MaxValue);
        }

        public static bool IsTree(ushort g, out int index) => IsTree(g, g, out index);
        internal static bool IsTree(ushort original, ushort drawn, out int index)
        {
            bool result = StaticRenderFacts.HasStaticFamily
                ? StaticRenderFacts.IsTree(FilterFacts(original, drawn), Impassable(drawn), out index)
                : LegacyIsTree(drawn, out index);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveFilter(RenderFactResolver.Current.Enabled, original, drawn, "tree", result, index);
#endif
            return result;
        }
        public static bool IsVegetation(ushort g) => IsVegetation(g, g);
        internal static bool IsVegetation(ushort original, ushort drawn)
        {
            bool result = !StaticRenderFacts.HasStaticFamily
                ? LegacyIsVegetation(drawn) : StaticRenderFacts.IsVegetation(FilterFacts(original, drawn), Impassable(drawn));
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveFilter(RenderFactResolver.Current.Enabled, original, drawn, "vegetation", result);
#endif
            return result;
        }
        public static bool IsCave(ushort g)
        {
            bool result = !StaticRenderFacts.HasStaticFamily ? LegacyIsCave(g) :
                (FilterFacts(g, g).Classification & Uo.Pack.StaticClassification.Cave) != 0;
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveFilter(RenderFactResolver.Current.Enabled, g, g, "cave", result);
#endif
            return result;
        }
        public static bool IsRock(ushort g) => IsRock(g, g);
        internal static bool IsRock(ushort original, ushort drawn)
        {
            bool result = !StaticRenderFacts.HasStaticFamily ? LegacyIsRock(drawn) :
                (FilterFacts(original, drawn).Classification & Uo.Pack.StaticClassification.Rock) != 0;
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveFilter(RenderFactResolver.Current.Enabled, original, drawn, "rock", result);
#endif
            return result;
        }
        internal static Uo.Pack.FieldVisualClass FieldClass(ushort original, ushort drawn)
            => FieldClass(RenderFactResolver.Current, original, drawn);

        internal static Uo.Pack.FieldVisualClass FieldClass(in RenderFactResolver resolver, ushort original, ushort drawn)
        {
            var canonical = new Uo.Pack.StaticVisualFacts { Fields = Uo.Pack.StaticVisualFields.Field,
                Field = LegacyIsFireField(drawn) ? Uo.Pack.FieldVisualClass.Fire :
                    LegacyIsParalyzeField(drawn) ? Uo.Pack.FieldVisualClass.Paralyze :
                    LegacyIsEnergyField(drawn) ? Uo.Pack.FieldVisualClass.Energy :
                    LegacyIsPoisonField(drawn) ? Uo.Pack.FieldVisualClass.Poison :
                    LegacyIsWallOfStone(drawn) ? Uo.Pack.FieldVisualClass.Stone : Uo.Pack.FieldVisualClass.None };
            return StaticRenderFacts.Resolve(resolver, original, drawn, default, canonical).Field;
        }
        internal static bool FieldAppearance(in RenderFactResolver resolver, ushort original, ushort drawn, out Uo.Pack.FieldReplacement replacement,
            bool includeItemPresentation = true)
        {
            var item = resolver.Enabled && includeItemPresentation ? resolver.Metadata.ResolveItem(original) : default;
            var authored = resolver.Enabled && includeItemPresentation ? resolver.Metadata.ResolveStatic(original, drawn, default) : default;
            bool worldIntent = ((authored.Fields | authored.ClearFields) &
                (Uo.Pack.StaticVisualFields.Field | Uo.Pack.StaticVisualFields.FieldReplacement)) != 0;
            // Multis retain the pre-T15a original-graphic World classification and canonical replacement.
            var kind = !includeItemPresentation ? FieldClass(resolver, original, original) :
                item.HasField ? item.Field : worldIntent ? FieldClass(resolver, original, drawn) :
                LegacyIsFireField(original) ? Uo.Pack.FieldVisualClass.Fire :
                LegacyIsParalyzeField(original) ? Uo.Pack.FieldVisualClass.Paralyze :
                LegacyIsEnergyField(original) ? Uo.Pack.FieldVisualClass.Energy :
                LegacyIsPoisonField(original) ? Uo.Pack.FieldVisualClass.Poison :
                LegacyIsWallOfStone(original) ? Uo.Pack.FieldVisualClass.Stone : Uo.Pack.FieldVisualClass.None;
            ushort hue = kind switch
            {
                Uo.Pack.FieldVisualClass.Fire => 0x20,
                Uo.Pack.FieldVisualClass.Paralyze => 0x58,
                Uo.Pack.FieldVisualClass.Energy => 0x70,
                Uo.Pack.FieldVisualClass.Poison => 0x44,
                Uo.Pack.FieldVisualClass.Stone => 0x38A,
                _ => 0
            };
            var canonical = new Uo.Pack.StaticVisualFacts { Fields = Uo.Pack.StaticVisualFields.FieldReplacement,
                FieldReplacement = new(Constants.FIELD_REPLACE_GRAPHIC, hue) };
            var facts = includeItemPresentation ? StaticRenderFacts.Resolve(resolver, original, drawn, default, canonical) : canonical;
            replacement = item.HasFieldReplacement ? item.FieldReplacement : facts.FieldReplacement;
            bool present = kind != Uo.Pack.FieldVisualClass.None || item.HasFieldReplacement || authored.Has(Uo.Pack.StaticVisualFields.FieldReplacement);
#if MUOC_DEVTOOLS
            if (includeItemPresentation)
                global::MUOC.Rendering.Diagnostics.RenderItemVariantCheck.ObserveField(resolver, original, drawn, present, replacement);
#endif
            return present;
        }

        public static bool IsField(ushort g) => FieldClass(g, g) is not (Uo.Pack.FieldVisualClass.None or Uo.Pack.FieldVisualClass.Stone);
        public static bool IsFireField(ushort g) => FieldClass(g, g) == Uo.Pack.FieldVisualClass.Fire;
        public static bool IsParalyzeField(ushort g) => FieldClass(g, g) == Uo.Pack.FieldVisualClass.Paralyze;
        public static bool IsEnergyField(ushort g) => FieldClass(g, g) == Uo.Pack.FieldVisualClass.Energy;
        public static bool IsPoisonField(ushort g) => FieldClass(g, g) == Uo.Pack.FieldVisualClass.Poison;
        public static bool IsWallOfStone(ushort g) => FieldClass(g, g) == Uo.Pack.FieldVisualClass.Stone;

        private static bool Impassable(ushort g) => Client.Game?.UO?.FileManager?.TileData?.StaticData is { } data && g < data.Length && data[g].IsImpassable;
        private static Uo.Pack.StaticVisualFacts FilterFacts(ushort original, ushort drawn)
        {
            bool impassable = Impassable(drawn);
            bool tree = (_canonicalMembership[drawn] & 1) != 0;
            Uo.Pack.StaticClassification classification = LegacyIsRock(drawn) ? Uo.Pack.StaticClassification.Rock : 0;
            if (drawn is >= 0x053B and <= 0x0553 && drawn != 0x0550) classification |= Uo.Pack.StaticClassification.Cave;
            if (!impassable && (tree || (_canonicalMembership[drawn] & 2) != 0)) classification |= Uo.Pack.StaticClassification.Vegetation;
            bool plain = drawn is 0xC9E or 0xCA8 or 0xCAA or 0xCAB or 0xCC9 or 0xCF8 or 0xCFB or 0xCFE or 0xD01 or >= 0x12B6 and <= 0x12BB;
            var canonical = new Uo.Pack.StaticVisualFacts { Fields = Uo.Pack.StaticVisualFields.Classification | Uo.Pack.StaticVisualFields.Tree,
                Classification = classification, Tree = tree && impassable ? (plain ? Uo.Pack.TreePresentation.Plain : Uo.Pack.TreePresentation.Hatched) : Uo.Pack.TreePresentation.None };
            return StaticRenderFacts.Resolve(RenderFactResolver.Current, original, drawn, default, canonical);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsTree(ushort g, out int index)
        {
            STATIC_TILES_FILTER_FLAGS flag = _filteredTiles[g];

            if ((flag & STATIC_TILES_FILTER_FLAGS.STFF_STUMP) != 0)
            {
                if ((flag & STATIC_TILES_FILTER_FLAGS.STFF_STUMP_HATCHED) != 0)
                {
                    index = 0;
                }
                else
                {
                    index = 1;
                }

                return true;
            }

            index = 0;

            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsVegetation(ushort g)
        {
            return (_filteredTiles[g] & STATIC_TILES_FILTER_FLAGS.STFF_VEGETATION) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsCave(ushort g)
        {
            return (_filteredTiles[g] & STATIC_TILES_FILTER_FLAGS.STFF_CAVE) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsRock(ushort g)
        {
            switch (g)
            {
                case 4945:
                case 4948:
                case 4950:
                case 4953:
                case 4955:
                case 4958:
                case 4959:
                case 4960:
                case 4962: return true;

                default: return g >= 6001 && g <= 6012;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsField(ushort g)
        {
            return g >= 0x398C && g <= 0x399F || g >= 0x3967 && g <= 0x397A || g >= 0x3946 && g <= 0x3964 || g >= 0x3914 && g <= 0x3929;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsFireField(ushort g)
        {
            return g >= 0x398C && g <= 0x399F;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsParalyzeField(ushort g)
        {
            return g >= 0x3967 && g <= 0x397A;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsEnergyField(ushort g)
        {
            return g >= 0x3946 && g <= 0x3964;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsPoisonField(ushort g)
        {
            return g >= 0x3914 && g <= 0x3929;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LegacyIsWallOfStone(ushort g)
        {
            return g == 0x82;
        }
    }
}
