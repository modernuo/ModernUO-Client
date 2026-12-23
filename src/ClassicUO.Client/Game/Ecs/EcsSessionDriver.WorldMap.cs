// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Globalization;
using ClassicUO.Game.Managers;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Loop;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game
{
    // The open world map (`open worldmap`), to photograph and time it with world_map_tiles on or off:
    //   map size <w> <h>              the gump's size
    //   map zoom <z>                  one of the gump's zoom levels
    //   map center <x> <y>            free view: no longer follows the player
    //   map flip on|off               the 45 degree turn
    //   map style plate|outline|both|classic   how names, health bars and markers are drawn
    //   map facet <n>                 another facet, in free view
    //   map drag <dx> <dy> <frames>   moves the centre by that many cells, evenly over that many drawn frames, as the mouse would
    //   map wait [seconds]            goes on when every wanted tile (or the whole-facet image) is uploaded, or after the
    //                                 timeout (60 s), and logs when the first picture, the tiles on screen and all came
    // Times count from the last of `open worldmap` and the commands above it that changed the view (a drag: its last step).
    internal sealed partial class EcsSessionDriver
    {
        internal enum MapVerb
        {
            Size,
            Zoom,
            Center,
            Flip,
            Style,
            Facet,
            Drag,
            Wait
        }

        /// <summary><see cref="X"/> also holds the zoom table's index, the facet, the MapNameStyle, and 1 for flip on.</summary>
        internal readonly record struct MapCommand(MapVerb Verb, int X = 0, int Y = 0, int Frames = 0, double Seconds = 0);

        private const double MapWaitSeconds = 60;
        private const int MapPollMs = 4;

        // the change that is timed: -1 not come yet
        private long _mapChanged;
        private int _mapChangedDraw;
        private double _mapFirst = -1, _mapVisible = -1, _mapAll = -1;

        private bool _mapWaiting;
        private long _mapWaitStarted;
        private double _mapWaitSeconds;

        private int _dragStep, _dragFrames, _dragDraw;
        private Point _dragPixels;
        private long _dragStarted;

        internal static bool TryParseMap(string[] args, out MapCommand command)
        {
            command = default;
            string verb = args.Length > 0 ? args[0] : "";

            switch (verb)
            {
                case "size" when args.Length == 3 && Int(args[1], out int w) && Int(args[2], out int h) && w > 0 && h > 0:
                    command = new MapCommand(MapVerb.Size, w, h);
                    return true;
                case "zoom" when args.Length == 2 && float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float zoom)
                    && WorldMapGump.ZoomIndexOf(zoom) is >= 0 and int index:
                    command = new MapCommand(MapVerb.Zoom, index);
                    return true;
                case "center" when args.Length == 3 && Int(args[1], out int x) && Int(args[2], out int y):
                    command = new MapCommand(MapVerb.Center, x, y);
                    return true;
                case "flip" when args.Length == 2 && args[1] is "on" or "off":
                    command = new MapCommand(MapVerb.Flip, args[1] == "on" ? 1 : 0);
                    return true;
                case "style" when args.Length == 2 && NameStyleOf(args[1]) is { } style:
                    command = new MapCommand(MapVerb.Style, (int) style);
                    return true;
                case "facet" when args.Length == 2 && Int(args[1], out int facet) && facet >= 0:
                    command = new MapCommand(MapVerb.Facet, facet);
                    return true;
                case "drag" when args.Length == 4 && Int(args[1], out int dx) && Int(args[2], out int dy) && Int(args[3], out int frames) && frames > 0:
                    command = new MapCommand(MapVerb.Drag, dx, dy, frames);
                    return true;
                case "wait" when args.Length == 1:
                    command = new MapCommand(MapVerb.Wait, Seconds: MapWaitSeconds);
                    return true;
                case "wait" when args.Length == 2 && double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                    && double.IsFinite(seconds) && seconds > 0:
                    command = new MapCommand(MapVerb.Wait, Seconds: seconds);
                    return true;
                default:
                    return false;
            }

            static MapNameStyle? NameStyleOf(string text) => text switch
            {
                "plate" => MapNameStyle.Plate,
                "outline" => MapNameStyle.Outline,
                "both" => MapNameStyle.PlateAndOutline,
                "classic" => MapNameStyle.Classic,
                _ => null
            };

            static bool Int(string text, out int value) =>
                int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Where the mouse is after a step of a drag, from where it was pressed.</summary>
        internal static Point DragAt(Point total, int step, int frames) =>
            new Point((int) Math.Round((double) total.X * step / frames), (int) Math.Round((double) total.Y * step / frames));

        private static long MapNow() => Stopwatch.GetTimestamp();

        private bool ExecuteMap(string command, string[] args)
        {
            if (command != "map")
            {
                return false;
            }

            if (!TryParseMap(args, out MapCommand map))
            {
                const string message = "DRIVER_MAP_INVALID: expected map size <w> <h> | zoom <one of the map's levels> | center <x> <y> | flip on|off | style plate|outline|both|classic | facet <n> | drag <dx> <dy> <frames> | wait [seconds]";
                Log.Error(message);

                throw new ArgumentException(message);
            }

            if (UIManager.GetGump<WorldMapGump>() is not { IsDisposed: false } gump)
            {
                Log.Error("[ECS] driver: map: no world map is open");

                return true;
            }

            switch (map.Verb)
            {
                case MapVerb.Wait:
                    if (_mapChanged == 0)
                    {
                        MapChanged();
                    }

                    _mapWaiting = true;
                    _mapWaitStarted = MapNow();
                    _mapWaitSeconds = map.Seconds;

                    return true;
                case MapVerb.Drag:
                    _dragPixels = gump.DriverDragStart(map.X, map.Y);
                    _dragFrames = map.Frames;
                    _dragStep = 0;
                    _dragDraw = AssetWake.Draws - 1;
                    _dragStarted = MapNow();

                    return true;
                case MapVerb.Size:
                    gump.DriverResize(map.X, map.Y);
                    break;
                case MapVerb.Zoom:
                    gump.DriverZoom(map.X);
                    break;
                case MapVerb.Center:
                    gump.DriverCenter(map.X, map.Y);
                    break;
                case MapVerb.Flip:
                    gump.DriverFlip(map.X != 0);
                    break;
                case MapVerb.Style:
                    gump.DriverNameStyle((MapNameStyle) map.X);
                    break;
                case MapVerb.Facet when !gump.DriverFacet(map.X):
                    Log.Error($"[ECS] driver: map: no facet {map.X}");

                    return true;
            }

            MapChanged();
            Log.Info($"[ECS] driver: map {gump.DriverView}");

            return true;
        }

        /// <summary>The view changed: the times of the next <c>map wait</c> count from here.</summary>
        private void MapChanged()
        {
            _mapChanged = MapNow();
            _mapChangedDraw = AssetWake.Draws;
            _mapFirst = _mapVisible = _mapAll = -1;
        }

        /// <summary>Each Update: moves a drag on and watches what the map has. True while the script waits for either.</summary>
        private bool PollMap()
        {
            if (_mapChanged == 0 && _dragFrames == 0)
            {
                return false;
            }

            var gump = UIManager.GetGump<WorldMapGump>();

            if (gump == null || gump.IsDisposed)
            {
                if (_mapWaiting || _dragFrames != 0)
                {
                    Log.Error("[ECS] driver: map: the world map was closed");
                }

                _mapWaiting = false;
                _dragFrames = 0;
                _mapChanged = 0;

                return false;
            }

            if (_dragFrames != 0)
            {
                VisualDue.Now(VisualSource.Driver); // a drag draws every frame, as moving the mouse does

                if (_dragDraw == AssetWake.Draws)
                {
                    return true; // the last step is not drawn yet
                }

                _dragDraw = AssetWake.Draws;
                gump.DriverDrag(DragAt(_dragPixels, ++_dragStep, _dragFrames));

                if (_dragStep < _dragFrames)
                {
                    return true;
                }

                gump.DriverDragEnd();
                Log.Info(FormattableString.Invariant($"[ECS] driver: map drag done, {_dragFrames} frames in {MsSince(_dragStarted):F0} ms; {gump.DriverView}"));
                _dragFrames = 0;
                MapChanged();
            }

            // the map asks for a view's tiles when it draws it
            bool done = _mapAll >= 0;

            if (!done && _mapChangedDraw != AssetWake.Draws)
            {
                MapDrawState state = gump.DriverState();
                double ms = MsSince(_mapChanged);
                Note(ref _mapFirst, state.First, ms);
                Note(ref _mapVisible, state.Visible, ms);
                Note(ref _mapAll, state.All, ms);
                done = state.All;
            }

            if (!_mapWaiting)
            {
                return false;
            }

            bool late = !done && MsSince(_mapWaitStarted) >= _mapWaitSeconds * 1000;

            if (!done && !late)
            {
                return true;
            }

            _mapWaiting = false;
            LogMap(gump, late);

            return false;

            static void Note(ref double at, bool there, double ms)
            {
                if (there && at < 0)
                {
                    at = ms;
                }
            }
        }

        private void LogMap(WorldMapGump gump, bool late)
        {
            const double mb = 1 << 20;
            MapDrawState state = gump.DriverState();
            string line = FormattableString.Invariant(
                $"[ECS] driver: map wait {(late ? "TIMEOUT" : "done")}: first picture {Ms(_mapFirst)}, visible {Ms(_mapVisible)}, everything {Ms(_mapAll)}; tiles {state.Tiles}, textures {state.TextureBytes / mb:F1} MB, other map {state.OtherBytes / mb:F1} MB; built for a gargoyle: {gump.DriverGargoyle}; {gump.DriverView}");

            if (late)
            {
                Log.Error(line);
            }
            else
            {
                Log.Info(line);
            }

            static string Ms(double ms) => ms < 0 ? "never" : FormattableString.Invariant($"{ms:F0} ms");
        }

        private static double MsSince(long started) => (MapNow() - started) * 1000.0 / Stopwatch.Frequency;

        /// <summary>The script ended or stopped.</summary>
        private void CancelMap()
        {
            _mapWaiting = false;

            if (_dragFrames != 0)
            {
                _dragFrames = 0;
                UIManager.GetGump<WorldMapGump>()?.DriverDragEnd();
            }
        }

        private void NoteMapDue()
        {
            if (_dragFrames != 0)
            {
                LoopDue.Now(LoopDueSource.Driver);
            }
            else if (_mapWaiting || _mapChanged != 0 && _mapAll < 0 && _pc < _lines.Length)
            {
                // a short poll and not every Update: the loop keeps its waits while it is timed
                LoopDue.At((long) Time.Ticks + MapPollMs - 1, LoopDueSource.Driver);
            }
        }
    }
}
#endif
