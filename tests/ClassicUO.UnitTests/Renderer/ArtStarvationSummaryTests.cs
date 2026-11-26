#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class ArtStarvationSummaryTests
{
    static readonly Type Checker = typeof(PageResidency).Assembly.GetType("Uo.Render.Diagnostics.ArtStarvationCheck")!;
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    static void Set(string name, object value) => Checker.GetField(name, Static)!.SetValue(null, value);

    static PageResidency CreateResidency()
    {
        var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
        // Initialize the new CPU readback collection without constructing a native device.
        var downloads = typeof(PageResidency).GetField("_mipDownloads", BindingFlags.NonPublic | BindingFlags.Instance)!;
        downloads.SetValue(pages, Activator.CreateInstance(downloads.FieldType));
        return pages;
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(7, 3)]
    public void ShortObservedOwnerFlushesCountsOnDisposeExactlyOnce(long observations, long mismatches)
    {
        var pages = CreateResidency();
        // The checker already observed these frames; no native device is needed to retire the owner.
        Set("_owner", pages);
        Set("_frames", observations);
        Set("_mismatches", mismatches);
        var previous = Console.Error;
        using var output = new StringWriter();
        try
        {
            Console.SetError(output);
            pages.Dispose();
            pages.Dispose();
            string summary = Assert.Single(output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains("[art-starvation-check]", summary);
            Assert.Contains($"frames={observations}", summary);
            Assert.Contains($"mismatches={mismatches}", summary);
            Assert.Contains("final=True", summary);
            Assert.Null(Checker.GetField("_owner", Static)!.GetValue(null));
        }
        finally { Console.SetError(previous); Set("_owner", null); Set("_frames", 0L); Set("_mismatches", 0L); }
    }

    [Fact]
    public void OwnerChangeFlushesPreviousCountsAndStartsFreshCoverage()
    {
        var previousOwner = CreateResidency();
        var nextOwner = CreateResidency();
        Set("_owner", previousOwner);
        Set("_frames", 4L);
        Set("_mismatches", 2L);
        var previous = Console.Error;
        using var output = new StringWriter();
        try
        {
            Console.SetError(output);
            Checker.GetMethod("BeginOwner", Static)!.Invoke(null, [nextOwner]);
            previousOwner.Dispose(); // must not flush the new owner
            nextOwner.Dispose(); // no new observations: coverage must remain absent
            string summary = Assert.Single(output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains("frames=4", summary);
            Assert.Contains("mismatches=2", summary);
            Assert.Contains("reason=owner-change", summary);
            Assert.Equal(0L, Checker.GetField("_frames", Static)!.GetValue(null));
            Assert.Null(Checker.GetField("_owner", Static)!.GetValue(null));
        }
        finally { Console.SetError(previous); Set("_owner", null); Set("_frames", 0L); Set("_mismatches", 0L); }
    }

    [Fact]
    public void UnobservedOwnerDoesNotInventCoverageOnDispose()
    {
        var pages = CreateResidency();
        var previous = Console.Error;
        using var output = new StringWriter();
        try
        {
            Set("_owner", null);
            Console.SetError(output);
            pages.Dispose();
            Assert.Equal("", output.ToString());
        }
        finally { Console.SetError(previous); }
    }
}
#endif
