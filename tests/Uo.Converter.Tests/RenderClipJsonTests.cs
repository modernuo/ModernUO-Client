using System;
using System.IO;
using System.Linq;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderClipJsonTests
{
    [Fact]
    public void Clips_is_an_additive_family_without_renumbering_existing_families()
    {
        Assert.Equal("Clips", Enum.GetName(typeof(RenderMetadataFamily), 8));
        Assert.Equal(7, (int)RenderMetadataFamily.Placements);
        Assert.NotNull(typeof(RenderMetadata).GetMethod("ResolveClip"));
    }

    private static readonly string Hash = new('a', 64);

    [Fact]
    public void Overlay_clear_zero_and_context_follow_static_rules()
    {
        var origin = new ClipVisualFacts { Fields = ClipVisualFields.Origin | ClipVisualFields.Cover,
            Origin = new(40, -20), Cover = new(-2, 32) };
        var drawn = new ClipVisualFacts { Fields = ClipVisualFields.Origin, ClearFields = ClipVisualFields.Cover };
        var clips = new RenderClips([new(1, RenderContext.World, origin), new(2, RenderContext.World, drawn)]);
        var metadata = new RenderMetadata(RenderMetadata.Empty, clips);
        Assert.Equal(drawn, metadata.ResolveClip(1, 2));
        Assert.Equal(origin, metadata.ResolveClip(1, 1));
        Assert.Equal(default, metadata.ResolveClip(1, 2, RenderContext.Effect));
        Assert.Equal(origin, origin.Overlay(default));
        Assert.Equal(origin, drawn.Overlay(origin));
    }

    [Fact]
    public void Binary_roundtrip_binds_shared_profiles_and_retains_empty_faces()
    {
        var profiles = RenderPoseFile.ProfilesTable(new([new(7, footprint: [new(0,0),new(256,0),new(256,256),new(0,256)])]), Hash);
        var values = new RenderClips([new(9, RenderContext.World, new() { Fields = ClipVisualFields.All,
            Profile = 7, Faces = new([]), Origin = new(-3, 4), Cover = new(0, 42) })], RenderPoseFile.ReadProfiles(profiles));
        var table = RenderClipFile.Table(values, Hash, profiles);
        var read = RenderClipFile.Read(RenderMetadataFile.Decode(RenderMetadataFile.Encode(table), RenderMetadataFamily.Clips, 1, RenderClipFile.Stride), profiles);
        var fact = read.Find(9, RenderContext.World);
        Assert.Equal(7U, fact.Profile); Assert.Empty(fact.Faces.Segments.ToArray()); Assert.Equal(new(-3, 4), fact.Origin);
        Assert.Throws<InvalidDataException>(() => RenderClipFile.Read(table));
        var changed = RenderPoseFile.ProfilesTable(new([new(7, footprint: [new(0,0),new(128,0),new(128,256),new(0,256)])]), Hash);
        Assert.Throws<InvalidDataException>(() => RenderClipFile.Read(table, changed));
        byte[] rows = table.Rows.ToArray(); rows[40] = 1;
        Assert.Throws<InvalidDataException>(() => RenderClipFile.Read(new(RenderMetadataFamily.Clips, 1, RenderClipFile.Stride, Hash, rows, table.Dependencies, table.Arrays), profiles));
    }

    [Fact]
    public void Json_is_strict_deterministic_and_roundtrips_clear_and_empty()
    {
        const string input = """{"renderMetadata":1,"kind":"clips","records":[{"graphic":9,"faces":[],"cover":[-2,40]},{"graphic":1,"origin":[0,0],"clear":["cover"]}]}""";
        var table = RenderClipJson.Parse(input);
        string exported = RenderClipJson.Export(RenderClipFile.Read(table));
        Assert.Equal(RenderMetadataFile.Encode(table), RenderMetadataFile.Encode(RenderClipJson.Parse(exported)));
        Assert.Throws<InvalidDataException>(() => RenderClipJson.Parse(input.Replace("\"faces\":[]", "\"faces\":[],\"placement\":0")));
        Assert.Throws<InvalidDataException>(() => RenderClipJson.Parse(input.Replace("\"origin\":[0,0]", "\"cover\":[0,0]")));
        Assert.Throws<InvalidDataException>(() => RenderClipJson.Parse(input.Replace("[-2,40]", "[40,-2]")));
    }

    [Fact]
    public void Segment_caps_degenerate_faces_and_missing_profiles_refuse()
    {
        Assert.Throws<InvalidDataException>(() => new RenderClipFaces([new(new(0,0), new(0,0))]));
        Assert.Throws<InvalidDataException>(() => new RenderClipFaces(Enumerable.Repeat(new RenderWallFace(new(0,0),new(256,0)),33).ToArray()));
        Assert.Throws<InvalidDataException>(() => new RenderClips([new(1,RenderContext.World,new(){Fields=ClipVisualFields.Profile,Profile=1})]));
        Assert.Throws<InvalidDataException>(() => new RenderClips([new(1,RenderContext.World,new(){Origin=new(1,0)})]));
    }

    [Fact]
    public void Converter_exposes_install_free_clip_stage()
    {
        Assert.NotNull(typeof(RenderMetadataConvert).Assembly.GetType("Uo.Converter.RenderClipCommands"));
    }

    [Fact]
    public void Install_free_stage_compiles_verifies_preserves_and_detects_corruption()
    {
        string root=Path.Combine(Path.GetTempPath(),"clip-cli-"+Guid.NewGuid().ToString("N"));
        string pack=Path.Combine(root,"pack"),input=Path.Combine(root,"input");
        try
        {
            Directory.CreateDirectory(input);
            File.WriteAllText(Path.Combine(input,"clips.json"),"""{"renderMetadata":1,"kind":"clips","records":[{"graphic":42,"cover":[0,40]}]}""");
            RenderMetadataConvert.BuildItems(pack,RenderMetadataJson.Parse(RenderMetadataJson.Export(RenderMetadataConvert.DefaultItems())));
            byte[] items=File.ReadAllBytes(Path.Combine(pack,RenderMetadataFile.ItemsFileName));
            string[] args=["--only","render-clips","--out",pack,"--render-metadata",input];
            Assert.True(RenderClipCommands.TryRun(args,out int exit)); Assert.Equal(0,exit);
            Assert.Equal(items,File.ReadAllBytes(Path.Combine(pack,RenderMetadataFile.ItemsFileName)));
            Assert.True(RenderClipCommands.TryRun([..args,"--verify-only"],out exit)); Assert.Equal(0,exit);
            File.WriteAllBytes(Path.Combine(pack,RenderClipFile.FileName),[1,2,3]);
            Assert.True(RenderClipCommands.TryRun([..args,"--verify-only"],out exit)); Assert.Equal(1,exit);
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public void Clip_stage_reuses_reviewed_profiles_by_name_and_binds_the_installed_bytes()
    {
        string root=Path.Combine(Path.GetTempPath(),"clip-profile-cli-"+Guid.NewGuid().ToString("N"));
        string pack=Path.Combine(root,"pack"),input=Path.Combine(root,"input");
        try
        {
            Directory.CreateDirectory(input);
            const string json="""{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"counter","status":"reviewed","footprint":[[0,0],[128,0],[128,128],[0,128]]}]}""";
            var source=new RenderPoseContent([]);
            var bundle=RenderPoseJson.Compile(RenderPoseJson.EmptyPoses,json,source);
            RenderPoseConvert.Build(pack,bundle,source);
            byte[] before=File.ReadAllBytes(Path.Combine(pack,RenderPoseFile.ProfilesPath));
            File.WriteAllText(Path.Combine(input,"clips.json"),"""{"renderMetadata":1,"kind":"clips","records":[{"graphic":42,"profile":"counter","cover":[0,40]}]}""");
            string[] args=["--only","render-clips","--out",pack,"--render-metadata",input];
            Assert.True(RenderClipCommands.TryRun(args,out int exit)); Assert.Equal(0,exit);
            Assert.Equal(before,File.ReadAllBytes(Path.Combine(pack,RenderPoseFile.ProfilesPath)));
            var manifest=ManifestFileIo.Read(Path.Combine(pack,"manifest.json"));
            var capability=manifest.RenderMetadata.Single(d=>d.Path==RenderClipFile.FileName);
            Assert.Equal(RenderPoseFile.ProfileHash(bundle.Profiles),capability.Dependencies.Single().Sha256);
            RenderClipConvert.Verify(pack);
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
