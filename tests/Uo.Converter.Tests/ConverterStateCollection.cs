using Xunit;

namespace Uo.Converter.Tests;

// The frozen MUL loaders and animation/page codecs retain process-wide buffers, file handles and caches.
// Install/legacy tests also invoke the CLI, which changes TextConvert, GumpConvert and Verify configuration.
// DisableParallelization excludes other collections too, so even readers cannot observe those changes.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConverterStateCollection
{
    public const string Name = "Converter process state";
}
