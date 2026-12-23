// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Graphics;
using ClassicUO.Input;
using ClassicUO.IO;
using ClassicUO.Network.Encryption;
using ClassicUO.Renderer;
using ClassicUO.Resources;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SDL3;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using static ClassicUO.Game.UI.Gumps.WorldMapGump;
using SpriteFont = ClassicUO.Renderer.SpriteFont;

namespace ClassicUO.Game.UI.Gumps
{
    internal partial class WorldMapGump
    {
        // dist is 1 (world to gump) or -1 (gump to world) at every call: the cos/sin of those angles are computed once, with
        // the same expressions as before, so the result is bit-identical
        private static readonly double _cosQuarter = Math.Cos(1 * Math.PI / 4.0);
        private static readonly double _sinQuarter = Math.Sin(1 * Math.PI / 4.0);
        private static readonly double _cosMinusQuarter = Math.Cos(-1 * Math.PI / 4.0);
        private static readonly double _sinMinusQuarter = Math.Sin(-1 * Math.PI / 4.0);

        internal static Point RotatePoint(int x, int y, float zoom, int dist, float angle = 45f)
        {
            x = (int) (x * zoom);
            y = (int) (y * zoom);

            if (angle == 0.0f)
            {
                return new Point(x, y);
            }

            double cos, sin;

            if (dist == 1)
            {
                cos = _cosQuarter;
                sin = _sinQuarter;
            }
            else if (dist == -1)
            {
                cos = _cosMinusQuarter;
                sin = _sinMinusQuarter;
            }
            else
            {
                cos = Math.Cos(dist * Math.PI / 4.0);
                sin = Math.Sin(dist * Math.PI / 4.0);
            }

            return new Point((int) Math.Round(cos * x - sin * y), (int) Math.Round(sin * x + cos * y));
        }

        private void AdjustPosition
        (
            int x,
            int y,
            int centerX,
            int centerY,
            out int newX,
            out int newY
        )
        {
            int offset = GetOffset(x, y, centerX, centerY);
            int currX = x;
            int currY = y;

            while (offset != 0)
            {
                if ((offset & 1) != 0)
                {
                    currY = centerY;
                    currX = x * currY / y;
                }
                else if ((offset & 2) != 0)
                {
                    currY = -centerY;
                    currX = x * currY / y;
                }
                else if ((offset & 4) != 0)
                {
                    currX = centerX;
                    currY = y * currX / x;
                }
                else if ((offset & 8) != 0)
                {
                    currX = -centerX;
                    currY = y * currX / x;
                }

                x = currX;
                y = currY;
                offset = GetOffset(x, y, centerX, centerY);
            }

            newX = x;
            newY = y;
        }

        private void CanvasToWorld
        (
            int a_x,
            int a_y,
            out int out_x,
            out int out_y
        )
        {
            // Scale width to Zoom
            var newWidth = Width / Zoom;
            var newHeight = Height / Zoom;

            // Scale mouse cords to Zoom
            var newX = a_x / Zoom;
            var newY = a_y / Zoom;

            // Rotate Cords if map fliped
            // x' = (x + y)/Sqrt(2)
            // y' = (y - x)/Sqrt(2)
            if (_flipMap)
            {
                var nw = (newWidth + newHeight) / 1.41f;
                var nh = (newHeight - newWidth) / 1.41f;
                newWidth = (int)nw;
                newHeight = (int)nh;

                var nx = (newX + newY) / 1.41f;
                var ny = (newY - newX) / 1.41f;
                newX = (int)nx;
                newY = (int)ny;
            }

            // Calulate Click cords to Map Cords
            // (x,y) = MapCenter - ScaeldMapWidth/2 + ScaledMouseCords
            out_x = _center.X - (int)(newWidth / 2) + (int)newX;
            out_y = _center.Y - (int)(newHeight / 2) + (int)newY;
        }

