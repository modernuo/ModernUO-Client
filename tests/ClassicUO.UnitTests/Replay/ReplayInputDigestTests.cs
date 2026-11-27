#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public class ReplayInputDigestTests
{
    [Fact] public void UnknownOrDuplicatePlacementCannotCertifyOrderedInventory()
    {
        using var w=new ReplayInputDigestWriter(2, ReplayManifestTests.Arm());w.Begin(4);w.Tile(0,0,0);w.Placement(Mobile(1),0,1,2,1);
        for(int i=2;i<10;i++)w.State((ReplayDigestKind)i,1,"state"u8);
        Assert.Throws<InvalidDataException>(()=>w.End());
        using var duplicate=new ReplayInputDigestWriter(2, ReplayManifestTests.Arm());duplicate.Begin(4);duplicate.Entity(Mobile(1),"state"u8);duplicate.Tile(0,0,0);
        duplicate.Placement(Mobile(1),0,1,2,1);
        Assert.Throws<InvalidDataException>(()=>duplicate.Placement(Mobile(1),0,1,2,1));
    }
    [Fact] public void PlacementMayPrecedeItsEntityInCanonicalInventory()
    {
        using var w=new ReplayInputDigestWriter(2, ReplayManifestTests.Arm());w.Begin(4);w.Tile(0,0,0);w.Placement(Mobile(1),0,1,2,1);
        w.Entity(Mobile(1),"state"u8);
        for(int i=2;i<10;i++)w.State((ReplayDigestKind)i,1,"state"u8);
        _=w.End();
    }
    private static ReplayObjectIdentity Mobile(uint serial, uint generation = 1) => new(ReplayObjectKind.Mobile,serial,generation,0,0,0,0,0,0);
    private static ReplayInputDigest Digest(bool reverse = false, uint generation = 1, uint floatBits = 0x3f800000)
    {
        using var writer = new ReplayInputDigestWriter(8, ReplayManifestTests.Arm());
        writer.Begin(10);
        byte[] semantic = {1,2,3};
        writer.Entity(Mobile(2), semantic);
        writer.Entity(Mobile(1,generation), semantic);
        writer.Tile(0,10,20);
        writer.Placement(Mobile(reverse ? 2u : 1u,generation),0,5,2,1);
        writer.Placement(Mobile(reverse ? 1u : 2u),0,5,2,2);
        Span<byte> bits = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bits,floatBits);
        foreach (var kind in Enum.GetValues<ReplayDigestKind>())
            if (kind != ReplayDigestKind.SemanticWorld && kind != ReplayDigestKind.OrderedTiles)
                writer.State(kind,1,bits);
        return writer.End();
    }
    [Fact] public void SameRosterDifferentInsertionFails()
    {
        var a = Digest(); var b = Digest(reverse:true);
        Assert.Equal(a.SemanticWorld,b.SemanticWorld);
        Assert.NotEqual(a.OrderedTiles,b.OrderedTiles);
    }
    [Fact] public void SerialReuseAndDuplicateStaticOrdinals()
    {
        Assert.NotEqual(Digest().SemanticWorld,Digest(generation:2).SemanticWorld);
        using var w = new ReplayInputDigestWriter(4, ReplayManifestTests.Arm());
        w.Begin(0);
        var first = new ReplayObjectIdentity(ReplayObjectKind.Static,0,0,0,11,1,2,3,0);
        w.Entity(first,new byte[]{4});
        w.Entity(first with { EntryOrdinal = 1 },new byte[]{4});
        Assert.Throws<InvalidDataException>(() => w.Entity(first,new byte[]{4}));
    }
    [Fact] public void ExactFloatBitsPreserved() => Assert.NotEqual(Digest(floatBits:0).PoseVisual,Digest(floatBits:0x80000000).PoseVisual);
    [Fact] public void StableEntityInventoryOrder()
    {
        using var a = new ReplayInputDigestWriter(4, ReplayManifestTests.Arm()); using var b = new ReplayInputDigestWriter(4, ReplayManifestTests.Arm());
        a.Begin(0); b.Begin(0);
        a.Entity(Mobile(1),new byte[]{1}); a.Entity(Mobile(2),new byte[]{2});
        b.Entity(Mobile(2),new byte[]{2}); b.Entity(Mobile(1),new byte[]{1});
        Complete(a); Complete(b);
        Assert.Equal(a.End().SemanticWorld,b.End().SemanticWorld);
    }
    private static void Complete(ReplayInputDigestWriter w)
    {
        w.Tile(0,0,0);
        foreach(var kind in Enum.GetValues<ReplayDigestKind>())
            if(kind != ReplayDigestKind.SemanticWorld && kind != ReplayDigestKind.OrderedTiles) w.State(kind,1,new byte[]{1});
    }
    [Fact] public void IncompleteDigestFailsClosed()
    {
        using var w = new ReplayInputDigestWriter(2, ReplayManifestTests.Arm());
        w.Begin(0); w.Entity(Mobile(1),new byte[]{1});
        Assert.Throws<InvalidDataException>(() => w.End());
    }
    [Fact] public void OverflowFailsExplicitly()
    {
        using var w = new ReplayInputDigestWriter(1, ReplayManifestTests.Arm()); w.Begin(0);
        w.Entity(Mobile(1),new byte[]{1});
        Assert.Throws<InvalidDataException>(() => w.Entity(Mobile(2),new byte[]{1}));
    }
    [Fact] public void CanonicalIdentityWidthsAndEndianness()
    {
        Span<byte> bytes = stackalloc byte[ReplayObjectIdentity.EncodedSize];
        Mobile(0x12345678,0x90abcdef).Encode(bytes);
        Assert.Equal("0200000078563412efcdab9000000000000000000000000000000000000000000000000000000000",Convert.ToHexStringLower(bytes));
    }
    [Fact] public void TileCoordinatesAndSequenceCounterIncluded()
    {
        using var w = new ReplayInputDigestWriter(2, ReplayManifestTests.Arm()); w.Begin(1); Complete(w); var a=w.End();
        w.Begin(2); Complete(w); Assert.NotEqual(a.OrderedTiles,w.End().OrderedTiles);
        w.Begin(0); w.Tile(0,2,0);
        Assert.Throws<InvalidDataException>(()=>w.Tile(0,1,0));
    }
    [Fact] public void WarmWriterDoesNotAllocatePerFrame()
    {
        using var w = new ReplayInputDigestWriter(8, ReplayManifestTests.Arm());
        for(int i=0;i<5;i++) Run(w);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<20;i++) Run(w);
        Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-before);
    }
    [Fact] public void SettingsDigestsSeparateRawRendererAndNamedOverlay()
    {
        ReplayInputDigest Capture(ReplayArmSettings arm)
        {
            using var w=new ReplayInputDigestWriter(1, arm);
            w.Begin(1);w.Tile(0,0,0);
            for(int i=2;i<6;i++)w.State((ReplayDigestKind)i,1,"state"u8);
            arm.WriteDigests(w);return w.End();
        }
        var legacy=Capture(ReplayManifestTests.Arm());var gpu=Capture(ReplayManifestTests.Arm(ReplayRenderer.Gpu));
        Assert.NotEqual(legacy.BaseSettings,gpu.BaseSettings);Assert.NotEqual(legacy.CommonFeature,gpu.CommonFeature);
        Assert.NotEqual(legacy.ArmOverlay,gpu.ArmOverlay);Assert.NotEqual(legacy.RawRenderer,gpu.RawRenderer);
    }
    [Fact] public void DynamicIdentityRequiresSpawnGeneration()
    {
        using var w=new ReplayInputDigestWriter(2, ReplayManifestTests.Arm());w.Begin(0);
        Assert.Throws<InvalidDataException>(()=>w.Entity(Mobile(1,0),"state"u8));
    }
    [Fact] public void EmptyOrderedInventoryIsExplicit()
    {
        using var w=new ReplayInputDigestWriter(1, ReplayManifestTests.Arm());w.Begin(0);
        w.EmptyTiles();
        for(int i=2;i<10;i++)w.State((ReplayDigestKind)i,1,"state"u8);
        var digest=w.End();
        Assert.NotEqual(default,digest.OrderedTiles);
    }
    private static void Run(ReplayInputDigestWriter w)
    {
        w.Begin(3); w.Entity(Mobile(2),"semantic"u8); w.Entity(Mobile(1),"semantic"u8); w.Tile(0,1,2); w.Placement(Mobile(1),0,1,2,3);
        for(int i=2;i<10;i++) w.State((ReplayDigestKind)i,1,"state"u8);
        _=w.End();
    }
}
#endif
