// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Game.SerialHelper
{
    public class IsMobile
    {
        [Theory]
        [InlineData(1)]
        [InlineData(0x1FFFFFFF)]
        [InlineData(0x3FFFFFFF)]
        public void IsValid_Serial_Should_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsMobile(serial)
                .Should()
                .BeTrue();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0x40000000)]
        [InlineData(0x80000000)]
        public void IsValid_Serial_Should_Not_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsMobile(serial)
                .Should()
                .BeFalse();
        }
    }
}