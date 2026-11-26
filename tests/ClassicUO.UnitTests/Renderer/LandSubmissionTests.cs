#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Diagnostics.Rendering;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class LandSubmissionTests
{
    static Uo.Render.Renderer.FrameInput Frame() => new()
    {
        ChunkCount = 1, Instances = 4, TranslucentCount = 3,
        TransRuns = new[] { new TransRun { Start = 0, Count = 2, Blend = InstanceBlend.Normal },
            new TransRun { Start = 2, Count = 1, Blend = InstanceBlend.Multiply } }, TransRunCount = 2
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveCommandReferenceAcceptsBothStatesFromSameSnapshot(bool active)
    {
        var frame = Frame(); frame.LandClip = active;
        var reference = new LandSubmissionReference();
        reference.Begin(frame, 10, 20);
        Assert.Null(reference.Draw(4, 0, 20, false, false));
        Assert.Null(reference.Draw(2, 1, 20, true, false));
        Assert.Null(reference.Draw(1, 1, 22, true, true));
        Assert.Null(reference.End());
    }

    [Theory]
    [InlineData(3u, 0u, 20u, false, false)]
    [InlineData(4u, 1u, 20u, false, false)]
    [InlineData(4u, 0u, 21u, false, false)]
    [InlineData(4u, 0u, 20u, true, false)]
    [InlineData(4u, 0u, 20u, false, true)]
    public void LiveCommandReferenceRejectsChangedCountOrderUniformsOrPolicy(uint count, uint pass, uint start, bool translucent, bool effect)
    {
        var reference = new LandSubmissionReference(); reference.Begin(Frame(), 10, 20);
        Assert.NotNull(reference.Draw(count, pass, start, translucent, effect));
    }

    [Fact]
    public void MissingAllDrawsFailsInsteadOfReportingZeroMismatches()
    {
        var reference = new LandSubmissionReference(); reference.Begin(Frame(), 10, 20);
        Assert.NotNull(reference.End());
    }

    [Fact]
    public void LegacyReferenceRejectsReorderedTexturesAndMissingDraws()
    {
        var a = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var b = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var reference = new LandBatchReference();
        string Draw(Texture texture, int first, int count) => reference.Draw(texture, PrimitiveType.TriangleList, first * 4, 0, count * 4, 0, count * 2);
        reference.Begin(new[] { a, a, b, a }, 0, 4, 3);
        Assert.Null(reference.Upload(0, 17, 3));
        Assert.Null(Draw(a, 17, 2));
        Assert.False(reference.Complete);
        Assert.NotNull(Draw(a, 19, 1)); // actual b texture run was lost
        reference.Begin(new[] { a, a, b, a }, 0, 4, 3);
        Assert.Null(reference.Upload(0, 17, 3));
        Assert.Null(Draw(a, 17, 2)); Assert.Null(Draw(b, 19, 1));
        Assert.Null(reference.Upload(3, 0, 1)); // ring-buffer wrap
        Assert.Null(Draw(a, 0, 1));
        Assert.True(reference.Complete);
    }

    [Fact]
    public void QuadDrawRangeMapsNonzeroSourceSlicesAcrossUploadSplitsAndRingWrap()
    {
        var a = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var b = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var reference = new LandBatchReference();
        reference.Begin(new[] { a, b, a, a, b, b }, 1, 5, 3);
        Assert.Null(reference.Upload(1, 9, 3));
        Assert.Null(reference.Draw(b, PrimitiveType.TriangleList, 36, 0, 4, 0, 2));
        Assert.Null(reference.Draw(a, PrimitiveType.TriangleList, 40, 0, 8, 0, 4));
        Assert.False(reference.Complete);
        Assert.Null(reference.Upload(4, 0, 2));
        Assert.Null(reference.Draw(b, PrimitiveType.TriangleList, 0, 0, 8, 0, 4));
        Assert.True(reference.Complete);
        reference.Begin(new[] { a }, 0, 1, 3);
        Assert.NotNull(reference.Upload(1, 0, 1));
    }

    [Theory]
    [InlineData(PrimitiveType.TriangleStrip, 36, 0, 4, 0, 2)]
    [InlineData(PrimitiveType.TriangleList, 32, 0, 4, 0, 2)]
    [InlineData(PrimitiveType.TriangleList, 36, 1, 4, 0, 2)]
    [InlineData(PrimitiveType.TriangleList, 36, 0, 8, 0, 2)]
    [InlineData(PrimitiveType.TriangleList, 36, 0, 4, 6, 2)]
    [InlineData(PrimitiveType.TriangleList, 36, 0, 4, 0, 1)]
    public void QuadReferenceRejectsEveryChangedNativeRangeArgument(PrimitiveType primitive, int first, int min, int vertices, int index, int triangles)
    {
        var reference = new LandBatchReference(); reference.Begin(new Texture2D[1], 0, 1, 3);
        Assert.Null(reference.Upload(0, 9, 1));
        Assert.NotNull(reference.Draw(null!, primitive, first, min, vertices, index, triangles));
    }

    [Theory]
    [InlineData(5u, 0u, 0u)]
    [InlineData(6u, 1u, 0u)]
    [InlineData(6u, 0u, 1u)]
    public void GpuReferenceRejectsIncorrectNativeVertexOrInstanceOffsets(uint vertices, uint firstVertex, uint firstInstance)
    {
        Assert.NotNull(LandSubmissionReference.NativeRangeDifference(vertices, firstVertex, firstInstance));
        Assert.Null(LandSubmissionReference.NativeRangeDifference(6, 0, 0));
    }

    [Fact]
    public void VertexCheckerReportsTheFirstChangedByteBeyondVisibilityPayload()
    {
        var original = new UltimaBatcher2D.PositionNormalTextureColor4();
        var actual = original; LandClipVertex.Apply(ref actual, 1, 2, 3, 4);
        Assert.Equal(-1, LandVertexCheck.FirstDifference(original, actual));
        actual.Position0.Z = 100;
        Assert.True(LandVertexCheck.FirstDifference(original, actual) >= 0);
    }

    [Fact]
    public void ImmutableQueueReferenceDetectsLateGeometryOrderTextureAndPolicyChanges()
    {
        var reference = new LandQuadReference();
        var a = new UltimaBatcher2D.PositionNormalTextureColor4(); a.Position0.Z = 123;
        var b = a; b.Hue0.X = 4;
        void Reset()
        {
            reference.Reset();
            reference.Add(a, null!, DepthStencilState.Default, BlendState.AlphaBlend, "caster:42");
            reference.Add(b, null!, DepthStencilState.DepthRead, BlendState.Additive, "effect:43");
        }
        try
        {
            Reset();
            var clipped = a; LandClipVertex.Apply(ref clipped, 2, 2, 2, 2);
            Assert.Null(reference.Submit(clipped, null!, DepthStencilState.Default, BlendState.AlphaBlend));
            Assert.Null(reference.Submit(b, null!, DepthStencilState.DepthRead, BlendState.Additive));
            Assert.True(reference.Complete);
            Reset(); Assert.Contains("caster:42", reference.Submit(b, null!, DepthStencilState.Default, BlendState.AlphaBlend));
            Reset(); Assert.NotNull(reference.Submit(a, null!, DepthStencilState.DepthRead, BlendState.AlphaBlend));
            Reset(); Assert.NotNull(reference.Submit(a, null!, DepthStencilState.Default, BlendState.Opaque));
            Reset(); Assert.False(reference.Complete);
        }
        finally { reference.Reset(); }
    }

    [Fact]
    public void MeshReferenceRejectsChangedActualIndicesAndMissingRuns()
    {
        var reference = new LandMeshReference();
        var runs = new[] { new TextureRun { Start = 2, Count = 3 } };
        reference.Begin(runs, 24);
        runs[0].Start = 100;
        Assert.Null(reference.Draw(null!, 12, 6, 24));
        Assert.True(reference.Complete);
        reference.Begin(runs, 24);
        Assert.NotNull(reference.Draw(null!, 12, 6, 24));
        reference.Begin(runs, 24);
        Assert.False(reference.Complete);
    }

    [Fact]
    public void FrameSnapshotReportsChangedUsedTableAndBlendBytes()
    {
        var frame = Frame();
        frame.Table = new[] { new ChunkDraw { First = 42 } };
        frame.Translucent = new uint[] { 42, 43, 44 };
        var snapshot = new Uo.Render.Diagnostics.Rendering.LandFrameSnapshot();
        try
        {
            snapshot.Capture(in frame, 10);
            Assert.Null(snapshot.Difference(in frame));
            frame.Table[0].First++;
            Assert.Contains("frame-table", snapshot.Difference(in frame));
            frame.Table[0].First--;
            frame.TransRuns[0].Blend = InstanceBlend.NormalOrdered;
            Assert.Contains("blend-runs", snapshot.Difference(in frame));
        }
        finally { snapshot.Release(); }
    }

    [Fact]
    public void ActiveObjectPhaseRequiresClipTechniqueAndTheCompletedSurface()
    {
        var surface = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        Assert.True(UltimaBatcher2D.LandQueueCheck.MatchesPhase(0, "HueInstancedTechnique", null!, null!));
        Assert.False(UltimaBatcher2D.LandQueueCheck.MatchesPhase(2, "HueInstancedTechnique", surface, surface));
        Assert.True(UltimaBatcher2D.LandQueueCheck.MatchesPhase(2, "HueLandClipTechnique", surface, surface));
        Assert.False(UltimaBatcher2D.LandQueueCheck.MatchesPhase(2, "HueTechnique", surface, surface));
        Assert.False(UltimaBatcher2D.LandQueueCheck.MatchesPhase(2, "HueLandClipTechnique", null!, surface));
    }

    public static IEnumerable<object[]> EssentialHooks()
    {
        yield return new object[] { "client", "GameScene", "DrawWorld", "PrepareLandClip" };
        yield return new object[] { "client", "GameScene", "DrawWorldGpu", "PrepareLandClip" };
        yield return new object[] { "client", "RenderLists", "DrawRenderLists", "RecordLandSurface" };
        yield return new object[] { "client", "GameScene", "RecordLandSurface", "DrawLandSurface" };
        yield return new object[] { "client", "GameScene", "RecordLandSurface", "SetLandClip" };
        yield return new object[] { "client", "RenderLists", "DrawLandSurface", "SurfaceSubmitted" };
        yield return new object[] { "client", "GameScene", "SubmitLandOverlay", "SubmitLandRecording" };
        yield return new object[] { "client", "GameScene", "DrawWorldGpu", "SubmitLandOverlay" };
        yield return new object[] { "client", "GpuWorldRenderer", "DrawLandObject", "StampLandAnchors" };
        yield return new object[] { "gpu", "Renderer", "PrepareLandFrame", "PrepareLandClip" };
        yield return new object[] { "gpu", "Renderer", "RenderFrame", "SelectLandFrame" };
        yield return new object[] { "gpu", "Renderer", "SelectLandFrame", "PrepareLandFrame" };
        yield return new object[] { "gpu", "Renderer", "DrawPreparedFrame", "DrawLandPasses" };
        yield return new object[] { "gpu", "Renderer", "RenderPreparedFrame", "UploadLandAnchors" };
        yield return new object[] { "gpu", "Renderer", "BindLand", "BindLandResources" };
        yield return new object[] { "gpu", "Renderer", "BindLand", "Bound" };
        yield return new object[] { "gpu", "Renderer", "BindLandResources", "SDL_BindGPUFragmentSamplers" };
        yield return new object[] { "gpu", "Renderer", "BindLandResources", "SDL_BindGPUVertexStorageBuffers" };
        yield return new object[] { "gpu", "Renderer", "BindLandResources", "Storage" };
        yield return new object[] { "gpu", "Renderer", "BindLandResources", "Samplers" };
        yield return new object[] { "gpu", "Renderer", "DrawObjects", "DrawFramePrimitives" };
        yield return new object[] { "gpu", "Renderer", "DrawLand", "DrawFramePrimitives" };
        yield return new object[] { "gpu", "Renderer", "DrawLandPasses", "DrawFramePrimitives" };
        yield return new object[] { "gpu", "Renderer", "DrawFramePrimitives", "Draw" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawRangeLand", "BeginRange" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawRangeLand", "UploadRange" };
        yield return new object[] { "batch", "UltimaBatcher2D", "InternalDrawLand", "DrawLandQuad" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawLandQuad", "Draw" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawDirectIndexedLand", "Bound" };
        yield return new object[] { "batch", "LandQueueCheck", "CapturePending", "Queued" };
        yield return new object[] { "batch", "UltimaBatcher2D", "EndLandAnchor", "CapturePending" };
        yield return new object[] { "gpu", "Renderer", "BindLandResources", "PushLandUniforms" };
        yield return new object[] { "gpu", "Renderer", "PushLandUniforms", "SDL_PushGPUVertexUniformData" };
        yield return new object[] { "gpu", "Renderer", "PushLandUniforms", "Uniforms" };
        yield return new object[] { "gpu", "Renderer", "UploadLandAnchors", "SDL_UploadToGPUBuffer" };
        yield return new object[] { "gpu", "Renderer", "UploadLandAnchors", "AnchorUpload" };
        yield return new object[] { "batch", "LandQueueCheck", "EndObject", "CapturePending" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawRangeLand", "Upload" };
        yield return new object[] { "client", "GameScene", "RecordLandSurface", "Objects" };
        yield return new object[] { "client", "GameScene", "DrawWorld", "Begin" };
        yield return new object[] { "batch", "UltimaBatcher2D", "InternalDrawLand", "Bound" };
        yield return new object[] { "batch", "LandQueueCheck", "Bound", "MatchesPhase" };
        yield return new object[] { "client", "GameScene", "EmitLegacyItemRuns", "BeginObject" };
        yield return new object[] { "client", "GameScene", "EmitLegacyItemRuns", "EndObject" };
        yield return new object[] { "batch", "UltimaBatcher2D", "EndLandBatch", "SubmitLandBatchRecording" };
        yield return new object[] { "batch", "UltimaBatcher2D", "SubmitLandBatchRecording", "ReplayLand" };
        yield return new object[] { "batch", "UltimaBatcher2D", "FlushInstancesChecked", "InstanceUpload" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawInstancesChecked", "Bound" };
        yield return new object[] { "batch", "UltimaBatcher2D", "DrawResidentInstancesChecked", "Bound" };
        yield return new object[] { "batch", "LandQueueCheck", "Object", "BeginObservation" };
        yield return new object[] { "batch", "LandQueueCheck", "EndObject", "EndObservation" };
        yield return new object[] { "batch", "LandQueueCheck", "Flush", "InstanceQueued" };
        yield return new object[] { "batch", "LandQueueCheck", "Flush", "FlushInstancesChecked" };
        yield return new object[] { "batch", "LandQueueCheck", "Queued", "RecordedState" };
        yield return new object[] { "client", "EffectSpriteSink", "DrawLegacy", "Flush" };
        yield return new object[] { "client", "EffectSpriteSink", "DrawLightning", "Flush" };
        yield return new object[] { "client", "GameScene", "DrawLegacyResidentSlice", "DrawResidentInstancesChecked" };
        yield return new object[] { "client", "GameScene", "DrawWorld", "BeginLandBatch" };
        yield return new object[] { "client", "GameScene", "DrawWorld", "EndLandBatch" };
    }

    [Theory]
    [MemberData(nameof(EssentialHooks))]
    public void ProductionHookIsRequiredAndRemovingItFailsGuard(string project, string type, string owner, string hook)
    {
        string location = project switch { "client" => typeof(GameScene).Assembly.Location,
            "gpu" => typeof(Uo.Render.Renderer).Assembly.Location, _ => typeof(UltimaBatcher2D).Assembly.Location };
        using var module = ModuleDefinition.ReadModule(location);
        IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> types) => types.SelectMany(t => new[] { t }.Concat(Types(t.NestedTypes)));
        var definition = Types(module.Types).Single(t => t.Name == type);
        var methods = definition.Methods.Where(m => m.Name == owner || m.Name.StartsWith("<" + owner + ">"))
            .Concat(definition.NestedTypes.SelectMany(t => t.Methods).Where(m => m.Name.StartsWith("<" + owner + ">")))
            .Where(m => m.HasBody).ToArray();
        Assert.NotEmpty(methods);
        int expected = owner == "RecordLandSurface" && hook == "SetLandClip" ? 2 :
            owner == "DrawObjects" && hook == "DrawFramePrimitives" ? 3 :
            owner == "InternalDrawLand" && hook == "DrawLandQuad" ? 2 :
            owner == "InternalDrawLand" && hook == "Bound" ? 2 :
            owner == "RenderFrame" && hook == "SelectLandFrame" ? 2 :
            owner == "DrawInstancesChecked" && hook == "Bound" ? 2 : 1;
        int Calls() => methods.Sum(m => m.Body.Instructions.Count(i => i.Operand is MethodReference called && called.Name == hook && (hook != "Begin" || called.DeclaringType.Name == "LandQueueCheck")));
        Assert.Equal(expected, Calls());
        // Remove each call site separately, including either of the two SetLandClip roles.
        foreach (var instruction in methods.SelectMany(m => m.Body.Instructions).ToArray())
            if (instruction.Operand is MethodReference called && called.Name == hook && (hook != "Begin" || called.DeclaringType.Name == "LandQueueCheck"))
            {
                var opcode = instruction.OpCode;
                var operand = instruction.Operand;
                instruction.OpCode = OpCodes.Nop; instruction.Operand = null;
                Assert.NotEqual(expected, Calls());
                instruction.OpCode = opcode; instruction.Operand = operand;
            }
    }
}
#endif
