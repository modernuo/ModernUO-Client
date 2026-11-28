using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderStaticSchema2Tests
{
    private static readonly StaticVisualFields Added = (StaticVisualFields)0x1FE000;
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static StaticVisualFacts Facts => new()
    {
        Fields = Added, EffectOrigin = new(-31,17), EffectPivot = new(23,-19), ContactAlignment = new(-7,11),
        CotExtent = new(-2,14), RoofRole = StaticRoofRole.CutoffCover, ShadowCaster = StaticShadowCaster.ClassicSilhouette,
        ShadowOrigin = new(-3,13), PhaseEligible = true
    };

    [Fact]
    public void All_new_fields_overlay_clear_and_zero_without_cross_context_inheritance()
    {
        var clear = new StaticVisualFacts { ClearFields = Added };
        var zero = new StaticVisualFacts { Fields = Added };
        Assert.Equal(clear, Facts.Overlay(clear));
        Assert.Equal(zero, Facts.Overlay(zero));
        Assert.Equal(Facts, clear.Overlay(Facts));
        foreach (var field in Enum.GetValues<StaticVisualFields>().Where(f => (f & Added) != 0 && f != StaticVisualFields.All))
        {
            var cleared = Facts.Overlay(new() { ClearFields = field });
            Assert.False(cleared.Has(field));
            Assert.Equal(Added & ~field, cleared.Fields);
            Assert.Equal(field, cleared.ClearFields);
            Assert.Equal(Facts, cleared.Overlay(Facts));
        }
        var metadata = new RenderMetadata([], [new(1,RenderContext.Effect,Facts),new(2,RenderContext.Effect,clear)], []);
        Assert.Equal(clear, metadata.ResolveStatic(1,2,default,RenderContext.Effect));
        Assert.Equal(Facts, metadata.ResolveStatic(1,1,default,RenderContext.Effect));
        Assert.Equal(default, metadata.ResolveStatic(1,1,default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Existing_client_switch_gates_new_facts_and_keeps_gameplay_mount_state_canonical(bool enabled)
    {
        var metadata = new RenderMetadata([], [new(42,RenderContext.World,Facts),new(43,RenderContext.Effect,Facts)], []);
        var resolver = new RenderFactResolver(metadata, enabled);
        Assert.Equal(enabled ? Facts : default, resolver.ResolveStatic(42,42,default).Facts);
        Assert.Equal(enabled ? Facts : default, resolver.ResolveEffect(43,43).Facts);
        Assert.Equal(default, resolver.ResolveEffect(42,42).Facts);
        Assert.Equal(MountTable.MountBody(42,0) != ushort.MaxValue, resolver.IsMounted(1,42,0));
        int sink = 0;
        void Read()
        {
            for (int i = 0; i < 10000; i++)
            {
                sink += resolver.ResolveStatic(42,42,default).Facts.CotExtent.MaxZ;
                sink += resolver.ResolveEffect(43,43).Facts.EffectPivot.X;
            }
        }
        AllocationAssert.Zero(Read, setup: () => sink = 0);
        Assert.Equal(enabled ? 370000 : 0, sink);
    }

    [Fact]
    public void Schema1_literal_payload_and_default_writer_remain_byte_identical()
    {
        // Independently specified old row: graphic 0x1234, effect context, point (-3,4), explicit light off.
        var bytes = new byte[52];
        bytes[0]=0x34; bytes[1]=0x12; bytes[2]=1; bytes[4]=0x10; bytes[5]=1;
        bytes[24]=0xFD; bytes[25]=0xFF; bytes[26]=4;
        var old = new RenderMetadataTable(RenderMetadataFamily.Statics,1,52,Hash,bytes,[]);
        var rows = RenderStaticFile.Read(old);
        var facts = rows.Find(0x1234,RenderContext.Effect);
        Assert.Equal(StaticVisualFields.LightEnabled | StaticVisualFields.LightPoint, facts.Fields);
        Assert.False(facts.LightEnabled);
        Assert.Equal(new StaticPixelPoint(-3,4), facts.LightPoint);
        Assert.Equal(RenderMetadataFile.Encode(old), RenderMetadataFile.Encode(RenderStaticFile.Table(rows,Hash)));
        bytes[5] |= 0x20; // A schema-2 bit is illegal even when its payload is zero in a schema-1 row.
        Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(new(RenderMetadataFamily.Statics,1,52,Hash,bytes,[])));
    }

    [Fact]
    public void Schema2_appends_payload_after_unchanged_reserved_schema1_prefix()
    {
        var table = RenderStaticFile.Table(new([new(42,RenderContext.Effect,Facts)]),Hash);
        Assert.Equal(2,table.Schema);
        Assert.Equal(80U,table.Stride);
        Assert.Equal(new byte[8],table.Rows.Slice(44,8).ToArray());
        Assert.Equal(-31,BinaryPrimitives.ReadInt16LittleEndian(table.Rows[52..]));
        Assert.Equal(23,BinaryPrimitives.ReadInt16LittleEndian(table.Rows[56..]));
        Assert.Equal(-7,BinaryPrimitives.ReadInt16LittleEndian(table.Rows[60..]));
        Assert.Equal(-2,BinaryPrimitives.ReadInt16LittleEndian(table.Rows[64..]));
        Assert.Equal(2,table.Rows[68]); Assert.Equal(2,table.Rows[69]); Assert.Equal(1,table.Rows[70]);
        Assert.Equal(-3,BinaryPrimitives.ReadInt16LittleEndian(table.Rows[72..]));
        Assert.Equal(Facts,RenderStaticFile.Read(RenderStaticFile.Decode(RenderMetadataFile.Encode(table))).Find(42,RenderContext.Effect));
    }

    [Fact]
    public void Mixed_schema2_rows_validate_dependencies_and_refuse_array_payload()
    {
        var old = new StaticVisualFacts { Fields = StaticVisualFields.LightPoint, LightPoint = new(3,4) };
        var source = new RenderStaticTable([new(42,RenderContext.Effect,Facts),new(1,RenderContext.World,old)]);
        var dependency = new RenderMetadataDependency(RenderDependencyKind.ArtContent,42,Hash);
        var table = RenderStaticFile.Table(source,Hash,[dependency]);
        Assert.Equal(2,table.Schema);
        Assert.Equal(new byte[28],table.Rows.Slice(52,28).ToArray());
        Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(table));
        Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(table,(_,_)=>new string('b',64)));
        Assert.Equal(source.Rows.ToArray(),RenderStaticFile.Read(RenderStaticFile.Decode(RenderMetadataFile.Encode(table)),(_,_)=>Hash).Rows.ToArray());
        var arrays = new RenderMetadataTable(table.Family,table.Schema,table.Stride,Hash,table.Rows,table.Dependencies,[0]);
        Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(arrays,(_,_)=>Hash));
    }

    [Theory]
    [InlineData(3,1)] [InlineData(44,1)] [InlineData(51,1)] [InlineData(68,3)] [InlineData(69,3)]
    [InlineData(70,2)] [InlineData(71,1)] [InlineData(76,1)] [InlineData(79,1)] [InlineData(6,0x80)]
    public void Schema2_malformed_row_disables_whole_family(int offset, byte value)
    {
        var table = RenderStaticFile.Table(new([new(42,RenderContext.Effect,Facts)]),Hash);
        var rows = table.Rows.ToArray(); rows[offset]=value;
        var bad = new RenderMetadataTable(table.Family,table.Schema,table.Stride,Hash,rows,[]);
        Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(bad));
        string path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".bin");
        try
        {
            File.WriteAllBytes(path,RenderMetadataFile.Encode(bad));
            Assert.Same(RenderStaticTable.Empty,RenderStaticFile.Load(path,out var reason));
            Assert.NotNull(reason);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Schema2_rejects_unused_payload_overlap_interval_and_unknown_schema_or_stride()
    {
        void Reject(StaticVisualFacts facts) => Assert.Throws<InvalidDataException>(() => new RenderStaticTable([new(1,RenderContext.Effect,facts)]));
        Reject(Facts with { Fields = Added & ~StaticVisualFields.EffectOrigin });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.EffectPivot });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.ContactAlignment });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.CotExtent });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.RoofRole });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.ShadowCaster });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.ShadowOrigin });
        Reject(Facts with { Fields = Added & ~StaticVisualFields.PhaseEligible });
        Reject(Facts with { ClearFields = StaticVisualFields.EffectPivot });
        Reject(Facts with { CotExtent = new(1,-1) });
        var table = RenderStaticFile.Table(new([new(42,RenderContext.Effect,Facts)]),Hash);
        foreach (var pair in new (ushort Schema, uint Stride)[] { (3,80), (1,80), (2,52) })
        {
            var bad = new RenderMetadataTable(table.Family,pair.Schema,pair.Stride,Hash,new byte[pair.Stride],[]);
            Assert.Throws<InvalidDataException>(() => RenderStaticFile.Read(bad));
            Assert.Throws<InvalidDataException>(() => RenderStaticFile.Decode(RenderMetadataFile.Encode(bad)));
        }
    }
}
