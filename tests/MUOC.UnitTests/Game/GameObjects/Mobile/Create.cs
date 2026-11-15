// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using MUOC.Game;
using Xunit;

namespace MUOC.UnitTests.Game.GameObjects.Mobile
{
    public class Create
    {
        [Fact]
        public void Create_Returns_Mobile_Instance()
        {
            var world = new World();
            Assert.IsType<MUOC.Game.GameObjects.Mobile>( MUOC.Game.GameObjects.Mobile.Create(world, 0));
            world.Clear();
        }
    }
}
