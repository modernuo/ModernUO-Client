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
        public void ProductionStretchedTrianglesRasterizeTheirPhysicalSurface()
        {
            var batcher = (UltimaBatcher2D)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
            var vertices = new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES];
            void Set(string name, object value) => typeof(UltimaBatcher2D).GetField(name,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(batcher, value);
            Set("_vertexInfo", vertices);
            Set("_textureInfo", new Microsoft.Xna.Framework.Graphics.Texture2D[vertices.Length]);
            Set("_landClip", true); Set("_landMark", -1); Set("_geoMark", -1);
            var texture = (Microsoft.Xna.Framework.Graphics.Texture2D)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Xna.Framework.Graphics.Texture2D));
            typeof(Microsoft.Xna.Framework.Graphics.Texture2D).GetProperty("Width")!.SetValue(texture, 64);
            typeof(Microsoft.Xna.Framework.Graphics.Texture2D).GetProperty("Height")!.SetValue(texture, 64);
            var heights = new UltimaBatcher2D.YOffsets { Top = 0, Right = 8, Left = -8, Bottom = 0 };
            var normal = Microsoft.Xna.Framework.Vector3.UnitZ;
            batcher.BeginLandTile(200, 0, 0, true);
            batcher.DrawStretchedLand(texture, new Microsoft.Xna.Framework.Vector2(-22, 4378),
                new Microsoft.Xna.Framework.Rectangle(0, 0, 44, 44), ref heights, ref normal, ref normal, ref normal, ref normal,
                Microsoft.Xna.Framework.Vector3.Zero, 99);
            batcher.EndLandAnchor();
            var v = vertices[0];
            var positions = new[] { v.Position0, v.Position1, v.Position2, v.Position3 };
            var anchors = new[] { -v.TextureCoordinate0.Z - 2, -v.TextureCoordinate1.Z - 2, -v.TextureCoordinate2.Z - 2, -v.TextureCoordinate3.Z - 2 };
            short[] indices = (short[])typeof(UltimaBatcher2D).GetMethod("GenerateIndexArray",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null)!;
            // Rasterize interior samples of the actual two production triangles. q and height must
            // interpolate on the same diagonal, including the shared edge and signed corner Z.
            var z = new[] { 0f, 2f, -2f, 0f };
            for (int t = 0; t < 6; t += 3)
                for (int aWeight = 0; aWeight <= 4; aWeight++)
                    for (int bWeight = 0; bWeight <= 4 - aWeight; bWeight++)
                    {
                        float a = aWeight / 4f, b = bWeight / 4f, c = 1 - a - b;
                        int i = indices[t], j = indices[t + 1], k = indices[t + 2];
                        float y = a * positions[i].Y + b * positions[j].Y + c * positions[k].Y;
                        float height = a * z[i] + b * z[j] + c * z[k];
                        float q = a * anchors[i] + b * anchors[j] + c * anchors[k];
                        Assert.Equal(LandSurface.AnchorQ(y, height), q, 5);
                        Assert.True(LandSurface.Visible(true, q, q));
                        Assert.False(LandSurface.Visible(true, q, q - .01f));
                    }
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


    }
}
