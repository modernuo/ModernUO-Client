// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

// The stamp membership in EffectMobileFrame replaced a linear scan over Mobiles in AddMobile and
// IsPrepared. These tests replay AddMobile's control flow (skip a member, skip an invalid mobile,
// else append) against the old scan on random crowds with duplicates.
[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileFrameMembershipTests
{
    private static Mobile NewMobile() => (Mobile)RuntimeHelpers.GetUninitializedObject(typeof(Mobile));

    private static bool OldScan(List<Mobile> list, Mobile mobile)
    {
        foreach (var seen in list) if (ReferenceEquals(seen, mobile)) return true;
        return false;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1234)]
    public void StampMembershipMatchesOldScanOnRandomCrowds(int seed)
    {
        var previous = EffectMobileFrame.Current;
        try
        {
            var rng = new Random(seed);
            var pool = new Mobile[400];
            for (int i = 0; i < pool.Length; i++) pool[i] = NewMobile();
            var frame = new EffectMobileFrame();
            var expected = new List<Mobile>();
            for (int round = 0; round < 25; round++)
            {
                frame.Begin(round % 2 == 0, 0);
                expected.Clear();
                int crowd = rng.Next(0, pool.Length);
                int candidates = crowd + rng.Next(0, crowd + 1);
                for (int c = 0; c < candidates; c++)
                {
                    var mobile = pool[rng.Next(0, crowd + 1) % pool.Length];
                    bool valid = rng.Next(0, 8) != 0;
                    bool member = OldScan(expected, mobile);
                    Assert.Equal(member, frame.Contains(mobile));
                    Assert.Equal(member, frame.IsPrepared(mobile));
                    if (member || !valid) continue;
                    expected.Add(mobile);
                    frame.Track(mobile);
                }
                Assert.Equal(expected.ToArray(), frame.Mobiles.ToArray());
                foreach (var mobile in pool)
                    Assert.Equal(OldScan(expected, mobile), frame.IsPrepared(mobile));
                if (rng.Next(0, 2) == 0)
                {
                    EffectMobileFrame.End();
                    foreach (var mobile in pool)
                    {
                        Assert.False(frame.Contains(mobile));
                        Assert.False(frame.IsPrepared(mobile));
                    }
                }
            }
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileFrame.Current = previous;
        }
    }

    [Fact]
    public void NeverTrackedMobileIsNotAMemberOfAFreshFrame()
    {
        var frame = new EffectMobileFrame();
        Assert.False(frame.Contains(NewMobile()));
    }

    [Fact]
    public void MembershipIsPerFrameAndRenewsAtBegin()
    {
        var previous = EffectMobileFrame.Current;
        try
        {
            var frame = new EffectMobileFrame();
            var mobile = NewMobile();
            frame.Begin(false, 0);
            frame.Track(mobile);
            Assert.True(frame.Contains(mobile));
            frame.Begin(false, 0);
            Assert.False(frame.Contains(mobile));
            Assert.True(frame.Mobiles.IsEmpty);
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileFrame.Current = previous;
        }
    }

    [Fact]
    public void CrowdMembershipDoesNotAllocate()
    {
        var previous = EffectMobileFrame.Current;
        try
        {
            var pool = new Mobile[600];
            for (int i = 0; i < pool.Length; i++) pool[i] = NewMobile();
            var frame = new EffectMobileFrame();
            void Frame()
            {
                frame.Begin(false, 0);
                for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < pool.Length; i++)
                    if (!frame.Contains(pool[i])) frame.Track(pool[i]);
                for (int i = 0; i < pool.Length; i++)
                    if (!frame.IsPrepared(pool[i])) throw new InvalidOperationException();
                EffectMobileFrame.End();
            }
            Frame();
            AllocationAssert.Zero(Frame);
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileFrame.Current = previous;
        }
    }
}
