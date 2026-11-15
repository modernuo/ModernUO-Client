// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Game.SerialHelper
{
    public class IsItem
    {
        [Theory]
        [InlineData(0x40000001)]
        [InlineData(0x7FFFFFFF)]
        public void IsItem_Serial_Should_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsItem(serial)
                .Should()
                .BeTrue();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0x3FFFFFFF)]
        [InlineData(0x80000000)]
        public void IsItem_Serial_Should_Not_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsItem(serial)
                .Should()
                .BeFalse();
        }
    }
}