#if CUO_DEVTOOLS
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private sealed partial class CotShadowCheck
        {
            private readonly HashSet<(int X, int Y, int Z, ushort Graphic)> _foliageOverlap = new();

            private void CollectReferenceFoliage(GameScene scene)
            {
                _foliageOverlap.Clear();
                var player = scene._world.Player;
                var profile = ProfileManager.CurrentProfile;
                foreach (var chunk in scene._visibleChunks)
                for (int x = 0; x < 8; x++)
                for (int y = 0; y < 8; y++)
                for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                {
                    if (obj is not (Static or Multi) || obj.IsDestroyed || !obj.AllowedToDraw || obj.Z >= scene._maxZ) continue;
                    ref StaticTiles data = ref (obj is Static st ? ref st.ItemData : ref ((Multi)obj).ItemData);
                    if (!data.IsFoliage || data.IsInternal || !IsFoliageVisibleAtSeason(ref data, scene._world.Season)) continue;
                    bool vegetation = obj is Static stat ? stat.IsVegetation : ((Multi)obj).IsVegetation;
                    if (!StaticLikeOptionsVisible(obj is Multi, data.IsMultiMovable, true, vegetation,
                        profile.TreeToStumps, profile.HideVegetation)) continue;
                    int sx = (obj.X - obj.Y) * 22 - scene._offset.X - 22;
                    int sy = (obj.X + obj.Y) * 22 - obj.Z * 4 - scene._offset.Y - 22;
                    int maxZ = obj.PriorityZ;
                    CalculateObjectHeight(ref maxZ, ref data);
                    if (sx < scene._minPixel.X || sx > scene._maxPixel.X || sy < scene._minPixel.Y || sy > scene._maxPixel.Y
                        || maxZ > GPU_WALK_MAX_Z) continue;
                    bool behind = player.X <= obj.X && player.Y <= obj.Y
                        || player.Y <= obj.Y && player.X <= obj.X + 1
                        || player.X <= obj.X && player.Y <= obj.Y + 1;
                    if (!behind) continue;
                    Rectangle art = Client.Game.UO.Arts.GetRealArtBounds(obj.Graphic);
                    art.X += sx - (art.Width >> 1);
                    art.Y += sy - art.Height;
                    Rectangle p = scene._rectanglePlayer;
                    if (art.Left >= p.Right || p.Left >= art.Right || art.Top >= p.Bottom || p.Top >= art.Bottom) continue;
                    _foliageOverlap.Add((obj.X, obj.Y, obj.Z, obj.Graphic));
                    // A tree union fades every matching piece when any admitted member overlaps the player.
                    foreach (var union in _treeInfos)
                    {
                        if (obj.Graphic < union.Start || obj.Graphic > union.End) continue;
                        int offset = obj.Graphic - union.Start;
                        for (int graphic = union.Start; graphic <= union.End; graphic++)
                        {
                            int delta = graphic - union.Start - offset;
                            _foliageOverlap.Add((obj.X + delta, obj.Y - delta, obj.Z, (ushort)graphic));
                        }
                        break;
                    }
                }
            }
        }
    }
}
#endif
