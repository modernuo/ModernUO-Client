#if CUO_DEVTOOLS
using System.Collections.Generic;
using ClassicUO.Ecs;
using ClassicUO.Rendering.Diagnostics;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public sealed class RenderMetadataCheckTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Checker_Detects_Mutated_Body_And_Seat_And_Reports_Periodically(bool enabled)
    {
        var logs = new List<string>();
        var check = new RenderMetadataCheck(true, logs.Add);
        for (int i = 0; i < 4096; i++) check.CheckBody(enabled, 0x3EB4, 0, 122);
        check.CheckBody(enabled, 0x3EB4, 0, 200);
        check.CheckOffset(enabled, 0x3EB4, new MountSeat(0, true), -9);
        Assert.Equal(2, check.Mismatches);
        Assert.Contains(logs, s => s.Contains("summary") && s.Contains($"switch={enabled}"));
        Assert.Contains(logs, s => s.Contains("item=0x3EB4") && s.Contains("expected=122") && s.Contains("actual=200"));
        Assert.Contains(logs, s => s.Contains("expected=0") && s.Contains("actual=-9"));
        for (int i = 0; i < 100; i++) check.CheckBody(enabled, 0x3EB4, 0, 200);
        Assert.True(logs.Count <= 21);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Checker_Detects_Gameplay_Suppression_And_Fallback_Tiller_Rejection(bool enabled)
    {
        var logs = new List<string>();
        var check = new RenderMetadataCheck(true, logs.Add);
        var equipment = new EquipmentSlots { MountItem = 1, MountGraphic = 42, Mounted = true };
        var actual = new AnimationState { Flags = AnimStateFlags.Human | AnimStateFlags.Mounted };
        check.CheckMounted(enabled, 0x1234, in actual, in equipment);
        Assert.Equal(0, check.Mismatches);
        equipment.Mounted = false;
        check.CheckMounted(enabled, 0x1234, in actual, in equipment);
        equipment.Mounted = true;
        actual.Flags &= ~AnimStateFlags.Mounted;
        check.CheckMounted(enabled, 0x1234, in actual, in equipment);
        Assert.Equal(2, check.Mismatches);
        check.CheckPickEligibility(enabled, 0x3E96, default, true);
        Assert.Equal(2, check.Mismatches);
        check.CheckPickEligibility(enabled, 0x3E96, default, false);
        Assert.Equal(3, check.Mismatches);
        var authored = new ItemVisualFacts(ItemVisualFields.MountBody, MountBodyMode.Explicit, 200, 0);
        check.CheckPickEligibility(enabled, 0x3E96, authored, !enabled);
        Assert.Equal(3, check.Mismatches);
        Assert.Contains(logs, s => s.Contains("mounted") && s.Contains("expected=True"));
        Assert.Contains(logs, s => s.Contains("pick") && s.Contains("item=0x3E96"));
    }

    [Fact]
    public void Disabled_Checker_Does_No_Comparison_Or_Logging()
    {
        var logs = new List<string>();
        var check = new RenderMetadataCheck(false, logs.Add);
        check.CheckBody(true, 0x3EB4, 0, 999);
        Assert.Equal(0, check.Mismatches);
        Assert.Empty(logs);
    }

    [Fact]
    public void Extract_Check_Detects_A_Dropped_Offset_After_Correct_Resolution()
    {
        var logs = new List<string>();
        var check = new RenderMetadataCheck(true, logs.Add);
        // Frozen unicorn default: body 122, item -9 plus old-art shift -27 = -36.
        var bodies = new AnimBodyEntry[1024];
        bodies[122].MountShift = -27;
        var equipment = new EquipmentSlots { MountItem = 1, MountGraphic = 0x3EB4, Mounted = true };
        var actual = new AnimationState { Flags = AnimStateFlags.Human | AnimStateFlags.MountDrawn | AnimStateFlags.Mounted, MountBody = 122, MountOffsetY = -36 };
        check.CheckExtract(true, 0x1234, in actual, in equipment, bodies, -36);
        Assert.Equal(0, check.Mismatches);
        check.CheckExtract(true, 0x1234, in actual, in equipment, bodies, 0);
        Assert.Equal(1, check.Mismatches);
        Assert.Contains(logs, s => s.Contains("serial=0x00001234") && s.Contains("applied=0") && s.Contains("expectedOffset=-36"));
        actual.MountBody = 200;
        check.CheckExtract(true, 0x1234, in actual, in equipment, bodies, -36);
        Assert.Equal(2, check.Mismatches);
        actual.Flags &= ~AnimStateFlags.MountDrawn;
        actual.MountBody = 0;
        actual.MountOffsetY = 0;
        check.CheckExtract(true, 0x1234, in actual, in equipment, bodies, 0);
        Assert.Equal(3, check.Mismatches);
    }
}
#endif