        private int GetOffset(int x, int y, int centerX, int centerY)
        {
            const int offset = 0;

            if (y > centerY)
            {
                return 1;
            }

            if (y < -centerY)
            {
                return 2;
            }

            if (x > centerX)
            {
                return offset + 4;
            }

            if (x >= -centerX)
            {
                return offset;
            }

            return offset + 8;
        }

        private bool ShouldDrawGrid()
        {
            return (_showGridIfZoomed && Zoom >= 4);
        }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (IsDisposed || !World.InGame)
            {
                return false;
            }

            if (!_isScrolling && !_freeView)
            {
                _center.X = World.Player.X;
                _center.Y = World.Player.Y;
            }

            // A deferred command, not a closure: the closure and its delegate were allocated every frame.
            renderLists.AddGumpNoAtlas(GumpCommand.Deferred(this, x, y, layerDepthRef));

            //foreach (House house in World.HouseManager.Houses)
            //{
            //    foreach (Multi multi in house.Components)
            //    {
            //        batcher.Draw2D(Textures.GetTexture())
            //    }
            //}


            return base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);
        }

        bool IGumpDeferredDraw.DrawDeferred(UltimaBatcher2D batcher, int x, int y, float layerDepth, int arg)
        {
            int gX = x + 4;
            int gY = y + 4;
            int gWidth = Width - 8;
            int gHeight = Height - 8;

            int centerX = _center.X + 1;
            int centerY = _center.Y + 1;

            int size = (int)Math.Max(gWidth * 1.75f, gHeight * 1.75f);

            int size_zoom = (int)(size / Zoom);
            int size_zoom_half = size_zoom >> 1;

            int halfWidth = gWidth >> 1;
            int halfHeight = gHeight >> 1;

            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);

            batcher.Draw
            (
                SolidColorTextureCache.GetTexture(Color.Black),
                new Rectangle
                (
                    gX,
                    gY,
                    gWidth,
                    gHeight
                ),
                hueVector,
                layerDepth
            );

            if (_tiles != null)
            {
                if (batcher.ClipBegin(gX, gY, gWidth, gHeight))
                {
                    DrawTiles(batcher, new Rectangle(gX, gY, gWidth, gHeight), hueVector, layerDepth);

                    DrawAll
                    (
                        batcher,
                        new Rectangle(centerX - size_zoom_half, centerY - size_zoom_half, size_zoom, size_zoom),
                        gX,
                        gY,
                        halfWidth,
                        halfHeight,
                        layerDepth
                    );

                    batcher.ClipEnd();
                }
            }
            else if (_mapLoading == 1)
            {
                if (batcher.ClipBegin(gX, gY, gWidth, gHeight))
                {
                    var str = "Please wait, I'm making the map file...".AsSpan();
                    var strSize = Fonts.Bold.MeasureString(str);
                    var pos = strSize * -0.5f;
                    pos.X += gX + halfWidth;
                    pos.Y += gY + halfHeight;
                    batcher.DrawString(Fonts.Bold, str, pos, new Vector3(38, 1, 1), layerDepth);

                    batcher.ClipEnd();
                }
            }
            else if (_mapTexture.Texture is { IsDisposed: false } mapTexture)
            {
                if (batcher.ClipBegin(gX, gY, gWidth, gHeight))
                {
                    var destRect = new Rectangle
                    (
                        gX + halfWidth,
                        gY + halfHeight,
                        size,
                        size
                    );

                    var srcRect = new Rectangle
                    (
                        centerX - size_zoom_half,
                        centerY - size_zoom_half,
                        size_zoom,
                        size_zoom
                    );

                    var origin = new Vector2
                    (
                        srcRect.Width / 2f,
                        srcRect.Height / 2f
                    );

                    batcher.Draw
                    (
                        mapTexture,
                        destRect,
                        srcRect,
                        hueVector,
                        _flipMap ? Microsoft.Xna.Framework.MathHelper.ToRadians(45) : 0,
                        origin,
                        SpriteEffects.None,
                        layerDepth
                    );

                    DrawAll
                    (
                        batcher,
                        srcRect,
                        gX,
                        gY,
                        halfWidth,
                        halfHeight,
                        layerDepth
                    );

                    batcher.ClipEnd();
                }
            }

            return true;
        }

        private void DrawAll(UltimaBatcher2D batcher, Rectangle srcRect, int gX, int gY, int halfWidth, int halfHeight, float layerDepth)
        {
            // Walks the zone sets directly: an iterator over them was allocated every frame.
            foreach (KeyValuePair<string, ZoneSet> entry in _zoneSets.ZoneSetDict)
            {
                ZoneSet zoneSet = entry.Value;

                if (zoneSet.MapIndex != _map.Index || zoneSet.Hidden)
                {
                    continue;
                }

                foreach (Zone zone in zoneSet.Zones)
                {
                    if (zone.BoundingRectangle.Intersects(srcRect))
                    {
                        DrawZone(batcher, zone, gX, gY, halfWidth, halfHeight, Zoom, layerDepth);
                    }
                }
            }

            if (_showMultis)
            {
                foreach (House house in World.HouseManager.Houses)
                {
                    Item item = World.FindItem(house.Serial);

                    if (item != null)
                    {
                        DrawMulti
                        (
                            batcher,
                            house,
                            item.X,
                            item.Y,
                            gX,
                            gY,
                            halfWidth,
                            halfHeight,
                            Zoom,
                            layerDepth
                        );
                    }
                }
            }

            if (_showMarkers && _mapMarkersLoaded)
            {
                WMapMarker lastMarker = null;

                foreach (WMapMarkerFile file in _markerFiles)
                {
                    if (file.Hidden)
                    {
                        continue;
                    }

                    foreach (WMapMarker marker in file.Markers)
                    {
                        if (DrawMarker
                        (
                            batcher,
                            marker,
                            gX,
                            gY,
                            halfWidth,
                            halfHeight,
                            Zoom,
                            layerDepth
                        ))
                        {
                            lastMarker = marker;
                        }
                    }
                }

                if (lastMarker != null)
                {
                    DrawMarkerString(batcher, lastMarker, gX, gY, halfWidth, halfHeight, layerDepth);
                }
            }

            if (_gotoMarker != null)
            {
                DrawMarker
                (
                    batcher,
                    _gotoMarker,
                    gX,
                    gY,
                    halfWidth,
                    halfHeight,
                    Zoom,
                    layerDepth
                );
            }

            // A character can be a mobile, a guild mate and a party member at once: WorldMapLabelRoles says which loop draws it.
            if (_showMobiles)
            {
                foreach (Mobile mob in World.Mobiles.Values)
                {
                    if (mob == World.Player)
                    {
                        continue;
                    }

                    WMapEntity wme = World.WMapManager.GetEntity(mob.Serial);
                    MapPerson person = PersonOf(mob.Serial, mob, wme);

                    if (person.Ally && person.InView && wme != null && string.IsNullOrEmpty(wme.Name) && !string.IsNullOrEmpty(mob.Name))
                    {
                        wme.Name = mob.Name;
                    }

                    MapLabelDraws draws = DrawnBy(in person);

                    if ((draws & MapLabelDraws.Mobile) != 0)
                    {
                        DrawMobile
                        (
                            batcher,
                            mob,
                            gX,
                            gY,
                            halfWidth,
                            halfHeight,
                            Zoom,
                            person.Ally ? Color.Lime : Color.Red,
                            layerDepth,
                            person.Ally,
                            WorldMapLabelRoles.PARTY_HUE,
                            person.Ally && _showGroupBar
                        );
                    }

                    if ((draws & MapLabelDraws.MobileEntry) != 0)
                    {
                        DrawWMEntity
                        (
                            batcher,
                            wme,
                            gX,
                            gY,
                            halfWidth,
                            halfHeight,
                            Zoom,
                            layerDepth,
                            true
                        );
                    }
                }
            }

            foreach (WMapEntity wme in World.WMapManager.Entities.Values)
            {
                if (!wme.IsGuild)
                {
                    continue;
                }

                MapPerson person = PersonOf(wme.Serial, World.FindMobile(wme.Serial), wme);

                if ((DrawnBy(in person) & MapLabelDraws.Guild) != 0)
                {
                    DrawWMEntity
                    (
                        batcher,
                        wme,
                        gX,
                        gY,
                        halfWidth,
                        halfHeight,
                        Zoom,
                        layerDepth,
                        true
                    );
                }
            }

            if (_showPartyMembers)
            {
                for (int i = 0; i < 10; i++)
                {
                    PartyMember partyMember = World.Party.Members[i];

                    if (partyMember != null && SerialHelper.IsValid(partyMember.Serial))
                    {
                        Mobile mob = World.FindMobile(partyMember.Serial);
                        WMapEntity wme = World.WMapManager.GetEntity(partyMember.Serial);
                        MapPerson person = PersonOf(partyMember.Serial, mob, wme);

                        if (person.InView && wme != null && string.IsNullOrEmpty(wme.Name) && !string.IsNullOrEmpty(partyMember.Name))
                        {
                            wme.Name = partyMember.Name;
                        }

                        MapLabelDraws draws = DrawnBy(in person);

                        if ((draws & MapLabelDraws.Party) != 0)
                        {
                            DrawMobile
                            (
                                batcher,
                                mob,
                                gX,
                                gY,
                                halfWidth,
                                halfHeight,
                                Zoom,
                                Color.Yellow,
                                layerDepth,
                                _showGroupName,
                                WorldMapLabelRoles.PARTY_HUE,
                                _showGroupBar
                            );
                        }

                        if ((draws & MapLabelDraws.PartyEntry) != 0)
                        {
                            DrawWMEntity
                            (
                                batcher,
                                wme,
                                gX,
                                gY,
                                halfWidth,
                                halfHeight,
                                Zoom,
                                layerDepth,
                                false
                            );
                        }
                    }
                }
            }

            MapPerson self = PersonOf(World.Player.Serial, World.Player, World.WMapManager.GetEntity(World.Player.Serial));

            WorldMapLabelRoles.Own
            (
                _nameStyle,
                in self,
                _showPartyMembers,
                _showPlayerName,
                _showPlayerBar,
                _showGroupName,
                _showGroupBar,
                out bool ownName,
                out bool ownBar,
                out ushort ownHue
            );

            DrawMobile
            (
                batcher,
                World.Player,
                gX,
                gY,
                halfWidth,
                halfHeight,
                Zoom,
                Color.White,
                layerDepth,
                ownName,
                ownHue,
                ownBar
            );

            if (ShouldDrawGrid())
            {
                DrawGrid(batcher, srcRect, gX, gY, halfWidth, halfHeight, Zoom, layerDepth);
            }

            if (_showCoordinates)
            {
                string text = _playerCoordsText.Player(World.Player.X, World.Player.Y, World.Player.Z, _zoomIndex, _map.Index, _showSextantCoordinates);

                Vector3 hueVector = new(0f, 1f, 1f);

                batcher.DrawString(Fonts.Bold, text, gX + 6, gY + 6, hueVector, layerDepth);
                hueVector = ShaderHueTranslator.GetHueVector(0);
                batcher.DrawString(Fonts.Bold, text, gX + 5, gY + 5, hueVector, layerDepth);
            }

            if (_showMouseCoordinates && _lastMousePosition != null)
            {
                CanvasToWorld(_lastMousePosition.Value.X, _lastMousePosition.Value.Y, out int mouseWorldX, out int mouseWorldY);

                string mouseCoordinateString = _mouseCoordsText.Mouse(mouseWorldX, mouseWorldY, _map.Index, _showSextantCoordinates);

                Vector2 size = Fonts.Regular.MeasureString(mouseCoordinateString);
                int mx = gX + 5;
                int my = gY + Height - (int)Math.Ceiling(size.Y) - 15;

                Vector3 hueVector = new(0f, 1f, 1f);

                batcher.DrawString
                (
                    Fonts.Bold,
                    mouseCoordinateString,
                    mx + 1,
                    my + 1,
                    hueVector,
                    layerDepth
                );

                hueVector = ShaderHueTranslator.GetHueVector(0);

                batcher.DrawString
                (
                    Fonts.Bold,
                    mouseCoordinateString,
                    mx,
                    my,
                    hueVector,
                    layerDepth
                );
            }
        }

        private MapPerson PersonOf(uint serial, Mobile mob, WMapEntity entry) => new MapPerson
        (
            serial == World.Player.Serial,
            mob != null,
            mob != null && mob.Distance <= World.ClientViewRange,
            mob != null && mob.NotorietyFlag == NotorietyFlag.Ally,
            World.Party.Contains(serial),
            entry != null,
            entry != null && entry.IsGuild
        );

        private MapLabelDraws DrawnBy(in MapPerson person) => WorldMapLabelRoles.DrawnBy(_nameStyle, in person, _showPartyMembers, _showMobiles);

        /// <param name="groupHue">The name's hue, or 0 for the notoriety's.</param>
        private void DrawMobile
        (
            UltimaBatcher2D batcher,
            Mobile mobile,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            Color color,
            float layerDepth,
            bool drawName = false,
            ushort groupHue = 0,
            bool drawHpBar = false
        )
        {
            drawHpBar = WorldMapLabelRoles.ShowsBar(_nameStyle, drawHpBar, mobile.HitsMax > 0);
            bool named = drawName && !string.IsNullOrEmpty(mobile.Name);

            DrawLabel
            (
                batcher,
                mobile.X,
                mobile.Y,
                x,
                y,
                width,
                height,
                zoom,
                layerDepth,
                new MapLabel
                (
                    color,
                    mobile == World.Player,
                    named ? mobile.Name : null,
                    !named ? (ushort) 0 : groupHue != 0 ? groupHue : Notoriety.GetHue(mobile.NotorietyFlag),
                    drawHpBar,
                    drawHpBar ? WorldMapLabels.HitsPercent(mobile.Hits, mobile.HitsMax) : 0
                )
            );
        }

        private void DrawLabel
        (
            UltimaBatcher2D batcher,
            int worldX,
            int worldY,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth,
            in MapLabel label
        )
        {
            Point rot = RotatePoint
            (
                worldX - _center.X,
                worldY - _center.Y,
                zoom,
                1,
                _flipMap ? 45f : 0f
            );

            AdjustPosition
            (
                rot.X,
                rot.Y,
                width - 4,
                height - 4,
                out rot.X,
                out rot.Y
            );

            rot.X += x + width;
            rot.Y += y + height;

            var window = new Rectangle(x, y, Width - 8, Height - 8);
            var canvas = new LabelCanvas(batcher, layerDepth, _nameStyle == MapNameStyle.Classic ? null : WorldMapLabelSheet.GetTexture(batcher.Gfx));

            WorldMapLabels.Draw(ref canvas, _nameStyle, WorldMapLabels.ClampAnchor(rot, window), window, in label, _nameSizes);
        }

        private readonly struct LabelCanvas : IMapLabelCanvas
        {
            private readonly UltimaBatcher2D _batcher;
            private readonly float _layerDepth;
            private readonly GfxTexture _sheet;

            public LabelCanvas(UltimaBatcher2D batcher, float layerDepth, GfxTexture sheet)
            {
                _batcher = batcher;
                _layerDepth = layerDepth;
                _sheet = sheet;
            }

            private static SpriteFont Font(MapLabelFont font) => font == MapLabelFont.Bold ? Fonts.Bold : Fonts.Regular;

            public Vector2 Measure(MapLabelFont font, string text) => Font(font).MeasureString(text);

            public void Fill(Color color, Rectangle dest) =>
                _batcher.Draw(SolidColorTextureCache.GetTexture(color), dest, ShaderHueTranslator.GetHueVector(0), _layerDepth);

            public void Sprite(Rectangle source, Rectangle dest, float alpha) =>
                _batcher.Draw(_sheet, dest, source, ShaderHueTranslator.GetHueVector(0, false, alpha), _layerDepth);

            public void Text(MapLabelFont font, string text, int x, int y, Vector3 hue) =>
                _batcher.DrawString(Font(font), text, x, y, hue, _layerDepth);
        }

        private bool DrawMarker
        (
            UltimaBatcher2D batcher,
            WMapMarker marker,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth
        )
        {
            if (marker.MapId != _map.Index)
            {
                return false;
            }

            if (_zoomIndex < marker.ZoomIndex && marker.Color == Color.Transparent)
            {
                return false;
            }

            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);

            int sx = marker.X - _center.X;
            int sy = marker.Y - _center.Y;

            // P-4: most markers of a large set are far off screen; skip them before the projection (the test is conservative:
            // it only drops markers the bounds test below would drop too)
            if (MarkerOutsideView(sx, sy, zoom, width, height, Width - 8, Height - 8))
            {
                return false;
            }

            Point rot = RotatePoint
            (
                sx,
                sy,
                zoom,
                1,
                _flipMap ? 45f : 0f
            );

            rot.X += x + width;
            rot.Y += y + height;

            const int DOT_SIZE_HALF = MARKER_DOT_SIZE >> 1;

            if (!MarkerInView(rot.X, rot.Y, x, y, Width - 8, Height - 8))
            {
                return false;
            }

            bool showMarkerName = _showMarkerNames && !string.IsNullOrEmpty(marker.Name) && _zoomIndex > 5;
            bool drawSingleName = false;

            if (_zoomIndex < marker.ZoomIndex || !_showMarkerIcons || marker.MarkerIcon == null)
            {
                batcher.Draw
                (
                    SolidColorTextureCache.GetTexture(marker.Color),
                    new Rectangle
                    (
                        rot.X - DOT_SIZE_HALF,
                        rot.Y - DOT_SIZE_HALF,
                        MARKER_DOT_SIZE,
                        MARKER_DOT_SIZE
                    ),
                    hueVector,
                    layerDepth
                );

                if (Mouse.Position.X >= rot.X - MARKER_DOT_SIZE && Mouse.Position.X <= rot.X + DOT_SIZE_HALF &&
                    Mouse.Position.Y >= rot.Y - MARKER_DOT_SIZE && Mouse.Position.Y <= rot.Y + DOT_SIZE_HALF)
                {
                    drawSingleName = true;
                }
            }
            else
            {
                batcher.Draw(marker.MarkerIcon, new Vector2(rot.X - (marker.MarkerIcon.Width >> 1), rot.Y - (marker.MarkerIcon.Height >> 1)), hueVector, layerDepth);

                if (!showMarkerName)
                {
                    if (Mouse.Position.X >= rot.X - (marker.MarkerIcon.Width >> 1) &&
                        Mouse.Position.X <= rot.X + (marker.MarkerIcon.Width >> 1) &&
                        Mouse.Position.Y >= rot.Y - (marker.MarkerIcon.Height >> 1) &&
                        Mouse.Position.Y <= rot.Y + (marker.MarkerIcon.Height >> 1))
                    {
                        drawSingleName = true;
                    }
                }
            }

            if (showMarkerName)
            {
                DrawMarkerString(batcher, marker, x, y, width, height, layerDepth);

                drawSingleName = false;
            }

            return drawSingleName;
        }

        private const int MARKER_DOT_SIZE = 4;

        /// <summary>The marker bounds test (gump coordinates of the projected marker against the map area less the dot size).</summary>
        internal static bool MarkerInView(int rotX, int rotY, int x, int y, int innerWidth, int innerHeight) =>
            !(rotX < x || rotX > x + innerWidth - MARKER_DOT_SIZE || rotY < y || rotY > y + innerHeight - MARKER_DOT_SIZE);

        /// <summary>
        /// True only for a marker <see cref="MarkerInView"/> rejects whatever the rotation: the projected offset from the map
        /// centre (halfWidth, halfHeight) must lie within M = the largest of those bounds per axis, so its length is at most
        /// M*sqrt(2) before rounding (+0.71) and the unrotated, truncated offset (|sx|*zoom - 1) is at most 1.5*M + 2. One
        /// more pixel covers float rounding of sx*zoom.
        /// </summary>
        internal static bool MarkerOutsideView(int sx, int sy, float zoom, int halfWidth, int halfHeight, int innerWidth, int innerHeight)
        {
            int m = Math.Max
            (
                Math.Max(halfWidth, innerWidth - MARKER_DOT_SIZE - halfWidth),
                Math.Max(halfHeight, innerHeight - MARKER_DOT_SIZE - halfHeight)
            );

            double limit = 1.5 * m + 3;

            return Math.Abs((double) sx) * zoom > limit || Math.Abs((double) sy) * zoom > limit;
        }

        private void DrawMarkerString(UltimaBatcher2D batcher, WMapMarker marker, int x, int y, int width, int height, float layerDepth)
        {
            int sx = marker.X - _center.X;
            int sy = marker.Y - _center.Y;

            Point rot = RotatePoint
            (
                sx,
                sy,
                Zoom,
                1,
                _flipMap ? 45f : 0f
            );

            rot.X += x + width;
            rot.Y += y + height;

            Vector2 size = _markerFont.MeasureString(marker.Name);

            if (rot.X + size.X / 2 > x + Width - 8)
            {
                rot.X = x + Width - 8 - (int)(size.X / 2);
            }
            else if (rot.X - size.X / 2 < x)
            {
                rot.X = x + (int)(size.X / 2);
            }

            if (rot.Y + size.Y > y + Height)
            {
                rot.Y = y + Height - (int)size.Y;
            }
            else if (rot.Y - size.Y < y)
            {
                rot.Y = y + (int)size.Y;
            }

            int xx = (int)(rot.X - size.X / 2);
            int yy = (int)(rot.Y - size.Y - 5);

            Vector3 hueVector = new Vector3(0f, 1f, 0.5f);

            batcher.Draw
            (
                SolidColorTextureCache.GetTexture(Color.Black),
                new Rectangle
                (
                    xx - 2,
                    yy - 2,
                    (int) (size.X + 4),
                    (int) (size.Y + 4)
                ),
                hueVector,
                layerDepth
            );

            hueVector = new Vector3(0f, 1f, 1f);

            batcher.DrawString
            (
                _markerFont,
                marker.Name,
                xx + 1,
                yy + 1,
                hueVector,
                layerDepth
            );

            hueVector = ShaderHueTranslator.GetHueVector(0);

            batcher.DrawString
            (
                _markerFont,
                marker.Name,
                xx,
                yy,
                hueVector,
                layerDepth
            );
        }

        private void DrawMulti
        (
            UltimaBatcher2D batcher,
            House house,
            int multiX,
            int multiY,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth
        )
        {
            int sx = multiX - _center.X;
            int sy = multiY - _center.Y;
            int sW = Math.Abs(house.Bounds.Width - house.Bounds.X);
            int sH = Math.Abs(house.Bounds.Height - house.Bounds.Y);

            Point rot = RotatePoint
            (
                sx,
                sy,
                zoom,
                1,
                _flipMap ? 45f : 0f
            );


            rot.X += x + width;
            rot.Y += y + height;

            const int DOT_SIZE = 4;

            if (rot.X < x || rot.X > x + Width - 8 - DOT_SIZE || rot.Y < y || rot.Y > y + Height - 8 - DOT_SIZE)
            {
                return;
            }

            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);

            GfxTexture texture = SolidColorTextureCache.GetTexture(Color.DarkGray);

            batcher.Draw
            (
                texture,
                new Rectangle
                (
                    rot.X,
                    rot.Y,
                    (int)(sW * zoom),
                    (int)(sH * zoom)
                ),
                null,
                hueVector,
                _flipMap ? Microsoft.Xna.Framework.MathHelper.ToRadians(45) : 0,
                new Vector2(0.5f, 0.5f),
                SpriteEffects.None,
                layerDepth
            );
        }

        private Vector2 WorldPointToGumpPoint(int wpx, int wpy, int x, int y, int width, int height, float zoom)
        {
            int sx = wpx - _center.X;
            int sy = wpy - _center.Y;

            Point rot = RotatePoint
            (
                sx,
                sy,
                zoom,
                1,
                _flipMap ? 45f : 0f
            );

            /* N.B. You don't want AdjustPosition() here if you want to draw rects
             * that extend beyond the gump's viewport without distoring them. */

            rot.X += x + width;
            rot.Y += y + height;

            return new Vector2(rot.X, rot.Y);
        }

        private void DrawZone
        (
            UltimaBatcher2D batcher,
            Zone zone,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth
        )
        {
            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);
            GfxTexture texture = SolidColorTextureCache.GetTexture(zone.Color);

            for (int i = 0, j = 1; i < zone.Vertices.Count; i++, j++)
            {
                if (j >= zone.Vertices.Count) j = 0;

                Vector2 start = WorldPointToGumpPoint(zone.Vertices[i].X, zone.Vertices[i].Y, x, y, width, height, zoom);
                Vector2 end = WorldPointToGumpPoint(zone.Vertices[j].X, zone.Vertices[j].Y, x, y, width, height, zoom);

                batcher.DrawLine(texture, start, end, hueVector, 1, layerDepth);
            }
        }

        private void DrawGrid
        (
            UltimaBatcher2D batcher,
            Rectangle srcRect,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth
        )
        {
            const int GRID_SKIP = 8;
            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);
            GfxTexture colorTexture = SolidColorTextureCache.GetTexture(_semiTransparentWhiteForGrid);

            batcher.SetBlendState(GfxBlend.Additive);

            for (int worldY = (srcRect.Y / GRID_SKIP) * GRID_SKIP; worldY < srcRect.Y + srcRect.Height; worldY += GRID_SKIP)
            {
                Vector2 start = WorldPointToGumpPoint(srcRect.X, worldY, x, y, width, height, zoom);
                Vector2 end = WorldPointToGumpPoint(srcRect.X + srcRect.Width, worldY, x, y, width, height, zoom);

                batcher.DrawLine(colorTexture, start, end, hueVector, 1, layerDepth);
            }

            for (int worldX = (srcRect.X / GRID_SKIP) * GRID_SKIP; worldX < srcRect.X + srcRect.Width; worldX += GRID_SKIP)
            {
                Vector2 start = WorldPointToGumpPoint(worldX, srcRect.Y, x, y, width, height, zoom);
                Vector2 end = WorldPointToGumpPoint(worldX, srcRect.Y + srcRect.Height, x, y, width, height, zoom);

                batcher.DrawLine(colorTexture, start, end, hueVector, 1, layerDepth);
            }

            batcher.SetBlendState(GfxBlend.AlphaBlend);
        }

        private void DrawWMEntity
        (
            UltimaBatcher2D batcher,
            WMapEntity entity,
            int x,
            int y,
            int width,
            int height,
            float zoom,
            float layerDepth,
            bool guild
        )
        {
            ushort uohue;
            Color color;

            if (guild)
            {
                uohue = WorldMapLabelRoles.GUILD_HUE;
                color = Color.LimeGreen;
            }
            else
            {
                uohue = WorldMapLabelRoles.PARTY_HUE;
                color = Color.Yellow;
            }

            if (entity.Map != _map.Index)
            {
                uohue = 992;
                color = Color.DarkGray;
            }

            int health = entity.Health;

            DrawLabel
            (
                batcher,
                entity.X,
                entity.Y,
                x,
                y,
                width,
                height,
                zoom,
                layerDepth,
                new MapLabel
                (
                    color,
                    false,
                    _showGroupName ? entity.Name ?? ResGumps.OutOfRange : null,
                    uohue,
                    WorldMapLabelRoles.ShowsBar(_nameStyle, _showGroupBar, health != WMapEntity.HEALTH_UNKNOWN),
                    _nameStyle == MapNameStyle.Classic ? entity.HP : health
                )
            );
        }
    }
}
