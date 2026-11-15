// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Utility.QueuedPool
{
    public class Constructor
    {
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(16)]
        [InlineData(32)]
        public void Constructor_MaxSize_Should_Populate_Items(int input)
        {
            var objectPool = new MUOC.Utility.QueuedPool<DummyItem>(input);
            objectPool.MaxSize.Should().Be(input);
        }
    }
}