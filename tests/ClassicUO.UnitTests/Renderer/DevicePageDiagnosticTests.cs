#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Uo.Pack;
using Uo.Render.Diagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class DevicePageDiagnosticTests
{
    [Fact]
    public void PageFaultNeedsItsArmFileAndExactActualSource()
    {
        string directory = Path.Combine(Path.GetTempPath(), "page-fault-arm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string arm = Path.Combine(directory, "page-fault.arm");
        try
        {
            var plan = PageFaultPlan.Parse("decode:9:1", armFile: arm, source: "anim");
            Assert.False(plan.Enter(9, "anim/page_0009.bin", "anim"));
            Assert.Equal(0, plan.Injections);
            File.WriteAllText(arm, "armed");
            Assert.False(plan.Enter(9, "art/page_0009.bin", "art"));
            Assert.False(plan.Enter(8, "anim/page_0008.bin", "anim"));
            Assert.Throws<InvalidDataException>(() => plan.Enter(9, "anim/page_0009.bin", "anim"));
            Assert.Equal(1, plan.Injections);
            Assert.False(plan.Enter(9, "anim/page_0009.bin", "anim"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void PageFaultRejectsUnknownSource()
        => Assert.Throws<ArgumentException>(() => PageFaultPlan.Parse("decode:9:1", source: "other"));

    sealed class ConstructionResource : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void ConstructionLoopWarmsSuccessfulConstructionBeforeMeasuringRollback()
    {
        var plan = ConstructionFaultPlan.Parse("2");
        int handles = 681, baseline = 0, creations = 0;
        var resources = new List<ConstructionResource>();
        using var result = plan.Exercise(() =>
        {
            if (++creations == 1) handles += 3; // Loader/runtime state lives as long as the host device/process.
            plan.Checkpoint();
            var resource = new ConstructionResource();
            resources.Add(resource);
            return resource;
        }, (attempt, before) =>
        {
            if (attempt == 0) return; // Successful warm-up is not an injected rollback.
            Assert.NotEmpty(resources);
            Assert.True(resources[0].Disposed);
            Assert.Equal(684, handles);
            if (before) baseline = handles;
            else Assert.True(handles <= baseline);
        });
        Assert.Equal(4, creations); // One warm-up, two rollbacks, one returned world.
        Assert.Equal(2, resources.Count);
        Assert.True(resources[0].Disposed);
        Assert.False(result.Disposed);
        Assert.Equal(0, plan.Remaining);
    }

    [Fact]
    public void ConstructionLoopRejectsMissingCheckpointAndDisposesItsResource()
    {
        var plan = ConstructionFaultPlan.Parse("2");
        var unexpected = new ConstructionResource();
        Assert.Throws<InvalidOperationException>(() => plan.Exercise(() => unexpected, (_, _) => { }));
        Assert.True(unexpected.Disposed);
        Assert.Equal(2, plan.Remaining);
    }

    [Fact]
    public void ConstructionLoopObservesRollbackBeforeNextAttemptAndThenSucceeds()
    {
        var plan = ConstructionFaultPlan.Parse("2");
        var events = new List<string>();
        int creations = 0;
        using var result = plan.Exercise(() =>
        {
            events.Add($"allocate-{++creations}");
            try { plan.Checkpoint(); return new ConstructionResource(); }
            catch { events.Add($"rollback-{creations}"); throw; }
        }, (attempt, before) => events.Add($"{(before ? "before" : "after")}-{attempt}"));
        Assert.Equal(new[] { "before-0", "allocate-1", "after-0", "before-1", "allocate-2", "rollback-2", "after-1",
            "before-2", "allocate-3", "rollback-3", "after-2", "allocate-4" }, events);
        Assert.Equal(0, plan.Remaining);
    }

    [Fact]
    public void ConstructionLoopDoesNotSwallowRealAllocationErrors()
    {
        var plan = ConstructionFaultPlan.Parse("2");
        Assert.Throws<OutOfMemoryException>(() => plan.Exercise<ConstructionResource>(
            () => throw new OutOfMemoryException("real failure"), (_, _) => { }));
        Assert.Equal(2, plan.Remaining);
    }

    [Fact]
    public void ConstructionFaultPlanConsumesExactlyTheConfiguredAttempts()
    {
        var plan = ConstructionFaultPlan.Parse("2");
        Assert.True(plan.TryConsume(out int first));
        Assert.Equal(1, first);
        Assert.True(plan.TryConsume(out int second));
        Assert.Equal(2, second);
        Assert.False(plan.TryConsume(out _));
        Assert.Equal(0, plan.Remaining);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("-1")]
    [InlineData("unbounded")]
    public void ConstructionFaultPlanRejectsUnboundedInput(string input)
        => Assert.Throws<ArgumentException>(() => ConstructionFaultPlan.Parse(input));

    [Fact]
    public void ActualFenceRetirementIsHeldUntilExplicitReleaseFile()
    {
        string directory = Path.Combine(Path.GetTempPath(), "retirement-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var gate = new RetirementFenceGate(directory);
            gate.Arm(11, 1024);
            Assert.False(gate.ShouldHold(10));
            Assert.True(gate.ShouldHold(11));
            string held = Assert.Single(Directory.GetFiles(directory, "*.held"));
            Assert.Contains("actual_signal=true", File.ReadAllText(held));
            File.WriteAllText(Path.ChangeExtension(held, ".release"), "release");
            Assert.False(gate.ShouldHold(11));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void RetainedReadbackPlanCoversEveryMipAndPreservesLogicalOffsets()
    {
        var rows = MipReadbackLayout.Build(new[] { 9, -1, 2 }, 8, 4, PixelFormat.Rgba8).ToArray();
        Assert.Equal(8, rows.Length);
        Assert.Equal(new[] { 9, 2 }, rows.Select(r => r.Page).Distinct());
        Assert.Equal(new[] { 0, 256, 320, 336 }, rows.Take(4).Select(r => r.Offset));
        Assert.Equal(new[] { 8, 4, 2, 1 }, rows.Take(4).Select(r => r.Dimension));
        Assert.Equal(2, rows[4].Layer);
        Assert.Equal(4, rows[7].Bytes);
    }

    [Fact]
    public void DecodeFaultFailsExactlyTheSelectedPageAndCount()
    {
        var plan = PageFaultPlan.Parse("decode:7:2");
        Assert.False(plan.Enter(6));
        Assert.Throws<InvalidDataException>(() => plan.Enter(7));
        Assert.Throws<InvalidDataException>(() => plan.Enter(7));
        Assert.False(plan.Enter(7));
        Assert.Equal(2, plan.Injections);
    }

    [Fact]
    public async Task StalledPageWriterRemainsBlockedUntilBoundedRelease()
    {
        var plan = PageFaultPlan.Parse("stall:3:1:300");
        var running = Task.Factory.StartNew(() => plan.Enter(3), TaskCreationOptions.LongRunning);
        Assert.True(SpinWait.SpinUntil(() => plan.Injections == 1, 2000));
        Assert.False(running.IsCompleted);
        Assert.True(await running.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(plan.Enter(3));
    }

    [Theory]
    [InlineData("decode:0:0")]
    [InlineData("stall:0:1:30001")]
    [InlineData("stall:-1:1:1")]
    [InlineData("unknown:0:1")]
    public void FaultConfigurationRejectsUnboundedOrAmbiguousValues(string text)
        => Assert.Throws<ArgumentException>(() => PageFaultPlan.Parse(text));
}
#endif
