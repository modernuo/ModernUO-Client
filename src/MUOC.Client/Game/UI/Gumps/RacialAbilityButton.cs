// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System.Xml;
using MUOC.Game.Data;
using MUOC.Game.Managers;
using MUOC.Game.UI.Controls;
using MUOC.Input;
using MUOC.Assets;
using MUOC.Network;

namespace MUOC.Game.UI.Gumps
{
    internal class RacialAbilityButton : Gump
    {
        public RacialAbilityButton(World world, ushort graphic) : this(world)
        {
            LocalSerial = (uint) (7000 + graphic);

            UIManager.GetGump<RacialAbilityButton>(LocalSerial)?.Dispose();

            Graphic = graphic;
            BuildGump();
        }

        public RacialAbilityButton(World world) : base(world, 0, 0)
        {
            CanMove = true;
            CanCloseWithRightClick = true;
        }

        public override GumpType GumpType => GumpType.RacialButton;
        public ushort Graphic;


        private void BuildGump()
        {
            GumpPic pic = new GumpPic(0, 0, Graphic, 0);
            Add(pic);
            pic.SetTooltip(Client.Game.UO.FileManager.Clilocs.GetString(1112198 + (Graphic - 0x5DD0)), 200);
        }

        protected override bool OnMouseDoubleClick(int x, int y, MouseButtonType button)
        {
            if (Graphic == 0x5DDA && World.Player.Race == RaceType.GARGOYLE)
            {
                NetClient.Socket.Send_ToggleGargoyleFlying();

                return true;
            }

            return base.OnMouseDoubleClick(x, y, button);
        }

        public override void Save(XmlTextWriter writer)
        {
            base.Save(writer);
            writer.WriteAttributeString("graphic", Graphic.ToString());
        }

        public override void Restore(XmlElement xml)
        {
            base.Restore(xml);
            Graphic = ushort.Parse(xml.GetAttribute("graphic"));
            BuildGump();
        }
    }
}