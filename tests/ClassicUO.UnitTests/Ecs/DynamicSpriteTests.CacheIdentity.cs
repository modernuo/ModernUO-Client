using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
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
    }
}
