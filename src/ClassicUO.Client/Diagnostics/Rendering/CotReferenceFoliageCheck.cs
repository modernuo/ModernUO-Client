#if CUO_DEVTOOLS
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private static bool IsReferenceGroupFoliage(GameScene scene, GameObject seed)
            {
                var index=scene._world.Map?.RenderGroups;
                if(Settings.GlobalSettings?.RenderMetadata != true || index==null || !index.TryResolveObject(seed,out var binding) || binding.Facts.Role!=RenderGroupRole.Foliage) return false;
                foreach(var row in index.Members(binding.Group.Id)) if(!index.IsBlockValid(row.Key.Block)) return false;
                return true;
            }

            private bool CollectReferenceGroupFoliage(GameScene scene, GameObject seed)
            {
                var index = scene._world.Map.RenderGroups;
                if (Settings.GlobalSettings?.RenderMetadata != true || index == null || !index.TryResolveObject(seed,out var binding) || binding.Facts.Role != RenderGroupRole.Foliage) return false;
                // Independent directory traversal and prequeue histories, never production FoliageIndex/queue output.
                foreach (var row in index.Members(binding.Group.Id))
                    if (row.Group == binding.Group.Id && !index.IsBlockValid(row.Key.Block)) return false;
                foreach (var row in index.Members(binding.Group.Id))
                {
                    if (row.Group != binding.Group.Id || row.Template != binding.Template || !index.IsBlockActive(row.Key.Block)) continue;
                    var template = index.CheckCatalog.Find(row.Template);
                    if (template.Members[row.Member].Role != RenderGroupRole.Foliage ||
                        !index.TryGetObject(row.Key,out var instance) || instance is not GameObject piece) continue;
                    if (!_old.TryGetValue(piece,out var history) || history.Incarnation != piece.Incarnation)
                    {
                        if (history.Id != 0) _names.Remove(history.Id);
                        history = new History { Incarnation = piece.Incarnation };
                        if (piece is Land or Item { IsMulti: true }) history.Opacity.OldAlpha = history.Opacity.FadeAlpha = history.Opacity.Opacity = 255;
                    }
                    history.FoliageStamp = scene.FoliageIndex;
                    history.Last = scene._drawFrame;
                    _old[piece] = history;
                }
                return true;
            }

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
                    if (CollectReferenceGroupFoliage(scene,obj)) continue;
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
