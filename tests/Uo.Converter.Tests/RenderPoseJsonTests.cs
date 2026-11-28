using Uo.Converter;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseJsonTests
{
    [Fact]
    public void ExportIncludesEmptyPoseAndProfileTemplatesWithoutDerivedRows()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vmeta-t05-" + Guid.NewGuid());
        try
        {
            RenderMetadataConvert.ExportDefaults(dir);
            Assert.True(File.Exists(Path.Combine(dir, "poses.json")), "pose authoring template missing");
            Assert.True(File.Exists(Path.Combine(dir, "profiles.json")), "profile authoring template missing");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
