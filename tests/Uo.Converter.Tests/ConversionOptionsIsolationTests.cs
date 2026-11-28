using Xunit;

namespace Uo.Converter.Tests;

public sealed class ConversionOptionsIsolationTests
{
    [Fact]
    public async Task Conversion_Options_Belong_To_The_Invocation()
    {
        int threads = ConvertOptions.Threads;
        var facets = ConvertOptions.Facets;
        try
        {
            ConvertOptions.Threads = 3;
            ConvertOptions.Facets = [0];
            await Task.Run(() =>
            {
                Assert.Equal(3, ConvertOptions.Threads);
                ConvertOptions.Threads = 1;
                ConvertOptions.Facets = [2];
                Parallel.For(0, 4, _ =>
                {
                    Assert.Equal(1, ConvertOptions.Par.MaxDegreeOfParallelism);
                    Assert.True(ConvertOptions.Facets!.SetEquals([2]));
                });
            });
            Assert.Equal(3, ConvertOptions.Threads);
            Assert.True(ConvertOptions.Facets!.SetEquals([0]));
        }
        finally
        {
            ConvertOptions.Threads = threads;
            ConvertOptions.Facets = facets;
        }
    }

}
