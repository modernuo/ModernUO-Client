using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderEnclosureJsonTests
{
    [Fact]
    public void FrozenConstructorStillAcceptsDefaultSliceArgument()
    {
        var profile=new RenderProfile(1,default);
        Assert.Null(profile.Enclosure);
        Assert.Equal(1,RenderPoseFile.ProfilesTable(new([profile]),new string('a',64)).Schema);
    }

    [Fact]
    public void BoundPackRoundTripsAndDanglingGroupEditCannotReplaceExistingFiles()
    {
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"cuo-enclosure-pack",System.Guid.NewGuid().ToString("N"));
        try
        {
            string pack=System.IO.Path.Combine(root,"pack"), input=System.IO.Path.Combine(root,"input");
            System.IO.Directory.CreateDirectory(pack); System.IO.Directory.CreateDirectory(input);
            var groups=new RenderGroupCatalog([new RenderGroupTemplate(7,[
                new(256,0,0,0,RenderGroupRole.Enclosure,1),new(300,8,0,0,RenderGroupRole.Enclosure,2),new(301,0,1,0,RenderGroupRole.Enclosure,3)])]);
            string json=RenderGroupJson.Export(groups);
            System.IO.File.WriteAllText(System.IO.Path.Combine(input,"groups.json"),json);
            RenderPlacementConvert.Run(pack,input,true,false,true);
            var source=RenderPoseCompilationTests.Source();
            var bundle=RenderPoseJson.Compile(RenderPoseJson.EmptyPoses,Profiles,source);
            RenderPoseConvert.Build(pack,bundle,source);
            Assert.NotNull(RenderPoseConvert.Verify(pack,source,bundle));
            byte[] before=System.IO.File.ReadAllBytes(System.IO.Path.Combine(pack,RenderGroupFile.FileName));
            string invalid=json.Replace("\"socket\": 2","\"socket\": 9");
            Assert.NotEqual(json,invalid);
            System.IO.File.WriteAllText(System.IO.Path.Combine(input,"groups.json"),invalid);
            Assert.Throws<System.IO.InvalidDataException>(() => RenderPlacementConvert.Run(pack,input,true,false,true));
            Assert.Equal(before,System.IO.File.ReadAllBytes(System.IO.Path.Combine(pack,RenderGroupFile.FileName)));
            Assert.NotNull(RenderPoseConvert.Verify(pack,source,bundle));
        }
        finally { if(System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root,true); }
    }

    [Theory]
    [InlineData(false,"000000000000000000000000030000006f6c64")]
    [InlineData(true,"000000000000000000000000030000006f6c6400010000")]
    public void OldProfilePayloadBytesAndLowestSchemaRemainExact(bool weapon, string hex)
    {
        var p=new RenderProfile(1,name:"old",weaponClass:weapon?WeaponActionClass.None:null);
        var table=RenderPoseFile.ProfilesTable(new([p]),new string('a',64));
        Assert.Equal(weapon?2:1,table.Schema);
        Assert.Equal(System.Convert.FromHexString(hex),table.Arrays.ToArray());
        Assert.Equal(table.Arrays.ToArray(),RenderPoseFile.ProfilesTable(RenderPoseFile.ReadProfiles(table),table.SourceSetSha256).Arrays.ToArray());
    }

    [Fact]
    public void SchemaThreeRejectsReservedPresenceAndAmbiguousBindings()
    {
        var source=RenderPoseCompilationTests.Source();
        var bundle=RenderPoseJson.Compile(RenderPoseJson.EmptyPoses,Profiles,source);
        var arrays=bundle.Profiles.Arrays.ToArray(); arrays[24]=2;
        var bad=new RenderMetadataTable(RenderMetadataFamily.Profiles,3,RenderPoseFile.ProfileStride,
            bundle.Profiles.SourceSetSha256,bundle.Profiles.Rows,[],arrays);
        Assert.Throws<System.IO.InvalidDataException>(() => RenderPoseFile.ReadProfiles(bad));
        Assert.Throws<System.IO.InvalidDataException>(() => RenderPoseJson.Compile(RenderPoseJson.EmptyPoses,
            Profiles.Replace("\"frontSocket\":2","\"frontSocket\":1"),source));
    }

    [Fact]
    public void PackBuildRefusesUnresolvedTemplateBeforeWritingEitherFile()
    {
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"cuo-enclosure-binding",System.Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(root);
            var source=RenderPoseCompilationTests.Source();
            var bundle=RenderPoseJson.Compile(RenderPoseJson.EmptyPoses,Profiles,source);
            Assert.Throws<System.IO.InvalidDataException>(() => RenderPoseConvert.Build(root,bundle,source));
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(root,RenderPoseFile.ProfilesPath)));
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(root,RenderPoseFile.PosesPath)));
        }
        finally { if(System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root,true); }
    }

    internal const string Profiles = """{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"case","status":"reviewed","enclosure":{"template":7,"contentSocket":1,"frontSocket":2,"rearSocket":3,"content":[0,0,512,512,0,20],"front":[0,480,512,512,0,20],"rear":[0,0,512,32,0,20]}}]}""";

    [Fact]
    public void EnclosureRoundTripsInSchemaThreeWhileOldProfilesKeepTheirSchema()
    {
        var source = RenderPoseCompilationTests.Source();
        var bundle = RenderPoseJson.Compile(RenderPoseJson.EmptyPoses, Profiles, source);
        Assert.Equal(3, bundle.Profiles.Schema);
        var exported = RenderPoseJson.Export(bundle, source);
        Assert.Contains("\"enclosure\"", exported.Profiles);
        var again = RenderPoseJson.Compile(exported.Poses, exported.Profiles, source);
        Assert.Equal(RenderMetadataFile.Encode(bundle.Profiles), RenderMetadataFile.Encode(again.Profiles));
        RenderPoseFile.ReadProfiles(RenderPoseFile.DecodeProfiles(RenderMetadataFile.Encode(bundle.Profiles)));
        var old = RenderPoseJson.Compile(RenderPoseJson.EmptyPoses, RenderPoseCompilationTests.Profiles, source);
        Assert.Equal(1, old.Profiles.Schema);
    }

    [Theory]
    [InlineData("\"rear\":[0,0,512,32,0,20]", "\"rear\":[0,0,512,32,20,20]")]
    [InlineData("\"front\":[0,480,512,512,0,20]", "\"front\":[0,480,512,512,0,20],\"extra\":0")]
    [InlineData("\"content\":[0,0,512,512,0,20]", "\"content\":[512,0,0,512,0,20]")]
    public void InvalidGeometryAndUnknownKeysAreRefused(string before, string after)
        => Assert.ThrowsAny<System.IO.InvalidDataException>(() => RenderPoseJson.Compile(
            RenderPoseJson.EmptyPoses, Profiles.Replace(before, after), RenderPoseCompilationTests.Source()));
}
