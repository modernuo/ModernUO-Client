// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using ClassicUO.DevTools;
using ClassicUO.Game;
using ClassicUO.UnitTests.Ecs;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

[Collection(nameof(FunnelCheckCollection))]
public sealed class DeviceAnimationTests
{
    private static (AnimBodyEntry[] Bodies, AnimDirEntry[] Dirs, AnimFrameEntry[] Frames) Tables()
    {
        var bodies = new AnimBodyEntry[9];
        var dirs = new AnimDirEntry[8 * 16];
        var frames = new AnimFrameEntry[8];
        for (int b = 1; b < bodies.Length; b++)
        {
            bodies[b] = new AnimBodyEntry { FirstDir = (uint)((b - 1) * 16), ActionCount = 2, Type = AnimType.Monster, AliasBody = ushort.MaxValue };
            frames[b - 1] = new AnimFrameEntry { Sprite = new SpriteEntry { Page = (ushort)(b - 1), W = 2, H = 2 } };
            for (int d = 0; d < 8; d++) dirs[(b - 1) * 16 + 8 + d] = new AnimDirEntry { FirstFrame = (uint)(b - 1), FrameCount = 1 };
        }
        return (bodies, dirs, frames);
    }

    [Fact]
    public void ChoosesOnlyProvidedCurrentFramesAtTheActualIdleAction()
    {
        var tables = Tables();
        var choices = DeviceAnimationSelector.Select(tables.Bodies, tables.Dirs, tables.Frames, _ => 1, 8);
        Assert.Equal(8, choices.Length);
        for (int i = 0; i < choices.Length; i++)
        {
            Assert.Equal(i + 1, choices[i].Body);
            Assert.Equal(1, choices[i].Action);
            Assert.Equal(i, choices[i].Page);
        }
        Assert.Throws<InvalidOperationException>(() => DeviceAnimationSelector.Select(tables.Bodies, tables.Dirs, tables.Frames, _ => 0, 8));
    }

    [Fact]
    public void RejectsMissingDuplicateAliasedAndUnfitFrameSources()
    {
        var tables = Tables();
        Assert.Throws<ArgumentException>(() => DeviceAnimationSelector.Select(null, tables.Dirs, tables.Frames, _ => 1, 3));
        for (int i = 0; i < tables.Frames.Length; i++) tables.Frames[i].Sprite.Page = 0;
        Assert.Throws<InvalidOperationException>(() => DeviceAnimationSelector.Select(tables.Bodies, tables.Dirs, tables.Frames, _ => 1, 3));
        tables = Tables();
        tables.Bodies[1].AliasBody = 2;
        tables.Dirs[16 + 8].FrameCount = ushort.MaxValue;
        Assert.Throws<InvalidOperationException>(() => DeviceAnimationSelector.Select(tables.Bodies, tables.Dirs, tables.Frames, _ => 1, 8));
    }

    [Fact]
    public void BodyLeaseUsesWorldWriterAndRestoresOnlyItsOwnBodyMutation()
    {
        var world = new World();
        var mobile = world.GetOrCreateMobile(0x100);
        var original = (mobile.Hue, mobile.Flags, mobile.X, mobile.Y, mobile.Z, mobile.Direction);
        var lease = new DeviceBodyLease(world, mobile);
        lease.Set(1);
        lease.Set(2);
        Assert.Equal((ushort)2, mobile.Graphic);
        Assert.Equal(original, (mobile.Hue, mobile.Flags, mobile.X, mobile.Y, mobile.Z, mobile.Direction));
        Assert.True(lease.Restore());
        Assert.Equal(lease.Original, mobile.Graphic);
        lease.Set(1);
        world.Writer.SetMobileGraphic(mobile, 99, false);
        Assert.False(lease.Restore());
        Assert.Equal((ushort)99, mobile.Graphic);
    }
}
#endif
