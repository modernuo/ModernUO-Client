using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;
using EcsEntity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Ecs
{
    // frame-cache-shrink: what MobileFrameCache records and replays for the representative mobiles (GPU instances, frame
    // info and lights; Legacy calls), digested over a record frame and replays that move the camera, the depth and the
    // walking offset. The golden digest was taken before the cache's layout was shrunk, so a layout change that alters
    // any record fails here. A fresh cache and a cache recycled from another mobile (Reset, as the pool does) must agree.
    public partial class DynamicSpriteTests
    {
        private const ulong CacheIdentityGolden = 2475989169318012962UL;

        private static readonly (int X, int Y, float Depth, short Ox)[] s_identityFrames =
            { (600, 400, 812.25f, 0), (600, 400, 812.25f, 0), (644, 371, 900.5f, 0), (650, 380, 77f, -3), (650, 380, 77f, -3) };

        private struct Fnv
        {
            public ulong H;
            public void Add(ulong v) { for (int i = 0; i < 8; i++) { H ^= (byte)(v >> (i * 8)); H *= 1099511628211UL; } }
            public void Add(float v) => Add(BitConverter.SingleToUInt32Bits(v));
            public void Add(ReadOnlySpan<byte> b) { foreach (byte x in b) { H ^= x; H *= 1099511628211UL; } }
        }

        private static void DigestGpu(ref Fnv h, MobileSpriteExtract extract)
        {
            h.Add((ulong)extract.Instances.Length);
            h.Add(MemoryMarshal.AsBytes(extract.Instances));
            Rectangle fi = extract.FrameInfo;
            h.Add((ulong)(uint)fi.X); h.Add((ulong)(uint)fi.Y); h.Add((ulong)(uint)fi.Width); h.Add((ulong)(uint)fi.Height);
            DigestLights(ref h, extract);
        }

        private static void DigestLights(ref Fnv h, MobileSpriteExtract extract)
        {
            h.Add((ulong)extract.Lights.Length);
            foreach (var l in extract.Lights) { h.Add(l.Item); h.Add((ulong)(uint)l.X); h.Add((ulong)(uint)l.Y); h.Add(l.Authored ? 1UL : 0UL); }
        }

        private static void DigestLegacy(ref Fnv h, List<LegacyDraw> calls, MobileSpriteExtract extract, Dictionary<Texture2D, int> textures)
        {
            h.Add((ulong)calls.Count);
            foreach (var d in calls)
            {
                if (d.Texture == null) h.Add(ulong.MaxValue);
                else
                {
                    if (!textures.TryGetValue(d.Texture, out int id)) textures.Add(d.Texture, id = textures.Count);
                    h.Add((ulong)id);
                }
                h.Add(d.Position.X); h.Add(d.Position.Y);
                h.Add((ulong)(uint)d.Source.X); h.Add((ulong)(uint)d.Source.Y); h.Add((ulong)(uint)d.Source.Width); h.Add((ulong)(uint)d.Source.Height);
                h.Add(d.Hue.X); h.Add(d.Hue.Y); h.Add(d.Hue.Z); h.Add(d.Depth); h.Add(d.Flip ? 1UL : 0UL); h.Add((ulong)d.Mode);
                h.Add(d.SitMod.X); h.Add(d.SitMod.Y); h.Add(d.SitMod.Z);
            }
            Rectangle fi = extract.FrameInfo;
            h.Add((ulong)(uint)fi.X); h.Add((ulong)(uint)fi.Y); h.Add((ulong)(uint)fi.Width); h.Add((ulong)(uint)fi.Height);
            DigestLights(ref h, extract);
        }

        // One mobile drawn through both backends with one cache, the way a renderer switch reuses it.
        private static ulong CacheRun(string name, MobileFrameCache cache)
        {
            (AnimationsLoader anims, GpuSpriteTables tables) = AnimFixture(5);
            var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
            EcsEntity e = MobileCase(new WorldMirror(), name);
            var extract = new MobileSpriteExtract(anims);
            var textures = new Dictionary<Texture2D, int>(ReferenceEqualityComparer.Instance);
            var h = new Fnv { H = 14695981039346656037UL };
            cache.SelectValid = true;
            cache.SelectGen = 1;

            foreach ((int x, int y, float depth, short ox) in s_identityFrames)
            {
                e.GetComponent<MobileRenderState>().OffsetX = ox;
                extract.Begin(in tables, 37, -12);
                extract.Emit(e, x, y, depth, cache);
                DigestGpu(ref h, extract);
                DigestLegacy(ref h, DrawLegacyCalls(extract, atlas, e, x, y, depth, cache), extract, textures);
            }

            h.Add(cache.EmitValid ? 1UL : 0UL); h.Add(cache.LegacyValid ? 1UL : 0UL);
            h.Add((ulong)cache.Count); h.Add((ulong)cache.LegacyCount); h.Add((ulong)cache.LightCount); h.Add((ulong)cache.LegacyLightCount);
            return h.H;
        }

        [Fact]
        public void Frame_Cache_Records_Match_The_Pre_Shrink_Golden_For_Fresh_And_Recycled_Caches()
        {
            var fresh = new Fnv { H = 14695981039346656037UL };
            var recycled = new Fnv { H = 14695981039346656037UL };
            // the recycled cache last served the previous case (its arrays grown, then Reset as MobileFrameCache.Return does)
            var reused = new MobileFrameCache();
            CacheRun("equipped", reused);

            foreach (object[] row in MobileCases)
            {
                string name = (string)row[0];
                fresh.Add(CacheRun(name, new MobileFrameCache()));
                reused.Reset();
                recycled.Add(CacheRun(name, reused));
            }

            Assert.Equal(fresh.H, recycled.H);
            Assert.Equal(CacheIdentityGolden, fresh.H);
        }

        // The pose-pick members are views of the activated look (ActivatePosePick): they must show what a copy taken at
        // activation held, for either look, after both were stored with different records.
        private readonly record struct PickView(DynamicSprite[] Records, object Owner, int Count, bool Valid, bool Authored, PoseAnchorPoints Anchors);

        private static PickView ViewOf(MobileFrameCache c) =>
            new(c.PosePickRecords.Take(c.PosePickCount).ToArray(), c.PosePickOwner, c.PosePickCount, c.PosePickValid, c.PosePickAuthored, c.PresentedAnchors);

        private static void AssertView(PickView want, PickView got, string name)
        {
            Assert.Equal(want.Records, got.Records);
            Assert.Same(want.Owner, got.Owner);
            Assert.True((want.Count, want.Valid, want.Authored) == (got.Count, got.Valid, got.Authored), name);
            Assert.Equal((object)want.Anchors, got.Anchors);
        }

        // Emit records the Gpu look, then a turned Legacy draw records the other one; returns the cache and both views.
        private static (MobileFrameCache Cache, PickView Gpu, PickView Legacy) TwoPoseLooks()
        {
            var (anims, tables) = AnimFixture(47);
            var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
            EcsEntity e = MobileCase(new WorldMirror(), "plain");
            var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(0, 0))) }, RenderProfiles.Empty);
            var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
            var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
            var cache = new MobileFrameCache { SelectGen = 1 };
            extract.Begin(in tables, 0, 0);
            extract.Emit(e, 600, 400, 812.25f, cache);
            PickView gpu = ViewOf(cache);
            ref var s = ref e.GetComponent<AnimationState>();
            s.Dir = 3; s.Facing = 3; cache.SelectGen++;
            DrawLegacyCalls(extract, atlas, e, 640, 380, 812.25f, cache);
            PickView legacy = ViewOf(cache);
            Assert.True(gpu.Valid && legacy.Valid);
            Assert.NotEmpty(gpu.Records); Assert.NotEmpty(legacy.Records);
            Assert.NotEqual(gpu.Records[0].Dir, legacy.Records[0].Dir);
            Assert.Same(resolver.Identity, gpu.Owner);
            return (cache, gpu, legacy);
        }

        [Fact]
        public void Pose_Pick_Views_Follow_The_Activated_Look_And_Reset_Shows_None()
        {
            LookPrefetch.TicksForTests = 1000;
            try
            {
                var (cache, gpu, legacy) = TwoPoseLooks();
                cache.ActivatePosePick(false); AssertView(gpu, ViewOf(cache), "gpu");
                cache.ActivatePosePick(true); AssertView(legacy, ViewOf(cache), "legacy");
                cache.ActivatePosePick(false); AssertView(gpu, ViewOf(cache), "gpu again");

                // the looks keep their rented records for the next store, but an invalid look shows none
                cache.Reset();
                Assert.Empty(cache.PosePickRecords);
                Assert.Equal(0, cache.PosePickCount);
                Assert.False(cache.PosePickValid);
                Assert.False(cache.PosePickAuthored);
                Assert.Null(cache.PosePickOwner);
                cache.ActivatePosePick(true);
                Assert.Empty(cache.PosePickRecords);
            }
            finally { LookPrefetch.TicksForTests = null; }
        }

