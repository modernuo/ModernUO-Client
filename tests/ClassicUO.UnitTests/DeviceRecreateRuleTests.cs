// SPDX-License-Identifier: BSD-2-Clause

using System;
using Xunit;

namespace ClassicUO.UnitTests
{
    /// <summary>device_recreate: when a new device is tried. The host's part is in Graphics/DeviceRecreateTests.</summary>
    public sealed class DeviceRecreateRuleTests
    {
        private readonly DeviceRecreateRule _rule = new();

        private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

        private bool Try(double at, bool made = true)
        {
            if (!_rule.Due(At(at))) return false;
            _rule.Tried(At(at), made);

            return true;
        }

        [Fact]
        public void AFirstLoss_IsTriedAtOnce_WithTheSameDriver()
        {
            Assert.False(_rule.WasUsed);
            Assert.True(_rule.Due(At(1))); // also soon after the start
            Assert.False(_rule.TakesOtherDriver);
        }

        [Fact]
        public void ThreeNewDevicesInAMinute_ThenOneEveryThirtySeconds()
        {
            Assert.True(Try(100));
            Assert.True(Try(115));
            Assert.True(Try(130));
            Assert.False(Try(131));
            Assert.False(Try(159.9));
            Assert.True(Try(160)); // 30 s after the last
            Assert.False(Try(170)); // 115, 130 and 160
            Assert.True(Try(175)); // the one of 115 is a minute ago
        }

        [Fact]
        public void NoNewDevice_KeepsSurviving_AndTriesAgainLater()
        {
            Assert.True(Try(100, false));

            for (double at = 100.1; at < 130; at += 0.1)
            {
                Assert.False(Try(at));
            }

            Assert.True(Try(130, false));
            Assert.False(Try(159));
            Assert.True(Try(160));
            Assert.True(Try(200)); // tries that failed are no devices
        }

        [Theory]
        [InlineData(9.9, true)]
        [InlineData(10, false)]
        public void ASecondLossSoonAfter_TriesTheOtherDriver(double after, bool other)
        {
            Assert.True(Try(100));
            Assert.True(_rule.Due(At(100 + after)));
            Assert.Equal(other, _rule.TakesOtherDriver);
            Assert.True(_rule.Due(At(150))); // it is the time of the loss that counts
            Assert.Equal(other, _rule.TakesOtherDriver);
            _rule.Tried(At(150), false);
            Assert.True(_rule.Due(At(180)));
            Assert.False(_rule.TakesOtherDriver); // the host has changed the two already
        }
    }
}
