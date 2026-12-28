// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ClassicUO.UnitTests
{
    /// <summary>device_recreate: when a new device is tried. The host's part is in Graphics/DeviceRecreateTests.</summary>
    public sealed class DeviceRecreateRuleTests
    {
        private readonly DeviceRecreateRule _rule;
        private double _now;

        public DeviceRecreateRuleTests() => _rule = new DeviceRecreateRule(() => TimeSpan.FromSeconds(_now));

        private bool Due(double at)
        {
            _now = at;
            _rule.NoteLoss();

            return _rule.Due;
        }

        // devices: that the driver made in this try; the last one is kept or refused
        private bool Try(double at, bool succeeds = true, int devices = 1)
        {
            if (!Due(at)) return false;
            for (int i = 0; i < devices; i++) _rule.DeviceMade();
            _rule.Tried(succeeds);

            return true;
        }

        [Fact]
        public void AFirstLoss_IsTriedAtOnce_WithTheSameDriver()
        {
            Assert.True(Due(1)); // also soon after the start
            Assert.False(_rule.TakesOtherDriver);
        }

        [Fact]
        public void EachLoss_IsNotedOnce()
        {
            Assert.True(_rule.NoteLoss());
            Assert.False(_rule.NoteLoss());
            _rule.Tried(false);
            Assert.False(_rule.NoteLoss());
            _rule.Tried(true);
            Assert.True(_rule.NoteLoss());
        }

        // the later of 30 s after the last try and the end of the limit
        [Theory]
        [InlineData(111, 122, 160)]
        [InlineData(150, 159, 189)]
        public void ThreeNewDevicesInAnyMinute(double second, double third, double fourth)
        {
            Assert.True(Try(100));
            Assert.True(Try(second));
            Assert.True(Try(third));
            Assert.False(Try(third + 0.5));
            Assert.False(Try(fourth - 0.1));
            Assert.True(Try(fourth));
        }

        // the first of the three is a minute old at the loss
        [Fact]
        public void TheWaitOfAReachedLimit_IsNotMadeShorterByALaterLoss()
        {
            Assert.True(Try(100));
            Assert.True(Try(150));
            Assert.True(Try(159));
            Assert.False(Try(161));
            Assert.False(Try(188.9));
            Assert.True(Try(189));
        }

        // made at 159 and finished at 160.5, when the first of the three is over a minute old
        [Fact]
        public void TheLimit_CountsFromTheMakingOfADevice_NotFromTheEndOfTheTry()
        {
            Assert.True(Try(100));
            Assert.True(Try(150));
            Assert.True(Due(159));
            _rule.DeviceMade();
            _now = 160.5;
            _rule.Tried(true);
            Assert.False(Due(161));
            Assert.False(Due(188.9));
            Assert.True(Due(189));
        }

        // never more than three in a minute, however the losses and the refusals come
        [Theory]
        [InlineData(1, true)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        [InlineData(2, false)]
        public void TheLimit_CountsTheRefusedDevicesToo(int devices, bool succeeds)
        {
            var made = new List<double>();

            for (double at = 100; at < 400 && !_rule.GivenUp; at += 0.5)
            {
                if (!Due(at)) continue;

                for (int i = 0; i < devices && _rule.MayMake; i++)
                {
                    _rule.DeviceMade();
                    made.Add(at);
                    Assert.True(made.Count(m => m > at - 60) <= 3);
                }

                _rule.Tried(succeeds);
            }

            Assert.Equal(8, made.Count);
        }

        [Fact]
        public void AFailedTry_WaitsThirtySeconds()
        {
            Assert.True(Try(100, false, 0));

            for (double at = 100.1; at < 130; at += 0.1)
            {
                Assert.False(Try(at));
            }

            Assert.True(Try(130, false, 0));
            Assert.False(Try(159));
            Assert.True(Try(160));
            Assert.True(Try(200)); // tries without a device do not count
        }

        [Fact]
        public void EightDevicesInAll()
        {
            for (int i = 1; i <= 8; i++)
            {
                Assert.False(_rule.GivenUp);
                Assert.True(Try(i * 100, i != 4)); // one of them was refused
            }

            Assert.True(_rule.GivenUp);
            Assert.False(_rule.MayMake);
            Assert.False(Try(10_000));
        }

        [Theory]
        [InlineData(9.9, true)]
        [InlineData(10, false)]
        public void ASecondLossSoonAfter_TriesTheOtherDriver(double after, bool other)
        {
            Assert.True(Try(100));
            Assert.True(Due(100 + after));
            Assert.Equal(other, _rule.TakesOtherDriver);
            Assert.True(Due(150)); // it is the time of the loss that counts
            Assert.Equal(other, _rule.TakesOtherDriver);
        }

        // the limit may have kept the other driver out of the try that failed
        [Fact]
        public void AfterAFailedTry_TheOtherDriverIsFirst()
        {
            Assert.True(Try(100, false));
            Assert.True(Due(130));
            Assert.True(_rule.TakesOtherDriver);
            Assert.True(Try(130));
            Assert.True(Due(200));
            Assert.False(_rule.TakesOtherDriver);
        }
    }
}
