using System.Linq;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Scenes;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(ClassicUO.UnitTests.Game.Scenes.DepthModelSwitchCollection))]
public sealed class TieReadyAdmissionTests
{
    // Catch moving activation back below the settle decision (bench-001749 frame621).
    // Inspect the compiled host boundary: running its device setup would require a native window.
    [Fact]
    public void HostActivatesMetadataBeforeSamplingRebakesAndNeverResamplesInTheDraw()
    {
        using var module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
        var scene = module.Types.Single(t => t.Name == nameof(GameScene));
        var draw = scene.Methods.Single(m => m.Name == "Draw" && m.Parameters.Count == 2);
        var calls = draw.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToList();
        var activation = Assert.Single(calls.Where(m => m.DeclaringType.Name == "GpuDepthKey" && m.Name == "Frame"));
        var rebakes = Assert.Single(calls.Where(m => m.Name == "get_Rebakes"));
        var settle = Assert.Single(calls.Where(m => m.DeclaringType.Name == "WorldSettleGate" && m.Name == "Begin"));
        Assert.True(calls.IndexOf(activation) < calls.IndexOf(rebakes));
        Assert.True(calls.IndexOf(rebakes) < calls.IndexOf(settle));
        var end = Assert.Single(draw.Body.Instructions.Where(i => i.Operand is MethodReference m &&
            m.DeclaringType.Name == "WorldSettleGate" && m.Name == "End"));
        Assert.Equal(OpCodes.Ldfld, end.Previous.OpCode);
        Assert.Equal("_landReadyHeld", Assert.IsAssignableFrom<FieldReference>(end.Previous.Operand).Name);
        Assert.Equal(OpCodes.Ldarg_0, end.Previous.Previous.OpCode);
        var gpuDraw = scene.Methods.Single(m => m.Name == "DrawWorldGpu" && !m.HasGenericParameters);
        Assert.DoesNotContain(gpuDraw.Body.Instructions, i => i.Operand is MethodReference m &&
            m.DeclaringType.Name == "GpuDepthKey" && m.Name == "Frame");
    }

    // A second sample must not turn an eviction's empty set into a ready explicit frame.
    [Fact]
    public void RepeatedSamplesBeforeReplacementDemandCannotAdmitExplicitEncoding()
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            var chunks = new ChunkStore(pack, new WorkerPool(0), 256);
            Assert.False(chunks.SetTieMetadataEnabled(true));
            for (int i = 0; i < 3; i++) Assert.False(chunks.SetTieMetadataEnabled(true));
            Assert.False(chunks.TieMetadataReady);
            // An explicitly established empty demand is complete; it is different from no demand walk.
            var empty = new RectI(0, 0, 0, 0);
            chunks.Update(1, empty, empty);
            Assert.True(chunks.SetTieMetadataEnabled(true));
        }
        finally { BakeJob.Pack = previous; }
    }
}
