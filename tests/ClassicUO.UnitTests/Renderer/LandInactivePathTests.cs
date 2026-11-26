using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Mono.Cecil;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class LandInactivePathTests
{
    [Fact]
    public void ChunkWalkDoesNotRecheckLandModePerChunk()
    {
        using var module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
        foreach (var method in module.Types.Where(t => t.Name is "GameScene" or "ChunkMesh").SelectMany(t => t.Methods).Where(m => m.HasBody))
            Assert.DoesNotContain(method.Body.Instructions, i => i.Operand is FieldReference field &&
                (field.Name == "BuiltLandClip" || field.Name == "_landClipActive" && method.Name == "FillGameObjectList"));
    }

    [Theory]
    [InlineData("client", "GameScene", "DrawWorld")]
    [InlineData("client", "GameScene", "DrawWorldGpu")]
    [InlineData("client", "GameScene", "GpuItemProbeRun")]
    [InlineData("client", "GpuWorldRenderer", "BeginFrame")]
    [InlineData("client", "GpuWorldRenderer", "Render")]
    [InlineData("client", "RenderLists", "DrawRenderLists")]
    [InlineData("client", "RenderLists", "CaptureRenderLists")]
    [InlineData("client", "RenderLists", "DrawDeferredRenderLists")]
    [InlineData("client", "RenderLists", "CaptureEffectsOnly")]
    [InlineData("gpu", "Renderer", "RenderFrame")]
    [InlineData("gpu", "Renderer", "RenderPreparedFrame")]
    [InlineData("gpu", "Renderer", "DrawPreparedFrame")]
    public void FrameStagesConsumeTheSelectedSpecializationWithoutReadingModeAgain(string project, string type, string method)
    {
        using var module = ModuleDefinition.ReadModule(project == "client" ? typeof(GameScene).Assembly.Location : typeof(Uo.Render.Renderer).Assembly.Location);
        var definition = module.Types.Single(t => t.Name == type);
        var specialized = Assert.Single(definition.Methods.Where(m => m.Name == method && m.HasGenericParameters));
        Assert.DoesNotContain(specialized.Body.Instructions, i =>
            i.Operand is MethodReference m && (m.Name is "get_Requested" or "get_LandClipRequested") ||
            i.OpCode.Code == Mono.Cecil.Cil.Code.Ldfld && i.Operand is FieldReference f &&
                f.Name is "_landClipActive" or "_gpuLandClipActive" or "_landClip" or "_landClipFrame" or "LandClip");
        foreach (var call in specialized.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
            if (call.Name is "CaptureRenderLists" or "DrawDeferredRenderLists" or "DrawRenderLists" or "SubmitObject" or "DrawObjects")
            {
                var generic = Assert.IsType<GenericInstanceMethod>(call);
                Assert.Equal(specialized.GenericParameters[0].FullName, generic.GenericArguments[0].FullName);
            }
    }

    [Theory]
    [InlineData("DrawWorld", "_landClipActive")]
    [InlineData("DrawWorldGpu", "_gpuLandClipActive")]
    public void HostFrameBoundaryReadsPreferenceAndEffectiveModeOnlyOnce(string method, string field)
    {
        using var module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
        var body = module.Types.Single(t => t.Name == "GameScene").Methods.Single(m => m.Name == method && !m.HasGenericParameters).Body;
        Assert.Single(body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "get_Requested" && m.DeclaringType.Name == "LandSurfaceClip"));
        Assert.Single(body.Instructions.Where(i => i.Operand is FieldReference f && f.Name == field));
    }

    [Theory]
    [InlineData("client", "GpuWorldRenderer", "Render", "WorldRenderer", "Render")]
    [InlineData("client", "GpuWorldRenderer", "Render", "WorldRenderer", "Stream")]
    [InlineData("gpu", "WorldRenderer", "Render", "WorldRenderer", "Submit")]
    [InlineData("gpu", "WorldRenderer", "Stream", "WorldRenderer", "Submit")]
    [InlineData("gpu", "WorldRenderer", "Submit", "Renderer", "RenderFrame")]
    public void HostSpecializationReachesDeviceSubmissionWithoutReselection(string project, string type, string owner, string targetType, string targetMethod)
    {
        using var module = ModuleDefinition.ReadModule(project == "client" ? typeof(GameScene).Assembly.Location : typeof(Uo.Render.Renderer).Assembly.Location);
        var method = Assert.Single(module.Types.Single(t => t.Name == type).Methods.Where(m => m.Name == owner && m.HasGenericParameters));
        var call = Assert.Single(method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .Where(m => m.Name == targetMethod && m.DeclaringType.Name == targetType));
        var generic = Assert.IsType<GenericInstanceMethod>(call);
        Assert.Equal(method.GenericParameters[0].FullName, generic.GenericArguments[0].FullName);
    }

#if CUO_DEVTOOLS
    [Fact]
    public void CheckedObservationPreservesInstanceAndResidentEligibilityWithoutAllocatingPerObject()
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        typeof(UltimaBatcher2D).GetProperty("SupportsInstancing")!.SetValue(batcher, true);
        batcher.InstancedSprites = true;
        var beginMethod = typeof(UltimaBatcher2D.LandQueueCheck).GetMethod("BeginObservation", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(beginMethod);
        var begin = beginMethod.CreateDelegate<Action<UltimaBatcher2D>>();
        var end = typeof(UltimaBatcher2D.LandQueueCheck).GetMethod("EndObservation", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Action>();
        try
        {
            begin(batcher);
            Assert.IsAssignableFrom<IReadOnlySpriteCapture>(batcher.Capture);
            Assert.False(batcher.IsRecording);
            Assert.True(batcher.CanDrawResidentInstances);
            end();
            Assert.Null(batcher.Capture);
            Assert.True(batcher.CanPrepareResidentInstances);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1024; i++) { begin(batcher); end(); }
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
            var previous = new QuadCapture();
            batcher.Capture = previous;
            begin(batcher);
            Assert.False(batcher.CanDrawResidentInstances);
            end();
            Assert.Same(previous, batcher.Capture);
        }
        finally { end(); }
    }

    private sealed class QuadCapture : ISpriteCapture
    {
        public bool Draw(Texture2D texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode) => false;
        public bool DrawRotated(Texture2D texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth) => false;
        public bool DrawSitted(Texture2D texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth) => false;
    }

    [Fact]
    public void UnanchoredRecordingReferenceUsesEmissionSegmentState()
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        void Set(string name, object value) => typeof(UltimaBatcher2D)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(batcher, value);
        Set("_stencil", DepthStencilState.Default); Set("_blendState", BlendState.AlphaBlend);
        Set("_recSegments", new List<RecordedSegment>
        {
            new() { Start = 0, Count = 2, Stencil = DepthStencilState.DepthRead, Blend = BlendState.Additive }
        });
        UltimaBatcher2D.LandQueueCheck.RecordedState(batcher, 0, out var depth, out var blend);
        Assert.Same(DepthStencilState.DepthRead, depth); Assert.Same(BlendState.Additive, blend);
        UltimaBatcher2D.LandQueueCheck.RecordedState(batcher, 2, out depth, out blend);
        Assert.Same(DepthStencilState.Default, depth); Assert.Same(BlendState.AlphaBlend, blend);
    }
