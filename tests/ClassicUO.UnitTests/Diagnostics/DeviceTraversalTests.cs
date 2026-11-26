using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public sealed class DeviceTraversalTests
{
    [Fact]
    public void Diagnostic_Mesh_Trace_Requires_An_Actually_Submitted_Layer()
    {
        string directory = AppContext.BaseDirectory;
        const string file = "src/ClassicUO.Client/Game/Scenes/RenderLists.cs";
        while (!File.Exists(Path.Combine(directory, file)))
            directory = Directory.GetParent(directory)?.FullName ?? throw new InvalidOperationException("Repository not found");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, file)),
            new CSharpParseOptions(preprocessorSymbols: new[] { "CUO_DEVTOOLS" }));
        var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == "DrawMeshLayersDiagnostic");
        var record = Assert.Single(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "DeviceFixture.RecordLegacyMesh"));
        var guard = Assert.IsType<IfStatementSyntax>(record.Parent.Parent);
        Assert.Equal("submitted > 0", guard.Condition.ToString());
        Assert.Contains("int submitted = DrawMeshLayer", method.ToFullString());
    }

    [Theory]
    [InlineData("src/ClassicUO.Client/Game/Scenes/RenderLists.cs", "DrawWorldRenderListNormal", "DeviceFixture")]
    [InlineData("src/ClassicUO.Client/Game/Scenes/RenderLists.cs", "HasWorldEffectsNormal", "DeviceFixture")]
    [InlineData("src/ClassicUO.Client/Game/Scenes/RenderLists.cs", "DrawEffectRenderListNormal", "DeviceFixture")]
    [InlineData("src/Uo.Render/ChunkStore.cs", "BuildDrawListNormal", "_device")]
    public void Normal_Traversal_Has_No_Device_Diagnostic_Work(string file, string method, string forbidden)
    {
        string directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, file)))
            directory = Directory.GetParent(directory)?.FullName ?? throw new InvalidOperationException("Repository not found");
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(directory, file)),
            new CSharpParseOptions(preprocessorSymbols: new[] { "CUO_DEVTOOLS" }));
        var normal = Assert.Single(tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText == method));
        Assert.DoesNotContain(forbidden, normal.Body.ToFullString());
        Assert.True(normal.DescendantNodes().Any(n => n is ForStatementSyntax or ForEachStatementSyntax));
    }
}
