#if CUO_DEVTOOLS
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private void CollectReferenceFoliage(GameScene scene)
            {
                var player = scene._world.Player;
                foreach (var obj in _referenceFoliage)
                {
                    var history = _old[obj];
                    if (history.FoliageStamp == scene.FoliageIndex) continue;
                    history.FoliageStamp = 0;
                    _old[obj] = history;
                    int sx = (obj.X - obj.Y) * 22 - scene._offset.X - 22;
                    int sy = (obj.X + obj.Y) * 22 - obj.Z * 4 - scene._offset.Y - 22;
                    bool behind = player.X <= obj.X && player.Y <= obj.Y
                        || player.Y <= obj.Y && player.X <= obj.X + 1
                        || player.X <= obj.X && player.Y <= obj.Y + 1;
                    if (!behind) continue;
                    Rectangle art = Client.Game.UO.Arts.GetRealArtBounds(obj.Graphic);
                    art.X += sx - (art.Width >> 1);
                    art.Y += sy - art.Height;
                    Rectangle p = scene._rectanglePlayer;
                    if (art.Left >= p.Right || p.Left >= art.Right || art.Top >= p.Bottom || p.Top >= art.Bottom) continue;
                    history.FoliageStamp = scene.FoliageIndex;
                    _old[obj] = history;
                    // A tree union fades every matching piece when any admitted member overlaps the player.
                    foreach (var union in _treeInfos)
                    {
                        if (obj.Graphic < union.Start || obj.Graphic > union.End) continue;
                        int offset = obj.Graphic - union.Start;
                        for (int graphic = union.Start; graphic <= union.End; graphic++)
                        {
                            int delta = graphic - union.Start - offset;
                            var piece = scene._world.Map.OpenTile(obj.X + delta, obj.Y - delta, true, out var reader);
                            for (; piece != null; piece = reader.Next())
                            {
                                if (piece.Z != obj.Z || piece.Graphic != graphic) continue;
                                if (!_old.TryGetValue(piece, out var h) || h.Incarnation != piece.Incarnation)
                                {
                                    if (h.Id != 0) _names.Remove(h.Id);
                                    h = new History { Incarnation = piece.Incarnation };
                                    if (piece is Land or Item { IsMulti: true }) h.Opacity.OldAlpha = h.Opacity.FadeAlpha = h.Opacity.Opacity = 255;
                                }
                                h.FoliageStamp = scene.FoliageIndex;
                                h.Last = scene._drawFrame;
                                _old[piece] = h;
                            }
                        }
                        break;
                    }
                }
            }
        }
    }
}
#endif
