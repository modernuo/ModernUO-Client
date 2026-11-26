#if CUO_DEVTOOLS
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [Collection("AnimationRolls")]
    public sealed class LegacyChunkItemCheckerTests
    {
        [Fact]
        public void GpuFillDeactivatesSceneCheckerBeforeOldWalkHooks()
        {
            using var seam = new ClassicUO.UnitTests.Network.Packets.GameSeam();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Expect(item, 0);
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            typeof(GameScene).GetField("_legacyItemCheck", fields)!.SetValue(scene, check);
            typeof(GameScene).GetField("_gpuWorld", fields)!.SetValue(scene,
                RuntimeHelpers.GetUninitializedObject(typeof(GpuWorldRenderer)));
            typeof(GameScene).GetMethod("LegacyItemCheckBegin", fields)!.Invoke(scene, [false]);
            Assert.False(check.Active);
            Assert.False((bool)typeof(GameScene).GetMethod("LegacyItemCheckConsider", fields)!
                .Invoke(scene, [item, null, 0, 0]));
            typeof(GameScene).GetMethod("LegacyItemCheckFallback", fields)!.Invoke(scene, [item, false]);
            scene.LegacyItemCheckSubmit(item, 0, false);
            Assert.Equal(0, check.Mismatches);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RendererInvalidationAndRetryDiscardActiveLegacyGeneration(bool switchOn)
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(switchOn);
            check.Expect(item, 0);
            long generation = check.Generation;
            check.Deactivate(); // Legacy -> GPU or an abandoned retry
            check.Expect(item, 0);
            check.Submit(item, 0, true);
            check.EndFrame();
            Assert.False(check.Active);
            Assert.Equal(generation, check.Generation);
            check.BeginFrame(switchOn, repeat: true); // GPU -> Legacy compatibility fill
            Assert.True(check.Generation > generation);
            check.Expect(item, 0);
            check.Submit(item, 0, switchOn);
            check.EndFrame();
            Assert.Equal(0, check.Mismatches);
        }

        [Fact]
        public void ClosedLegacyFrameIgnoresAllHooksUntilNextFill()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Expect(item, 0);
            check.Submit(item, 0, true);
            check.EndFrame();
            // GPU fills can still encounter the old walk hooks after the last Legacy draw.
            check.Expect(item, 0);
            check.Submit(item, 0, false);
            check.BeginLight(item);
            check.NoteLightRequest(item, item, 1, 2);
            Assert.Equal(0, check.EndLight().Count);
            check.PlanResident(null, 0, 0, 0);
            check.ObserveSlice(null, null, 0, 1, 0, 0, 0);
            check.Compare(null, 0, default, null, null, false, 0, 0, 0, 0, 0, false, 0, 0);
            check.EndFrame();
            Assert.Equal(0, check.Mismatches);
            Assert.Equal(1, check.ServedItems);
            check.BeginFrame(false);
            check.Expect(item, 0);
            check.Submit(item, 0, false);
            check.EndFrame();
            Assert.Equal(0, check.Mismatches);
        }

        [Fact]
        public void RepeatedFillDiscardsAbandonedLightAndMembership()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Expect(item, 0);
            check.BeginLight(item);
            check.NoteLightRequest(item, item, 1, 2);
            check.BeginFrame(true, repeat: true);
            Assert.Equal(0, check.EndLight().Count);
            check.Expect(item, 0);
            check.Submit(item, 0, true);
            check.EndFrame();
            Assert.Equal(1, check.Frames);
            Assert.Equal(0, check.Mismatches);
        }

        [Fact]
        public void TrueDuplicateWithinActiveLegacyFrameStillFails()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(false);
            check.Expect(item, 0);
            check.Expect(item, 0);
            check.Submit(item, 0, false);
            check.Submit(item, 0, false);
            check.EndFrame();
            Assert.Equal(2, check.MembershipBad);
        }

        [Fact]
        public void DetectsMissingExtraAndReorderedSprites()
        {
            var world = new World();
            var a = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var b = world.GetOrCreateItem(0x40007B11);
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Expect(a, 0);
            check.Expect(b, 0);
            check.Submit(b, 0, true);
            check.Submit(a, 0, true);
            check.EndFrame();
            Assert.True(check.OrderBad > 0);
            check.BeginFrame(true);
            check.Expect(a, 0);
            check.Submit(b, 0, true); // extra b and missing a
            check.EndFrame();
            Assert.Equal(2, check.MembershipBad);
            long order = check.OrderBad;
            check.BeginFrame(true);
            check.Expect(a, 2);
            check.Submit(a, 1, true);
            check.EndFrame();
            Assert.Equal(order + 1, check.OrderBad);
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("extra")]
        [InlineData("reordered")]
        [InlineData("hue")]
        [InlineData("uv")]
        [InlineData("position")]
        [InlineData("alpha")]
        [InlineData("depth")]
        [InlineData("texture")]
        [InlineData("light")]
        public void DetectsStaleHueUvAndLight(string fault)
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            var input = DynamicSpriteTests.ItemCase("stack");
            input.TileLight = true;
            using var cache = new LegacyItemCache();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 455.5f, false, 18));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Compare(cache, 0, in input, extract, atlas, false, 687, 283, 455.5f, 13, 17,
                true, 709, 305);
            Assert.Equal(0, check.Mismatches);
            ref var e = ref cache.Entries[0];
            switch (fault)
            {
                case "missing": e.Count--; break;
                case "extra": e.Count++; break;
                case "reordered":
                    var swap = cache.Instances[0]; cache.Instances[0] = cache.Instances[1]; cache.Instances[1] = swap; break;
                case "hue": cache.Instances[0].HueIndexLow++; break;
                case "uv": cache.Instances[0].SourceX++; break;
                case "position": cache.Instances[0].DestinationX++; break;
                case "alpha": cache.Instances[0].HueAlpha = 0.5f; break;
                case "depth": cache.Instances[0].Depth++; break;
                case "texture": cache.Runs[0].Texture = new LegacyChunkItemBufferTests.Atlas().Info.Texture; break;
            }
            check.Compare(cache, 0, in input, extract, atlas, false, 687, 283, 455.5f, 13, 17,
                true, fault == "light" ? 710 : 709, 305);
            Assert.True(check.Mismatches > 0, fault);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(2, true)]
        [InlineData(1, false)]
        public void DetectsActualMissingDuplicateOrWrongOwnerLight(int requests, bool correctOwner)
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            var input = DynamicSpriteTests.ItemCase("light");
            using var cache = new LegacyItemCache();
            using var check = new LegacyChunkItemChecker();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 456, false, 18));
            check.BeginFrame(true);
            check.BeginLight(item);
            for (int i = 0; i < requests; i++) check.NoteLightRequest(item, correctOwner ? item : null, 722, 322);
            var light = check.EndLight();
            check.Compare(cache, 0, in input, extract, atlas, false, 700, 300, 456, 0, 0,
                light.Count != 0, light.X, light.Y, light.Count, light.Identity);
            Assert.Equal(1, check.LightBad);
        }

        [Fact]
        public void WarmCheckerDoesNotAllocate()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            var input = DynamicSpriteTests.ItemCase("stack");
            using var cache = new LegacyItemCache();
            using var check = new LegacyChunkItemChecker();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 456, false, 18));
            for (int i = 0; i < 1000; i++) Cycle();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Cycle();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(0, check.Mismatches);

            void Cycle()
            {
                check.BeginFrame(true);
                check.Expect(item, 0);
                check.PlanResident(cache, 0, 13, 17);
                check.Compare(cache, 0, in input, extract, atlas, false, 687, 283, 456, 13, 17, false, 0, 0);
                check.ObserveSlice(cache, atlas.Info.Texture, 0, 2, 13, 17, 0);
                check.EndFrame();
            }
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("extra")]
        [InlineData("first")]
        [InlineData("texture")]
        [InlineData("offset")]
        [InlineData("insertion")]
        public void DetectsSubmittedSliceFault(string fault)
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            var input = DynamicSpriteTests.ItemCase("stack");
            using var cache = new LegacyItemCache();
            using var check = new LegacyChunkItemChecker();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 456, false, 18));
            check.BeginFrame(true);
            check.Expect(item, 0);
            check.PlanResident(cache, 0, 13, 17);
            if (fault != "missing")
                check.ObserveSlice(cache, fault == "texture" ? new LegacyChunkItemBufferTests.Atlas().Info.Texture : atlas.Info.Texture,
                    fault == "first" ? 1 : 0, fault == "extra" ? 3 : 2,
                    fault == "offset" ? 14 : 13, 17, fault == "insertion" ? 1 : 0);
            check.EndFrame();
            Assert.True(check.Mismatches > 0, fault);
        }

        [Fact]
        public void DetectsTileMembershipChange()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(true);
            check.Expect(item, 0);
            item.TileChunk = new Chunk(world);
            check.Submit(item, 0, true);
            check.EndFrame();
            Assert.Equal(1, check.MembershipBad);
        }

        [Fact]
        public void AlphaStepsUsePreparedState()
        {
            // The checker consumes prepared input and never changes the view's alpha/snap or preparation stamps.
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new LegacyChunkItemBufferTests.Atlas();
            var input = DynamicSpriteTests.ItemCase("plain");
            using var cache = new LegacyItemCache();
            using var check = new LegacyChunkItemChecker();
            foreach (byte alpha in new byte[] { 25, 50, 128, 250, 255 })
            {
                item.AlphaHue = alpha;
                item.AlphaSnap = true;
                input.AlphaHue = alpha;
                cache.BeginBuild();
                Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 456, false, 18));
                check.BeginFrame(true);
                check.Compare(cache, 0, in input, extract, atlas, false, 700, 300, 456, 0, 0, false, 0, 0);
                Assert.Equal(alpha, item.AlphaHue);
                Assert.True(item.AlphaSnap);
                Assert.Equal(0u, item.DrawnFrame);
            }
            Assert.Equal(0, check.Mismatches);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SwitchOffChecksMembership(bool on)
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var check = new LegacyChunkItemChecker();
            check.BeginFrame(on);
            check.Expect(item, 0);
            check.Submit(item, 0, on);
            check.EndFrame();
            Assert.Equal(0, check.Mismatches);
            check.BeginFrame(on);
            check.Expect(item, 0);
            check.EndFrame();
            Assert.Equal(1, check.MembershipBad);
        }
    }
}
#endif
