#if CUO_DEVTOOLS
using System;
using System.IO;
using ClassicUO.DevTools;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public sealed class DeviceTransitionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unlit_Timeline_Rows_Declare_The_Absent_Layer_Also_When_Held(bool held)
    {
        using var output = new StringWriter();
        var timeline = new TransitionTimeline(output);
        var method = typeof(TransitionTimeline).GetMethod("Present", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        object[] values = { 1000L, "gpu", "gpu", 7L, 0L, !held, held, false, 3, 0, 6, 12, 400L, 200L, 120, 5000L, 2, 640, 480, 9L,
            true, true, held ? "reused" : "captured", 1L, 640, 480, 0, 0, 800, 600, "hash" };
        if (method.GetParameters().Length == 32) values = values.Append((object)false).ToArray();
        method.Invoke(timeline, values);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var header = lines[0].Trim().Split(',');
        Assert.Contains("light_layer", header);
        Assert.Equal("0", lines[1].Trim().Split(',')[Array.IndexOf(header, "light_layer")]);
    }

    [Fact]
    public void Held_Screen_Identity_Uses_Actual_Rgba_Pixels()
    {
        var pixels = new[] { new Microsoft.Xna.Framework.Color(1, 2, 3, 4) };
        string expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 4 }));
        Assert.Equal(expected, TransitionTelemetry.ScreenContentHash(pixels));
        pixels[0] = new Microsoft.Xna.Framework.Color(1, 2, 9, 4);
        Assert.NotEqual(expected, TransitionTelemetry.ScreenContentHash(pixels));
    }

    [Fact]
    public void Cancelled_Pause_Cannot_Consume_The_Previous_Attempts_Release()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var gate = new DevicePauseGate(directory, "candidate-ready", 100);
            Assert.False(gate.Poll("candidate-ready", 100));
            File.WriteAllText(Path.Combine(directory, "candidate-ready.1.release"), "release");
            Assert.Equal(1, gate.Cancel("candidate-ready", 110, "resize"));
            Assert.Equal("resize", File.ReadAllText(Path.Combine(directory, "candidate-ready.1.cancelled")));
            Assert.True(File.Exists(Path.Combine(directory, "candidate-ready.1.done-ticks")));
            Assert.Equal(0, gate.Cancel("candidate-ready", 111, "resize"));
            Assert.False(gate.Poll("candidate-ready", 112));
            Assert.True(File.Exists(Path.Combine(directory, "candidate-ready.2.ready")));
            Assert.False(gate.Poll("candidate-ready", 113));
            File.WriteAllText(Path.Combine(directory, "candidate-ready.2.release"), "release");
            Assert.True(gate.Poll("candidate-ready", 114));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void Target_Generations_Observe_Stale_Light_And_Candidate_Rollback()
    {
        var generations = new TargetContentGenerations();
        object world = new(), light = new(), candidateWorld = new(), candidateLight = new();
        generations.BeginFrame();
        generations.Produced(world); generations.Produced(light);
        long previous = generations.Read(world);
        Assert.Equal(previous, generations.Read(light));
        generations.BeginFrame();
        generations.Produced(world);
        var presented = generations.Observe(world, light);
        Assert.NotEqual(presented.World, presented.Light);
        Assert.Equal(previous, generations.Read(light));
        generations.Produced(light);
        Assert.Equal(generations.Read(world), generations.Read(light));
        long committed = generations.Read(world);
        generations.BeginFrame();
        generations.Produced(candidateWorld); generations.Produced(candidateLight);
        Assert.Equal(committed, generations.Read(world));
        Assert.Equal(committed, generations.Read(light));
        Assert.NotEqual(committed, generations.Read(candidateWorld));
        Assert.Equal(0, generations.Read(new object()));
        Assert.Equal(0, generations.Read(null));
    }

    [Fact]
    public void Pause_Is_Nonblocking_Sequenced_And_Fails_At_Deadline()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var gate = new DevicePauseGate(directory, "retry-admitted", 100);
            Assert.False(gate.Poll("retry-admitted", 500));
            Assert.True(File.Exists(Path.Combine(directory, "retry-admitted.1.ready")));
            Assert.True(gate.Poll("unselected", 600));
            Assert.False(gate.Poll("retry-admitted", 599));
            File.WriteAllText(Path.Combine(directory, "retry-admitted.1.release"), "release");
            Assert.True(gate.Poll("retry-admitted", 599));
            Assert.False(gate.Poll("retry-admitted", 601));
            Assert.Throws<TimeoutException>(() => gate.Poll("retry-admitted", 701));
            Assert.True(File.Exists(Path.Combine(directory, "retry-admitted.2.timeout")));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void Pause_Rejects_Unbounded_Or_Unsafe_Configuration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevicePauseGate("unused", "retry", 30001));
        Assert.Throws<ArgumentException>(() => new DevicePauseGate("unused", "../retry", 100));
        var gate = new DevicePauseGate(null, null, 100);
        Assert.True(gate.Poll("retry-admitted", 0));
    }

    [Fact]
    public void Timeline_Preserves_Absolute_Timestamps_And_Detects_Duplicate_Gameplay_Update()
    {
        using var output = new StringWriter();
        var timeline = new TransitionTimeline(output);
        timeline.Update(); timeline.GameplayUpdate(); timeline.GameplayUpdate();
        timeline.Present(1000, "gpu", "gpu", 7, 7, true, false, false, 3, 0, 6, 12, 400, 200, 120, 5000, 2, 640, 480, 9);
        timeline.Update(); timeline.GameplayUpdate();
        timeline.Present(1010, "compatibility", "gpu", 7, 7, false, true, true, 4, 1, 12, 12, 400, 0, 0, 5010, 3, 800, 600, 10);
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Contains("monotonic_ticks", lines[0]);
        Assert.StartsWith("1,1000,", lines[1]);
        Assert.StartsWith("2,1010,", lines[2]);
        Assert.Contains(",1,2,1,", lines[1]); // update sequence, actual world updates, duplicates
        Assert.Contains(",2,3,1,", lines[2]);
        Assert.Throws<InvalidOperationException>(() => timeline.Present(1009, "gpu", "gpu", 1, 1, true, false, false, 1, 0, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1));
    }
}
#endif
