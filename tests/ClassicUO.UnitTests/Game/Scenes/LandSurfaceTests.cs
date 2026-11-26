using Uo.Render;
using Xunit;
using System;
using System.Runtime.InteropServices;
using ClassicUO.Renderer;
using ClassicUO.Game.Scenes;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [Collection(nameof(DepthModelSwitchCollection))]
    public class LandSurfaceTests
    {
        // Catch an inverted surface test, treating empty as height zero, or applying it while off.
        [Theory]
        [InlineData(false, 3, 1, true)]
        [InlineData(true, 3, 1, false)]
        [InlineData(true, 1, 3, true)]
        [InlineData(true, 2, 2, true)]
        [InlineData(true, -32768, -30, true)]
        [InlineData(true, -2, -3, false)]
        public void CutIsIndependentOfObjectKeys(bool active, float surface, float anchor, bool visible)
            => Assert.Equal(visible, LandSurface.Visible(active, surface, anchor));

        [Theory]
        [InlineData(false, false, 1, true, "disabled")]
        [InlineData(true, true, 1, true, "depth_model")]
        [InlineData(true, false, 4, true, "MSAA")]
        [InlineData(true, false, 1, false, "target format")]
        [InlineData(true, false, 0, true, null)]
        [InlineData(true, false, 1, true, null)]
        public void UnsupportedRequestsRetainOldPath(bool request, bool geo, int samples, bool format, string reason)
            => Assert.Equal(reason, LandSurface.InactiveReason(request, geo, samples, format));

        // Hand-derived north/centre/south of (100,100), z=0, camera row=4400.
        [Theory]
        [InlineData(4378, 0, 4400, 0)]
        [InlineData(4400, 0, 4400, 1)]
        [InlineData(4422, 0, 4400, 2)]
        [InlineData(4886, -128, 4400, -2f / 11f)]
        [InlineData(3870, 127, 4400, 0)]
        [InlineData(4405.5, 0, 4400, 1.25)]
        public void UsesPhysicalAnchorBeforeStripMountAndChairOffsets(double y, double z, double camera, float expected)
            => Assert.Equal(expected, LandSurface.AnchorQ(y, z, camera), 5);

        [Fact]
        public void SharedEdgesAndEqualitySurviveFloatRoundoff()
        {
            // Two slope triangles meet at q=1; represent the same edge from either side.
            const float anchor = 1;
            Assert.True(LandSurface.Visible(true, 1.00001f, anchor));
            Assert.True(LandSurface.Visible(true, 0.99999f, anchor));
            Assert.False(LandSurface.Visible(true, 1.01f, anchor));
            // At a far map coordinate the CPU and vertex subtraction can round differently.
            float worldQ = LandSurface.AnchorQ(360426, -128);
            float relative = worldQ - 360448f / 22;
            Assert.True(LandSurface.Visible(true, relative, LandSurface.AnchorQ(360426, -128, 360448)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RequestedSwitchDoesNotGetRewrittenByUnsupportedMode(bool on)
        {
            try
            {
                LandSurfaceClip.OverrideForTests = on;
                Assert.Equal(on, LandSurfaceClip.Requested);
                Assert.Equal(on ? "depth_model" : "disabled", LandSurface.InactiveReason(LandSurfaceClip.Requested, true, 1, true));
                Assert.Equal(on, LandSurfaceClip.Requested);
            }
            finally { LandSurfaceClip.OverrideForTests = null; }
        }

        [Fact]
        public void SurfaceMetadataPreservesAllObjectGeometryDepthUvAndHueBytes()
        {
            // A corrupted position, key/depth, hue, normal or XY texture coordinate must fail this.
            var v = new UltimaBatcher2D.PositionNormalTextureColor4();
            Span<float> fields = MemoryMarshal.Cast<UltimaBatcher2D.PositionNormalTextureColor4, float>(MemoryMarshal.CreateSpan(ref v, 1));
            for (int i = 0; i < fields.Length; i++) fields[i] = i * 0.125f - 3;
            var before = v;
            LandClipVertex.Apply(ref v, 200, 201, 201, 202);
            Assert.Equal(-202, v.TextureCoordinate0.Z);
            Assert.Equal(-203, v.TextureCoordinate1.Z);
            Assert.Equal(-203, v.TextureCoordinate2.Z);
            Assert.Equal(-204, v.TextureCoordinate3.Z);
            v.TextureCoordinate0.Z = before.TextureCoordinate0.Z;
            v.TextureCoordinate1.Z = before.TextureCoordinate1.Z;
            v.TextureCoordinate2.Z = before.TextureCoordinate2.Z;
            v.TextureCoordinate3.Z = before.TextureCoordinate3.Z;
            Assert.True(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in before, 1))
                .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in v, 1))));
        }

        [Fact]
        public void SlopedTrianglesAndNeighbourAgreeAtTheirSharedEdges()
        {
            // (100,100): north z0, east z2, west z-2, south z0.
            Assert.Equal(200, LandSurface.AnchorQ(4378, 0));
            Assert.Equal(201, LandSurface.AnchorQ(4392, 2));
            Assert.Equal(201, LandSurface.AnchorQ(4408, -2));
            Assert.Equal(202, LandSurface.AnchorQ(4422, 0));
            var tile = new UltimaBatcher2D.PositionNormalTextureColor4();
            var east = tile;
            LandClipVertex.Apply(ref tile, 200, 201, 201, 202);
            LandClipVertex.Apply(ref east, 201, 202, 202, 203);
            float diagonal = -(tile.TextureCoordinate1.Z + tile.TextureCoordinate2.Z) * .5f - 2;
            float sharedEdge = -(east.TextureCoordinate0.Z + east.TextureCoordinate2.Z) * .5f - 2;
            Assert.Equal(201, diagonal);
            Assert.Equal(201.5f, sharedEdge);
            Assert.True(LandSurface.Visible(true, diagonal, 201));
            Assert.True(LandSurface.Visible(true, sharedEdge, 201.5f));
            Assert.False(LandSurface.Visible(true, sharedEdge, 201));
        }

        [Fact]
        public void BoatComponentAnchorIncludesHorizontalMovementButNotElevationOrPriority()
        {
            var piece = new ClassicUO.Game.GameObjects.Multi(new ClassicUO.Game.World())
            {
                X = 100, Y = 100, Z = -20, PriorityZ = 120,
                Offset = new Microsoft.Xna.Framework.Vector3(12, 11, -40)
            };
            Assert.Equal(201.5f, LandSurfaceClip.Anchor(piece));
            piece.PriorityZ = -100;
            piece.Offset.Z = 80;
            Assert.Equal(201.5f, LandSurfaceClip.Anchor(piece));
        }

        [Theory]
        [InlineData(31u, 32u, 2, false)]
        [InlineData(32u, 32u, 2, true)]
        [InlineData(33u, 32u, 2, true)]
        [InlineData(34u, 32u, 2, false)]
        [InlineData(100000u, 0u, 131, false)]
        [InlineData(32u, 32u, 0, false)]
        public void BakedAllocationsAfterDynamicRangeNeverReadDynamicAnchorStorage(uint index, uint first, int count, bool dynamic)
            => Assert.Equal(dynamic, LandSurface.IsDynamic(index, first, count));

