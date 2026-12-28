using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public sealed class DeviceDisposalTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Growth_Uses_Unconditional_Ordinary_Texture_Release(bool devTools)
    {
        string directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "src/Uo.Render/PageResidency.cs")))
            directory = Directory.GetParent(directory)?.FullName ?? throw new InvalidOperationException("Repository not found");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, "src/Uo.Render/PageResidency.cs")),
            new CSharpParseOptions(preprocessorSymbols: devTools ? new[] { "CUO_DEVTOOLS" } : Array.Empty<string>()));
        var grow = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "Grow");
        var release = Assert.Single(grow.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "SDL_ReleaseGPUTexture" && i.ArgumentList.Arguments.Last().ToString() == "Texture"));
        Assert.Same(grow.Body, release.Parent.Parent);
        Assert.DoesNotContain("RetainDiagnosticTexture", grow.ToFullString());
        string observer = File.ReadAllText(Path.Combine(directory, "src/Uo.Render/Diagnostics/PageResidency.Retirement.cs"));
        Assert.DoesNotContain("SDL_ReleaseGPUTexture", observer);
    }

    [Fact]
    public void Actual_Residency_Disposal_Body_Releases_Owned_Handles_When_Readback_Throws()
    {
        string directory = AppContext.BaseDirectory;
        string path;
        while (!File.Exists(path = Path.Combine(directory, "src", "Uo.Render", "PageResidency.cs")))
            directory = Directory.GetParent(directory)?.FullName ?? throw new InvalidOperationException("Repository not found");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(preprocessorSymbols: new[] { "CUO_DEVTOOLS" }));
        string body = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.ValueText == "PageResidency").Members.OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "Dispose").Body.ToFullString();
        // Compile the production control flow with recording native calls. This exercises its exceptional path
        // without manufacturing GPU handles or calling SDL against a missing device.
        string source = """
            using System;
            public class Fixture
            {
                public static string Events = "";
                static class Diagnostics
                {
                    internal static class ArtStarvationCheck
                    {
                        internal static void Flush(object owner) => Events += "flush;";
                    }
                }
                bool _disposed;
                IntPtr _device;
                IntPtr[] _staging = { (IntPtr)1 };
                IntPtr Texture = (IntPtr)2;
                class Owner { public bool DeviceIsLost = false; }
                Owner _owner = new();
                void DisposeMipReadback() { Events += "readback;"; throw new InvalidOperationException("map failed"); }
                static void SDL_ReleaseGPUTransferBuffer(IntPtr device, IntPtr buffer) => Events += "staging;";
                static void SDL_ReleaseGPUTexture(IntPtr device, IntPtr texture) => Events += "texture;";
                public void Dispose()
            """ + body + """
                public static string Run()
                {
                    var fixture = new Fixture();
                    try { fixture.Dispose(); } catch (InvalidOperationException) { Events += "reported;"; }
                    fixture.Dispose();
                    return Events;
                }
            }
            """;
        var assembly = Assembly.Load(ReleaseDiagnosticsTests.Compile(source, "CUO_DEVTOOLS"));
        Assert.Equal("flush;readback;staging;texture;reported;", assembly.GetType("Fixture").GetMethod("Run").Invoke(null, null));
    }
}
