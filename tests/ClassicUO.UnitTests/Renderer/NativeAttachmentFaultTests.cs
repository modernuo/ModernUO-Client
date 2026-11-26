#if CUO_DEVTOOLS
using System;
using ClassicUO.Renderer.Diagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class NativeAttachmentFaultTests
{
    [Theory]
    [InlineData("color:1", 1, 1, false)]
    [InlineData("depth:2", 2, 2, false)]
    [InlineData("msaa:2:device-lost", 3, 2, true)]
    public void ParsesOnlyBoundedNativeFaultMatrix(string text, int kind, int count, bool lost)
    {
        var plan = NativeAttachmentPlan.Parse(text);
        Assert.Equal(kind, plan.Kind);
        Assert.Equal(count, plan.Count);
        Assert.Equal(lost, plan.DeviceLost);
    }

    [Theory]
    [InlineData("color:0")]
    [InlineData("depth:3")]
    [InlineData("other:1")]
    [InlineData("msaa:1:unknown")]
    public void RejectsUnrecognizedOrUnboundedNativeFaults(string text)
        => Assert.Throws<ArgumentException>(() => NativeAttachmentPlan.Parse(text));
}
#endif
