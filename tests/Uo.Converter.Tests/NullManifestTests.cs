using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>A manifest.json that is only the JSON value null is refused with a message.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class NullManifestTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    private string Folder()
    {
        string dir = _t.Dir("pack");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), "null");
        return dir;
    }

    [Fact]
    public void Read_refuses_it() =>
        FluentActions.Invoking(() => ManifestFileIo.Read(Path.Combine(Folder(), "manifest.json")))
            .Should().Throw<InvalidDataException>().WithMessage("*holds null*");

    [Fact]
    public void Previous_refuses_it()
    {
        string dir = Folder();
        FluentActions.Invoking(() => PreviousPack.Open(dir, _t.Dir("out"), new HashSet<string> { "art" }))
            .Should().Throw<PreviousPackException>().WithMessage("*holds null*");
    }

    [Fact]
    public void A_run_into_that_folder_refuses_it()
    {
        string dir = Folder();
        var error = Console.Error;
        var said = new StringWriter();
        try
        {
            Console.SetError(said);
            ConverterCommand.Run("--uo", _t.Dir("no-install"), "--out", dir, "--debug", _t.Dir("debug")).Should().Be(1);
        }
        finally { Console.SetError(error); }
        said.ToString().Should().Contain("holds null");
        File.ReadAllText(Path.Combine(dir, "manifest.json")).Should().Be("null");
    }
}
