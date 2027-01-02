#if MUOC_DEVTOOLS
// Compares the alternate season art with the old season answers, the table's rows and the map; switch: seasonal_graphics,
// MUOC_SEASONAL_GRAPHICS_CHECK=1.
// Lifetime: TEMPORARY; retire once the switch has been on by default for a while.
using MUOC.DevTools;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Uo.Pack;

namespace MUOC.Rendering.Diagnostics;

internal static class SeasonalGraphicsCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("MUOC_SEASONAL_GRAPHICS_CHECK") == "1";
    private static Reference _reference;
    private static object _pack;
    private static long _graphics, _visible, _walks, _alternates, _mismatches, _lastSummary;

    /// <summary>The expected answers, from the rows and from the two text tables, read on their own: not through SeasonManager's
    /// arrays and not through the table's search.</summary>
    internal sealed class Reference
    {
        private readonly Dictionary<(GraphicKind, byte, ushort), SeasonVisualFacts> _rows = new();
        private readonly Dictionary<(GraphicKind, byte, ushort), ushort> _player, _stock;

        internal Reference(RenderSeasonTable table, string playersFile)
        {
            foreach (var row in table.Rows)
                if (row.Facts.HasAlternate) _rows.Add((row.Kind, row.Season, row.Graphic), row.Facts);
            _player = Parse(playersFile);
            _stock = Parse(SeasonDefaults.Mappings);
        }

        private static Dictionary<(GraphicKind, byte, ushort), ushort> Parse(string text)
        {
            var rows = new Dictionary<(GraphicKind, byte, ushort), ushort>();
            foreach (string line in text.Split('\n'))
                if (SeasonManager.TryParseSeasonLine(line, out string name, out bool isStatic, out ushort from, out ushort to) &&
                    Enum.TryParse(name, true, out Season season))
                    rows[(isStatic ? GraphicKind.Static : GraphicKind.Land, (byte)season, from)] = to;
            return rows;
        }

        internal ushort Graphic(GraphicKind kind, SeasonArt art, ushort original, ushort old)
        {
            var key = (kind, (byte)art.Season, original);
            if (!art.Alternate) return old;
            _player.TryGetValue(key, out ushort player);
            _stock.TryGetValue(key, out ushort stock);
            if (player != stock) return player == 0 ? original : player;
            return _rows.TryGetValue(key, out var facts) && facts.HasAlternateReplacement ? facts.AlternateReplacement : old;
        }

        internal bool Visible(GraphicKind kind, SeasonArt art, ushort original, bool old)
        {
            var key = (kind, (byte)art.Season, original);
            if (!art.Alternate || !_rows.TryGetValue(key, out var facts) || !facts.HasAlternateVisible) return old;
            _player.TryGetValue(key, out ushort player);
            _stock.TryGetValue(key, out ushort stock);
            return player != stock ? old : facts.AlternateVisible;
        }
    }

    private static Reference For()
    {
        var pack = MUOC.Client.Game?.UO?.FileManager?.Pack;
        if (_reference == null || !ReferenceEquals(pack, _pack))
        {
            _pack = pack;
            _reference = new(pack?.RenderMetadata.Seasons ?? RenderSeasonTable.Empty,
                File.Exists(SeasonManager._seasonsFile) ? File.ReadAllText(SeasonManager._seasonsFile) : "");
        }
        return _reference;
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void ObserveGraphic(GraphicKind kind, SeasonArt art, ushort original, ushort old, ushort actual)
    {
        if (!On) return;
        _graphics++;
        if (actual != old) _alternates++;
        ushort expected = For().Graphic(kind, art, original, old);
        if (expected != actual) Mismatch($"{kind} 0x{original:X4} {art} old=0x{old:X4} expected=0x{expected:X4} actual=0x{actual:X4}");
        Summary();
    }

    [Conditional("MUOC_DEVTOOLS")]
    internal static void ObserveVisible(GraphicKind kind, SeasonArt art, ushort original, bool old, bool actual)
    {
        if (!On) return;
        _visible++;
        bool expected = For().Visible(kind, art, original, old);
        if (expected != actual) Mismatch($"{kind} 0x{original:X4} {art} visible old={old} expected={expected} actual={actual}");
        Summary();
    }

    /// <summary>Walking asks about the graphic that the map file has there, whatever the season draws.</summary>
    [Conditional("MUOC_DEVTOOLS")]
    internal static void ObserveWalk(GameObject obj, ushort graphic)
    {
        if (!On || obj is not (Land or Static)) return;
        var map = obj.World.Map;
        if (!MUOC.Client.Game.UO.FileManager.Maps.TryGetBlock(map.Index, obj.X >> 3, obj.Y >> 3, out var block)) return;
        _walks++;
        bool found = false;
        if (obj is Land) found = block.Land[(obj.Y & 7) * 8 + (obj.X & 7)].TileId == graphic;
        else
            foreach (var cell in block.Statics)
                found |= cell.Graphic == graphic && cell.X == (obj.X & 7) && cell.Y == (obj.Y & 7) && cell.Z == obj.Z;
        if (!found) Mismatch($"walk {obj.GetType().Name} at {obj.X},{obj.Y},{obj.Z} drawn=0x{obj.Graphic:X4} asked=0x{graphic:X4}: not on the map");
        Summary();
    }

    private static void Mismatch(string what)
    {
        if (++_mismatches <= 20) Diag.Report("seasonal-graphics", what);
    }

    private static void Summary()
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _lastSummary < Stopwatch.Frequency * 5) return;
        _lastSummary = now;
        Diag.Report("seasonal-graphics", $"switch={SeasonalGraphics.On} active={MUOC.Client.Game?.UO?.World?.SeasonArt.Alternate} " +
            $"graphics={_graphics} changed={_alternates} visible={_visible} walks={_walks} mismatches={_mismatches}");
    }
}
#endif