#if CUO_DEVTOOLS
        [Fact]
        public void FrameInvariantDetectsObjectKeysOrderAndBlendRunChangesAcrossSwitchStates()
        {
            var frame = new Uo.Render.Renderer.FrameInput
            {
                Table = new[] { new ChunkDraw { First = 32, Prefix = 0 } }, ChunkCount = 1, Instances = 2,
                Dynamic = new[] { new SpriteInstance { Depth = 101 }, new SpriteInstance { Depth = 102 } },
                DynamicFirst = 32, DynamicCount = 2,
                Translucent = new uint[] { 32, 33 }, TranslucentCount = 2,
                TransRuns = new[] { new TransRun { Start = 0, Count = 2, Blend = InstanceBlend.Normal } }, TransRunCount = 1
            };
            ulong baseline = LandClipCheck.HashFrame(frame);
            frame.LandClip = true;
            frame.LandAnchors = new[] { 1f, 2f };
            Assert.Equal(baseline, LandClipCheck.HashFrame(frame));
            frame.Dynamic[0].Depth++;
            Assert.NotEqual(baseline, LandClipCheck.HashFrame(frame));
            frame.Dynamic[0].Depth--;
            (frame.Translucent[0], frame.Translucent[1]) = (frame.Translucent[1], frame.Translucent[0]);
            Assert.NotEqual(baseline, LandClipCheck.HashFrame(frame));
            (frame.Translucent[0], frame.Translucent[1]) = (frame.Translucent[1], frame.Translucent[0]);
            frame.TransRuns[0].Blend = InstanceBlend.Multiply;
            Assert.NotEqual(baseline, LandClipCheck.HashFrame(frame));
        }
#endif
    }
}
