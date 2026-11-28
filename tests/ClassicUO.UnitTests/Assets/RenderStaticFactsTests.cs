using System;
using System.IO;
using System.Linq;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderStaticFactsTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    public void Conditional_vegetation_flags_survive_binary_overlay_and_clear(int classification)
    {
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.Classification, Classification = (StaticClassification)classification };
        var table = RenderStaticFile.Read(RenderStaticFile.Table(new([new(42, RenderContext.World, facts)]), new string('a',64)));
        Assert.Equal(facts, table.Find(42, RenderContext.World));
        Assert.Equal(facts, new StaticVisualFacts().Overlay(facts));
        var clear = new StaticVisualFacts { ClearFields = StaticVisualFields.Classification };
        Assert.Equal(clear, facts.Overlay(clear));
        Assert.Throws<InvalidDataException>(() => new RenderStaticTable([new(42, RenderContext.World, facts with { Classification = (StaticClassification)16 })]));
    }

    [Fact]
    public void Every_static_field_honors_explicit_zero_and_clear_without_retaining_original_payload()
    {
        var original = new StaticVisualFacts
        {
            Fields = StaticVisualFields.All, Classification = StaticClassification.Cave, Tree = TreePresentation.Plain,
            Field = FieldVisualClass.Fire, Chair = new(1,2,3,4,5,6,true), LightEnabled = true, LightShape = 2,
            LightColor = new(9,true), LightClass = LightClass.Surface, LightPoint = new(-3,4), LightExtent = new(-2,8),
            Facing = StaticFacing.Both, Cot = CotOverride.Exempt, FieldReplacement = new(10,20)
        };
        var zero = new StaticVisualFacts { Fields = StaticVisualFields.All };
        var clear = new StaticVisualFacts { ClearFields = StaticVisualFields.All };
        Assert.Equal(zero,original.Overlay(zero));
        Assert.Equal(clear,original.Overlay(clear));
        Assert.Equal(original,clear.Overlay(original));
        Assert.Equal(original,original.Overlay(default));
        var source = new RenderStaticRecord[] { new(1, RenderContext.World, original) };
        var table = new RenderStaticTable(source);
        source[0] = default;
        Assert.Equal(original,table.Find(1,RenderContext.World));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Missing_or_invalid_family_is_admitted_only_as_complete_fallback(bool statics)
    {
        string path = Path.Combine(Path.GetTempPath(), "render-family-" + Guid.NewGuid().ToString("N"), "table.bin");
        try
        {
            string reason;
            if (statics) Assert.Same(RenderStaticTable.Empty, RenderStaticFile.Load(path, out reason));
            else Assert.Same(RenderSeasonTable.Empty, RenderSeasonFile.Load(path, out reason));
            Assert.Null(reason);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, [1, 2, 3]);
            if (statics) Assert.Same(RenderStaticTable.Empty, RenderStaticFile.Load(path, out reason));
            else Assert.Same(RenderSeasonTable.Empty, RenderSeasonFile.Load(path, out reason));
            Assert.NotNull(reason);
            var dependency = new RenderMetadataDependency(RenderDependencyKind.ArtContent,1,new string('b',64));
            var table = statics
                ? RenderStaticFile.Table(new([new(1,RenderContext.World,new(){Fields=StaticVisualFields.LightShape,LightShape=2})]),new string('a',64),[dependency])
                : RenderSeasonFile.Table(new([new(GraphicKind.Static,1,3,new(SeasonVisualFields.Replacement,0,false))]),new string('a',64),[dependency]);
            byte[] bytes = RenderMetadataFile.Encode(table);
            File.WriteAllBytes(path,bytes);
            if (statics)
            {
                Assert.Same(RenderStaticTable.Empty,RenderStaticFile.Load(path,out reason,(_,_)=>new string('c',64)));
                Assert.NotNull(reason);
                Assert.Equal(2,RenderStaticFile.Load(path,out reason,(_,_)=>new string('b',64)).Find(1,RenderContext.World).LightShape);
            }
            else
            {
                Assert.Same(RenderSeasonTable.Empty,RenderSeasonFile.Load(path,out reason,(_,_)=>new string('c',64)));
                Assert.NotNull(reason);
                Assert.True(RenderSeasonFile.Load(path,out reason,(_,_)=>new string('b',64)).Find(GraphicKind.Static,1,3).HasReplacement);
            }
            Assert.Null(reason);
            bytes[^1]=1;
            File.WriteAllBytes(path,bytes);
            if (statics) Assert.Same(RenderStaticTable.Empty,RenderStaticFile.Load(path,out reason,(_,_)=>new string('b',64)));
            else Assert.Same(RenderSeasonTable.Empty,RenderSeasonFile.Load(path,out reason,(_,_)=>new string('b',64)));
            Assert.NotNull(reason);
        }
        finally { if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path), true); }
    }

    [Fact]
    public void Original_drawn_clear_and_effect_context_preserve_field_precedence()
    {
        var original=new StaticVisualFacts {Fields=StaticVisualFields.LightShape|StaticVisualFields.LightPoint,LightShape=7,LightPoint=new(3,4)};
        var drawn=new StaticVisualFacts {Fields=StaticVisualFields.LightShape,LightShape=0,ClearFields=StaticVisualFields.LightPoint};
        var m=new RenderMetadata([], [new(1,RenderContext.World,original),new(2,RenderContext.World,drawn)], []);
        var f=m.ResolveStatic(1,2,default);
        Assert.True(f.Has(StaticVisualFields.LightShape));
        Assert.Equal(0,f.LightShape);
        Assert.False(f.Has(StaticVisualFields.LightPoint));
        Assert.Equal(StaticVisualFields.LightPoint,f.ClearFields);
        Assert.Equal(default,m.ResolveStatic(1,2,default,RenderContext.Effect));
        Assert.Equal(original,m.ResolveStatic(1,1,default));
    }

    [Fact]
    public void Resident_static_and_season_lookup_allocates_zero_when_warm()
    {
        var m=new RenderMetadata([], [new(1,RenderContext.World,new(){Fields=StaticVisualFields.LightShape,LightShape=2})],
            [new(GraphicKind.Static,1,3,new(SeasonVisualFields.Replacement,0,false))]);
        int sink=0;
        void Read() { for(int i=0;i<10000;i++) {sink+=m.ResolveStatic(1,1,default).LightShape;sink+=m.ResolveSeason(GraphicKind.Static,1,3).Replacement;} }
        Read();
        AllocationAssert.AtMost(0, () =>
        {
            Read();
        }, setup: () => sink = 20000);
        Assert.Equal(40000,sink);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Family_binary_rejects_reserved_unused_unsorted_and_array_payload(bool statics)
    {
        var s=new RenderStaticTable([new(1,RenderContext.World,new(){Fields=StaticVisualFields.LightShape,LightShape=2}),new(2,RenderContext.World,new(){Fields=StaticVisualFields.LightEnabled,LightEnabled=false})]);
        var w=new RenderSeasonTable([new(GraphicKind.Land,1,0,new(SeasonVisualFields.Replacement,0,false)),new(GraphicKind.Land,2,0,new(SeasonVisualFields.Visible,0,false))]);
        var table=statics ? RenderStaticFile.Table(s,new string('a',64)) : RenderSeasonFile.Table(w,new string('a',64));
        void Read(RenderMetadataTable t) { if(statics) RenderStaticFile.Read(t);else RenderSeasonFile.Read(t); }
        Read(table);
        var rows=table.Rows.ToArray();
        rows[^1]=1;
        Assert.Throws<InvalidDataException>(()=>Read(new(table.Family,table.Schema,table.Stride,table.SourceSetSha256,rows,[])));
        rows=table.Rows.ToArray();
        rows.AsSpan(0,(int)table.Stride).CopyTo(rows.AsSpan((int)table.Stride));
        Assert.Throws<InvalidDataException>(()=>Read(new(table.Family,table.Schema,table.Stride,table.SourceSetSha256,rows,[])));
        Assert.Throws<InvalidDataException>(()=>Read(new(table.Family,table.Schema,table.Stride,table.SourceSetSha256,table.Rows,[],[1])));
        var dependency=new RenderMetadataDependency(RenderDependencyKind.ArtContent,1,new string('b',64));
        var bound=new RenderMetadataTable(table.Family,table.Schema,table.Stride,table.SourceSetSha256,table.Rows,[dependency]);
        Assert.Throws<InvalidDataException>(()=>Read(bound));
        if(statics) RenderStaticFile.Read(bound,(_,_)=>new string('b',64));else RenderSeasonFile.Read(bound,(_,_)=>new string('b',64));
    }

    [Fact]
    public void Invalid_value_masks_and_namespaces_fail_before_admission()
    {
        Assert.Throws<InvalidDataException>(()=>new RenderStaticTable([new(0,(RenderContext)3,default)]));
        Assert.Throws<InvalidDataException>(()=>new RenderStaticTable([new(0,RenderContext.World,new(){LightShape=2})]));
        Assert.Throws<InvalidDataException>(()=>new RenderStaticTable([new(0,RenderContext.World,new(){Fields=StaticVisualFields.Cot,ClearFields=StaticVisualFields.Cot})]));
        Assert.Throws<InvalidDataException>(()=>new RenderSeasonTable([new(GraphicKind.Land,0x4000,0,default)]));
        Assert.Throws<InvalidDataException>(()=>new RenderSeasonTable([new(GraphicKind.Static,0,5,default)]));
        Assert.Throws<InvalidDataException>(()=>new RenderStaticTable(Enumerable.Repeat(new RenderStaticRecord(1,RenderContext.World,default),RenderMetadataFile.MaxRows+1)));
    }
}
