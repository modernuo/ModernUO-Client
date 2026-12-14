using System;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Ecs;

// frame-cache-shrink: the pools keep up to 512 frame caches (MobileFrameCache.PoolMax), so the object's own size is paid
// 512 times per client. Before the shrink it was 776 B (developer) / 672 B (release); the mobile_wall_order inputs, the
// replay look identities and the presented pose-pick copy were the bulk. A field added back must raise this on purpose.
public class MobileFrameCacheSizeTests(ITestOutputHelper output)
{
#if CUO_DEVTOOLS
    private const int ObjectBudget = 464;
#else
    private const int ObjectBudget = 440;
#endif

    private static long Measure(Func<object> make)
    {
        make();
        long before = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(make());
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact]
    public void Cache_Object_Stays_Within_Its_Byte_Budget()
    {
        long obj = Measure(() => RuntimeHelpers.GetUninitializedObject(typeof(MobileFrameCache)));
        long fresh = Measure(() => new MobileFrameCache());
        output.WriteLine($"MobileFrameCache object {obj} B, fresh cache with its initial arrays {fresh} B");
        Assert.True(obj <= ObjectBudget, $"MobileFrameCache is {obj} B, budget {ObjectBudget} B");
        // a fresh cache allocates only Entries[8] next to the object: the wall inputs, replay looks and lights come later.
        // Tolerant of array header and alignment details, but any second array (a two-light array alone is 56 B) fails.
        long entriesPayload = 8L * Unsafe.SizeOf<MobileFrameCache.Entry>();
        Assert.InRange(fresh - obj, entriesPayload, entriesPayload + 48);
    }
}
