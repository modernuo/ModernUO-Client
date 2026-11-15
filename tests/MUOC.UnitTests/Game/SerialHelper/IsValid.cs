// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Game.SerialHelper
{
    public class IsValid
    {
        [Theory]
        [InlineData(1)]
        [InlineData(0x1FFFFFFF)]
        [InlineData(0x7FFFFFFF)]
        public void IsValid_Serial_Should_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsValid(serial)
                .Should()
                .BeTrue();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(0x80000000)]
        public void IsValid_Serial_Should_Not_Be_Legal(uint serial)
        {
            MUOC.Game.SerialHelper.IsValid(serial)
                .Should()
                .BeFalse();
        }
    }
}