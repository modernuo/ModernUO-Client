// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    // 0: reusable; 1: structural exclusion; 2: retry after ordinary preparation.
    internal static class ChunkItemRules
    {
        public static int Reason(Item item, ref StaticTiles data, int maxZ, int maxGroundZ, bool hideRoofs,
            int walkMaxZ, Item selectedContainer)
        {
            if (data.IsInternal || data.IsFoliage || data.IsAnimated || data.IsTranslucent ||
                global::ClassicUO.Game.Data.ItemVisualRules.HasPresentation(item))
            {
                return 1;
            }

            if (item.Z >= maxZ || item.Z > maxGroundZ || hideRoofs && data.IsRoof)
            {
                return 1;
            }

            int maxObjectZ = item.PriorityZ;
            GameScene.CalculateObjectHeight(ref maxObjectZ, ref data);

            if (maxObjectZ > walkMaxZ)
            {
                return 1;
            }

            // the container a gump drag hovers is extracted with the highlight hue: never bake it, try again later
            if (item.AlphaHue != 0xFF || ItemOffsets.Read(item) != Vector3.Zero || item.ObjectHandlesStatus != ObjectHandlesStatus.NONE ||
                item.TextContainer != null && !item.TextContainer.IsEmpty || ReferenceEquals(item, selectedContainer))
            {
                return 2;
            }

            return 0;
        }

        public static int LegacyReason(Item item, Chunk chunk, ref StaticTiles data, int maxZ, int maxGroundZ,
            bool hideRoofs, int walkMaxZ, GameObject selected, Item selectedContainer, bool placementPreview = false)
        {
            if (item == null || item.IsCorpse || item.IsMulti || item.IsDestroyed || !item.AllowedToDraw ||
                !item.OnGround || !ReferenceEquals(item.TileChunk, chunk) || placementPreview)
            {
                return 1;
            }

            int reason = Reason(item, ref data, maxZ, maxGroundZ, hideRoofs, walkMaxZ, selectedContainer);
            return reason != 0 ? reason : item.AlphaSnap || ReferenceEquals(item, selected) ? 2 : 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Signature(Item item, bool rangeOn, int viewRange, out ulong a, out ulong b)
        {
            // T9 S6/S9: Amount, Flags, Graphic and Hue are record-only: one record lookup and row for all four (none: the
            // getters' record-less values)
            ulong graphic, hue, amount = 0, flags = 0;

            if (item.TryRecord(out Friflo.Engine.ECS.Entity rec))
            {
                ClassicUO.Ecs.EcsRow row = ClassicUO.Ecs.EcsRead.Row(rec);
                graphic = row.Get<ClassicUO.Ecs.Graphic>().Value;
                hue = row.Get<ClassicUO.Ecs.Hue>().Value;
                amount = row.Get<ClassicUO.Ecs.ItemData>().Amount;
                flags = row.Get<ClassicUO.Ecs.Flags>().Value;
            }
            else
            {
                graphic = item.Graphic;
                hue = item.Hue;
            }

            a = graphic | hue << 16 | amount << 32 | flags << 48 | (ulong)item.AlphaHue << 56;

            ulong state = (item.AllowedToDraw ? 1UL : 0) | (item.IsDestroyed ? 2UL : 0) | (item.TextContainer != null && !item.TextContainer.IsEmpty ? 4UL : 0) |
                          (item.ObjectHandlesStatus != ObjectHandlesStatus.NONE ? 8UL : 0) | (ItemOffsets.Read(item) != Vector3.Zero ? 16UL : 0) |
                          (rangeOn && item.Distance > viewRange ? 32UL : 0) |
                          (global::ClassicUO.Game.Data.RenderFactResolver.Current.Enabled ? 64UL : 0);
            b = item.X | (ulong)item.Y << 16 | (ulong)(byte)item.Z << 32 | (ulong)(ushort)item.PriorityZ << 40 | state << 56;
        }
    }
}
