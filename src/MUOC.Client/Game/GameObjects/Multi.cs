// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.Data;
using MUOC.Game.Managers;
using MUOC.Assets;
using MUOC.Utility;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    internal sealed partial class Multi : TileListObject
    {
        //private static readonly QueuedPool<Multi> _pool = new QueuedPool<Multi>
        //(
        //    Constants.PREDICTABLE_MULTIS,
        //    m =>
        //    {
        //        m.IsDestroyed = false;
        //        m.AlphaHue = 0;
        //        m.FoliageIndex = 0;
        //        m.IsHousePreview = false;
        //        m.MultiOffsetX = m.MultiOffsetY = m.MultiOffsetZ = 0;
        //        m.IsCustom = false;
        //        m.State = 0;
        //        m.IsMovable = false;
        //        m.Offset = Vector3.Zero;
        //    }
        //);
        private ushort _originalGraphic;
        internal ushort OriginalGraphic => _originalGraphic;
#if MUOC_DEVTOOLS
        internal bool CotCreationCapabilityForCheck;
#endif


        public string Name => ItemData.Name;

        public ref StaticTiles ItemData => ref Client.Game.UO.FileManager.TileData.StaticData[Graphic];
        public bool IsCustom;
        public bool IsVegetation;
        public int MultiOffsetX;
        public int MultiOffsetY;
        public int MultiOffsetZ;
        public bool IsMovable;

        /// <summary>A boat component's offset while its boat steps (WorldWriter.FollowBoatComponents); components are not
        /// world objects, so it stays on the object (T9 S7 moved it here from GameObject).</summary>
        public Vector3 Offset;
        public CUSTOM_HOUSE_MULTI_OBJECT_FLAGS State = 0;


        public Multi(World world) : base(world) { }

        public static Multi Create(World world, ushort graphic) => Create(world, graphic, PlayerIsGargoyle(world));

        /// <summary><see cref="Create(World, ushort)"/> with the player's race read once by the caller (Item's multi
        /// build creates every component in one pass).</summary>
        public static Multi Create(World world, ushort graphic, bool playerIsGargoyle)
        {
            Multi m = new Multi(world); // _pool.GetOne();
            m.Graphic = m._originalGraphic = graphic;
            m.UpdateGraphicBySeason(playerIsGargoyle); // also sets AllowedToDraw for the swapped graphic

            if (m.ItemData.Height > 5 || m.ItemData.Height == 0)
            {
                m._canBeTransparent = 1;
            }
            else if (m.ItemData.IsRoof || m.ItemData.IsSurface && m.ItemData.IsBackground || m.ItemData.IsWall)
            {
                m._canBeTransparent = 1;
            }
            else if (m.ItemData.Height == 5 && m.ItemData.IsSurface && !m.ItemData.IsBackground)
            {
                m._canBeTransparent = 1;
            }
            else
            {
                m._canBeTransparent = 0;
            }

#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderRoofMetadataCheck.CaptureCreation(m);
#endif
            return m;
        }

        public override void UpdateGraphicBySeason() => UpdateGraphicBySeason(PlayerIsGargoyle(World));

        private void UpdateGraphicBySeason(bool playerIsGargoyle)
        {
            Graphic = SeasonManager.GetSeasonGraphic(World.SeasonArt, _originalGraphic);
            AllowedToDraw = CanBeDrawn(Graphic, playerIsGargoyle); // the swapped graphic's draw flags, like Static.UpdateGraphicBySeason
            AllowedToDraw &= SeasonManager.IsVisible(Uo.Pack.GraphicKind.Static, _originalGraphic, World.SeasonArt, true);
            IsVegetation = StaticFilters.IsVegetation(_originalGraphic, Graphic);

            if (TileChunk != null || PendingBlock >= 0)
            {
                RequestFirstSightArt(); // a season change on a placed component: the new graphic
            }
        }

        // house and boat components are built from the multi data after their chunk was: request their art when placed
        protected override void RequestFirstSightArt()
        {
            global::MUOC.Game.Map.FirstSightArt.RequestPlaced(Graphic);
        }

        public override void Destroy()
        {
            if (IsDestroyed)
            {
                return;
            }

            base.Destroy();
            //_pool.ReturnOne(this);
        }
    }
}