#if CUO_DEVTOOLS
        // The replay look identities live in a box created on the first non-default write: live play never creates it,
        // and under an active replay clock the presented identity follows ActivatePosePick like the copy it replaced.
        [Fact]
        public void Replay_Looks_Are_Written_Under_Replay_And_Follow_Activation()
        {
            var idle = new MobileFrameCache { ReplayEmitLook = default, ReplayPresentedLook = default };
            Assert.Equal(default, idle.ReplayEmitLook);
            Assert.Equal(default, idle.ReplayLegacyLook);
            Assert.Equal(default, idle.ReplayPresentedLook);

            using var clock = new ClassicUO.Replay.ReplayClock(ClassicUO.UnitTests.Replay.ReplayClockTests.Header(), ClassicUO.Replay.ReplayClockMode.Replay);
            LookPrefetch.TicksForTests = 1000;
            try
            {
                var (cache, _, _) = TwoPoseLooks();
                var emit = cache.ReplayEmitLook;
                var legacy = cache.ReplayLegacyLook;
                Assert.NotEqual(default, emit);
                Assert.NotEqual(default, legacy);
                Assert.NotEqual(emit, legacy);
                Assert.Equal(legacy, cache.ReplayPresentedLook);
                cache.ActivatePosePick(false); Assert.Equal(emit, cache.ReplayPresentedLook);
                cache.ActivatePosePick(true); Assert.Equal(legacy, cache.ReplayPresentedLook);

                cache.Reset();
                Assert.Equal(default, cache.ReplayEmitLook);
                Assert.Equal(default, cache.ReplayLegacyLook);
                Assert.Equal(default, cache.ReplayPresentedLook);
            }
            finally { LookPrefetch.TicksForTests = null; }
        }
#endif
    }
}
