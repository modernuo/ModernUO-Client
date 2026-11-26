#if CUO_DEVTOOLS
using System.Reflection;
using System.Runtime.CompilerServices;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public sealed class DeviceSubmissionTests
{
    [Fact]
    public void Submission_Observer_Reads_The_Actual_Override_Table_And_Preserves_Misses()
    {
        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        var table = new OverrideEntry[16];
        uint id = 41;
        int slot = (int)(OverrideEntry.Hash(id) & 15);
        table[slot] = new OverrideEntry { Index1 = id + 1, Value = 0x80000001 };
        typeof(WorldRenderer).GetField("_ovTable", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world, table);
        typeof(WorldRenderer).GetField("_ovUsedCount", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world, 1);
        Assert.Equal(0x80000001u, world.DeviceOverride(id, out bool found));
        Assert.True(found);
        Assert.Equal(0u, world.DeviceOverride(900, out found));
        Assert.False(found);
    }
}
#endif