#endif
    // These are the real inactive entry points, not helpers used only by this test.
    // Moving a land-state guard back into any of them must fail even if it allocates nothing.
    [Theory]
    [InlineData("client", "LegacySpriteSink", "Draw")]
    [InlineData("client", "LegacySpriteSink", "DrawPreview")]
    [InlineData("client", "EffectSpriteSink", "DrawLegacy")]
    [InlineData("client", "GpuWorldRenderer", "DrawObject")]
    [InlineData("client", "GpuWorldRenderer", "DrawEffect")]
    [InlineData("batch", "UltimaBatcher2D", "Flush")]
    [InlineData("batch", "UltimaBatcher2D", "End")]
    [InlineData("batch", "UltimaBatcher2D", "AddSprite")]
    [InlineData("batch", "UltimaBatcher2D", "PushSprite")]
    [InlineData("batch", "UltimaBatcher2D", "CopyBatchSprite")]
    [InlineData("batch", "UltimaBatcher2D", "DrawRange")]
    [InlineData("batch", "UltimaBatcher2D", "InternalDraw")]
    [InlineData("batch", "UltimaBatcher2D", "DrawDirectIndexed")]
    [InlineData("gpu", "Renderer", "Bind")]
    public void InactiveEntryDoesNotReadLandState(string project, string type, string method)
    {
        string assembly = project == "client" ? typeof(GameScene).Assembly.Location :
            project == "batch" ? typeof(UltimaBatcher2D).Assembly.Location : typeof(Uo.Render.Renderer).Assembly.Location;
        using var module = ModuleDefinition.ReadModule(assembly);
        var body = module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method && !m.HasGenericParameters).Body;
        var reads = body.Instructions.Select(i => i.Operand).OfType<MemberReference>()
            .Where(m => m.Name.Contains("land", StringComparison.OrdinalIgnoreCase) ||
                m.DeclaringType?.Name is "LandClipCheck" or "LandQueueCheck" or "LandBatchCheck" or "LandSurfaceClip")
            .Select(m => m.FullName);
        Assert.Empty(reads);
    }

    [Theory]
    [InlineData("client", "RenderLists", "DrawRenderList")]
    [InlineData("client", "RenderLists", "DrawWorldRenderListPass")]
    [InlineData("client", "RenderLists", "DrawEffectRenderList")]
    [InlineData("client", "RenderLists", "CaptureRenderList")]
    [InlineData("client", "GameScene", "EmitGpuItemRuns")]
    [InlineData("client", "LegacySpriteSink", "Draw")]
    [InlineData("client", "GpuWorldRenderer", "SubmitObject")]
    [InlineData("client", "GpuWorldRenderer", "SubmitEffect")]
    [InlineData("gpu", "Renderer", "DrawObjects")]
    [InlineData("gpu", "Renderer", "BindSelected")]
    public void SpecializedLoopsUseTypeSelectionInsteadOfFrameFlagReadsOrDelegates(string project, string type, string method)
    {
        using var module = ModuleDefinition.ReadModule(project == "client" ? typeof(GameScene).Assembly.Location : typeof(Uo.Render.Renderer).Assembly.Location);
        var body = module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method && m.HasGenericParameters).Body;
        var members = body.Instructions.Select(i => i.Operand).OfType<MemberReference>().ToArray();
        Assert.DoesNotContain(members, m => m.Name is "get_LandClipOn" or "get_LandClipRequested" or "_landClip" or "_landClipFrame");
        Assert.DoesNotContain(members, m => m.DeclaringType?.Name == "LandSurfaceClip" && m.Name == "get_Requested");
        Assert.DoesNotContain(members, m => m.Name == "Invoke" && m.DeclaringType.Resolve()?.BaseType?.FullName == "System.MulticastDelegate");
    }

    [Fact]
    public void InactiveFlushIgnoresLandStateAndAllocatesNothing()
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        void Set(string name, object value) => typeof(UltimaBatcher2D)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(batcher, value);
        var flush = typeof(UltimaBatcher2D).GetMethod("Flush", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Action>(batcher);
        // A regression that checks _landClip would try to patch the missing vertex array.
        Set("_landClip", true); Set("_landMark", 0); Set("_geoMark", -1);
        Set("_numSprites", 1); Set("_suppress", true); Set("_suppressMark", 1);
        flush();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) flush();
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void ActiveRecordingKeepsAllAnchorVerticesAcrossStateFlushes()
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        void Set(string name, object value) => typeof(UltimaBatcher2D)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(batcher, value);
        var device = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        GC.SuppressFinalize(device);
        var record = new RecordedPass();
        var vertices = new UltimaBatcher2D.PositionNormalTextureColor4[4];
        Set("<GraphicsDevice>k__BackingField", device);
        Set("_rasterizerState", new RasterizerState());
        Set("_recordPass", record); Set("_recSegments", new List<RecordedSegment>());
        Set("_landClip", true); Set("_landMark", -1); Set("_geoMark", -1);
        Set("_vertexInfo", vertices); Set("_textureInfo", new Texture2D[4]);
        Set("_started", true);
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        typeof(Texture2D).GetProperty("Width")!.SetValue(texture, 64);
        typeof(Texture2D).GetProperty("Height")!.SetValue(texture, 64);
        var heights = new UltimaBatcher2D.YOffsets();
        var normal = Vector3.UnitZ;
        Assert.False(batcher.BeginLandBatch()); // Preserve the GPU's existing deferred recorder.
        batcher.BeginLandAnchor(91.25f);
        batcher.DrawStretchedLand(texture, Vector2.Zero, new Rectangle(0, 0, 44, 44), ref heights,
            ref normal, ref normal, ref normal, ref normal, Vector3.Zero, 10);
        batcher.SetBlendState(BlendState.Additive); // Real ordinary Flush closes a segment.
        batcher.DrawStretchedLand(texture, Vector2.One, new Rectangle(0, 0, 44, 44), ref heights,
            ref normal, ref normal, ref normal, ref normal, Vector3.Zero, 11);
        batcher.EndLandAnchor();
        batcher.EndLandBatch(false, true);
        Assert.True(batcher.IsRecording);
        Assert.Equal(2, batcher.PendingSprites);
        Assert.Equal(-93.25f, vertices[0].TextureCoordinate0.Z);
        Assert.Equal(-93.25f, vertices[1].TextureCoordinate0.Z);
        Assert.Equal(10, vertices[0].Position0.Z);
        Assert.Equal(11, vertices[1].Position0.Z);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedActiveReplayRestoresStateAndDropsRecording(bool owned)
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        void Set(string name, object value) => typeof(UltimaBatcher2D)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(batcher, value);
        object Get(string name) => typeof(UltimaBatcher2D)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(batcher)!;
        var device = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        GC.SuppressFinalize(device);
        var record = new RecordedPass();
        typeof(RecordedPass).GetField("Valid", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(record, true);
        var rasterizer = new RasterizerState { ScissorTestEnable = true };
        var segments = new List<RecordedSegment>
        {
            new() { Count = 1, Blend = BlendState.Additive, Stencil = DepthStencilState.DepthRead,
                Sampler = SamplerState.LinearClamp, Transform = Matrix.CreateTranslation(3, 4, 0),
                Brightlight = float.NaN, CircleRadius = float.NaN }
        };
        Set("<GraphicsDevice>k__BackingField", device); Set("_rasterizerState", rasterizer);
        Set("_landRecording", owned ? record : new RecordedPass());
        Set("_recordPass", owned ? record : null!); Set("_recSegments", segments);
        Set("_numSprites", 1); Set("_recSegmentStart", 1);
        Set("_vertexInfo", new UltimaBatcher2D.PositionNormalTextureColor4[1]);
        Set("_textureInfo", new Texture2D[1]);
        Set("_blendState", BlendState.AlphaBlend); Set("_stencil", DepthStencilState.Default);
        Set("_sampler", SamplerState.PointClamp); Set("_transformMatrix", Matrix.Identity);
        Set("_brightlight", float.NaN); Set("_circleRadius", float.NaN);
        // The synthetic device cannot submit a draw. Failure occurs after the segment state is selected.
        var submit = typeof(UltimaBatcher2D).GetMethod("SubmitLandBatchRecording", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Action<RecordedPass>>(batcher);
        Assert.NotNull(Record.Exception(() => { if (owned) batcher.EndLandBatch(true, true); else submit(record); }));
        Assert.Same(BlendState.AlphaBlend, Get("_blendState"));
        Assert.Same(DepthStencilState.Default, Get("_stencil"));
        Assert.Same(SamplerState.PointClamp, Get("_sampler"));
        Assert.Equal(Matrix.Identity, (Matrix)Get("_transformMatrix"));
        Assert.True(rasterizer.ScissorTestEnable);
        Assert.False(batcher.IsRecording);
        Assert.Equal(0, batcher.PendingSprites);
        Assert.Empty(segments);
        Assert.False(record.IsValid);
    }
}
