using System;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Game.Map;

namespace MUOC.Game.Scenes
{
    /// <summary>
    /// stable_tie_order: objects of equal depth are drawn in an order that follows from the objects alone, in both renderers.
    /// Without it two things change the picture while the scene stays the same:
    /// <list type="bullet">
    /// <item>An effect anywhere in the view changed the rule for see-through sprites against opaque ones: the GPU renderer let
    /// them win an equal depth only in such a frame (<see cref="GpuWorldRenderer.LateOpaqueFirst"/>), and Compatibility drew the
    /// opaque bodies of its transparent list first only then. With the switch on both do it in every frame.</item>
    /// <item>Items of one tile with equal PriorityZ were ordered by their arrival, which the server's sending order and every
    /// walk out of range and back changes. With the switch on floor pieces come first (<see cref="IsFloor"/>), then the other
    /// flat background pieces (symbols, rugs), each by serial, then everything else by arrival as before, so the item dropped
    /// last still lies on top.</item>
    /// </list>
    /// The item order is part of the stamp given at insertion (<see cref="Stamp"/>): an item placed before the switch was
    /// changed keeps its old one until it is placed again.
    /// Switch <c>stable_tie_order</c> (default off); <c>MUOC_STABLE_TIE_ORDER=1|0</c> overrides it, and
    /// <c>MUOC_TILE_ORDER_CHECK</c> counts the tiles whose flat items lie in another order ("flat ties").
    /// </summary>
    internal static class StableTieOrder
    {
        /// <summary>Tests: the switch (null: the setting).</summary>
        internal static bool? OverrideForTests;

#if MUOC_DEVTOOLS
        private static readonly bool? s_env = Environment.GetEnvironmentVariable("MUOC_STABLE_TIE_ORDER") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#endif

        public static bool On
        {
            get
            {
                if (OverrideForTests.HasValue)
                {
                    return OverrideForTests.Value;
                }

#if MUOC_DEVTOOLS
                if (s_env.HasValue)
                {
                    return s_env.Value;
                }
#endif
                return Settings.GlobalSettings != null && Settings.GlobalSettings.StableTieOrder;
            }
        }

        // the stamp's top bits; 0 is a plain arrival stamp (land, statics, multis, and every object with the switch off)
        private const int ClassShift = 61;
        private const ulong Floor = 1UL << ClassShift, Flat = 2UL << ClassShift, Other = 3UL << ClassShift;

        /// <summary>A piece made to be stood on: Background, Surface and NoShoot. Symbols, most rugs and blood lack NoShoot.</summary>
        internal static bool IsFloor(in StaticTiles data)
        {
            const TileFlag flags = TileFlag.Background | TileFlag.Surface | TileFlag.NoShoot;

            return (data.Flags & flags) == flags;
        }

        /// <summary>The <see cref="GameObject.TileSeq"/> for an object placed now as number <paramref name="arrival"/>.</summary>
        internal static ulong Stamp(GameObject obj, ulong arrival)
        {
            if (!On || !DynamicTileIndex.Holds(obj))
            {
                return arrival;
            }

            ulong flat = FlatStamp(obj);

            return flat != 0 ? flat : Other | arrival;
        }

        /// <summary>The stamp of a floor or another flat background item, which does not depend on its arrival; else 0.</summary>
        internal static ulong FlatStamp(GameObject obj)
        {
            if (obj is not Item { IsCorpse: false, IsMulti: false } item || item.Graphic >= Chunk.StaticTileData.Length)
            {
                return 0;
            }

            ref readonly StaticTiles data = ref Chunk.StaticTileData[item.Graphic];

            return IsFloor(in data) ? Floor | item.Serial
                : data.IsBackground && data.Height == 0 ? Flat | item.Serial
                : 0;
        }
    }
}
