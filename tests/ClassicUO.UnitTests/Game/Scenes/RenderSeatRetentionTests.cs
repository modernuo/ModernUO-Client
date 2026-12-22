using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using Entity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public class RenderSeatRetentionTests
{
    private static readonly GfxTexture Texture = TestTexture.New();
    private static (AnimationsLoader, GpuSpriteTables) Fixture()
    {
        var bodies = new AnimBodyEntry[1024];
        for (int b = 0; b < bodies.Length; b++)
        {
            bodies[b].AliasBody = AnimConst.NoBody;
            bodies[b].CorpseBody = AnimConst.NoBody;
        }

        var dirs = new List<AnimDirEntry>();
        var frames = new List<AnimFrameEntry>();
        foreach (ushort body in new ushort[] { 200, 400, 512, 513 })
        {
            bodies[body] = new AnimBodyEntry
            {
                FirstDir = (uint)dirs.Count,
                ActionCount = 35,
                Type = body >= 512 ? AnimType.Equipment : body == 400 ? AnimType.Human : AnimType.Animal,
                AliasBody = AnimConst.NoBody,
                CorpseBody = AnimConst.NoBody
            };
            for (int a = 0; a < 35; a++)
                for (int d = 0; d < 8; d++)
                {
                    int n = (a + d) % 4 + 1;
                    dirs.Add(new AnimDirEntry { FirstFrame = (uint)frames.Count, FrameCount = (ushort)n });
                    for (int f = 0; f < n; f++)
                    {
                        ushort w = (ushort)(21 + (a + d) % 3 * 8), h = (ushort)(31 + (a + d) % 4 * 21);
                        var sp = new SpriteEntry
                        {
                            OrigW = w,
                            OrigH = h,
                            W = w,
                            H = h,
                            X = 13,
                            Y = 17
                        };
                        if (f == 1)
                        {
                            sp.TrimX = 3;
                            sp.TrimY = 5;
                            sp.W = (ushort)(w - 7);
                            sp.H = (ushort)(h - 11);
                        }

                        if (f == 2)
                        {
                            sp.W = sp.H = 0;
                        }

                        if (f == 3)
                        {
                            sp.OrigW = sp.OrigH = sp.W = sp.H = 0;
                        }

                        frames.Add(new AnimFrameEntry { Sprite = sp, CenterX = (short)(w / 2 - 3), CenterY = (short)(-3 - a % 7) });
                    }
                }
        }

        bodies[401].AliasBody = 400;
        var anims = new AnimationsLoader(new UOFileManager(default, Path.GetTempPath(), null));
        var arr = frames.ToArray();
        anims.SetTablesForTests(bodies, dirs.ToArray(), arr);
        return (anims, new GpuSpriteTables(Array.Empty<SpriteEntry>(), arr, null, 3000, 40, false));
    }

    private sealed class Atlas : ILegacySpriteSource
    {
        public bool BlockBody;
        AnimationsLoader a;
        Dictionary<(ushort, byte, byte, bool), SpriteInfo[]> map = new();
        SpriteInfo dummy;
        public Atlas(AnimationsLoader x)
        {
            a = x;
        }

        public ref readonly SpriteInfo Art(uint id) => ref dummy;
        public Span<SpriteInfo> Frames(ushort b, byte g, byte d, bool eq, bool corpse)
        {
            if (BlockBody && !eq)
                return Span<SpriteInfo>.Empty;
            var key = (b, g, d, eq);
            if (!map.TryGetValue(key, out var result))
            {
                result = Array.Empty<SpriteInfo>();
                if (MobileSpriteExtract.TryGetFrames(a, b, g, d, eq, corpse, out var first, out var count, out _))
                {
                    result = new SpriteInfo[count];
                    for (int i = 0; i < count; i++)
                    {
                        var f = a.PackFrames[first + i];
                        if (f.Sprite.OrigW == 0 || f.Sprite.OrigH == 0)
                            continue;
                        result[i] = new SpriteInfo
                        {
                            Texture = Texture,
                            UV = new Rectangle(11, 19, f.Sprite.OrigW, f.Sprite.OrigH),
                            Center = new Point(f.CenterX, f.CenterY)
                        };
                    }
                }

                map.Add(key, result);
            }

            return result;
        }
    }

    private sealed class Recorder : ISpriteCapture
    {
        public List<LegacyDraw> Calls = new();
        public bool Draw(GfxTexture t, Vector2 p, Rectangle s, Vector3 h, bool f, bool scaled, float d, SpriteCaptureMode m)
        {
            Calls.Add(new LegacyDraw { Texture = t, Position = p, Source = s, Hue = h, Flip = f, Depth = d, Mode = m });
            return true;
        }

        public bool DrawRotated(GfxTexture t, Vector2 p, Rectangle s, Vector3 h, float r, float d) => true;
        public bool DrawSitted(GfxTexture t, Vector2 p, Rectangle s, Vector3 m, Vector3 h, bool f, float d)
        {
            Calls.Add(new LegacyDraw { Texture = t, Position = p, Source = s, Hue = h, Flip = f, Depth = d, Mode = SpriteCaptureMode.Sitted, SitMod = m });
            return true;
        }
    }

    private static List<LegacyDraw> Draw(MobileSpriteExtract ex, Atlas at, Entity e, MobileFrameCache cache)
    {
        var b = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var rec = new Recorder();
        b.Capture = rec;
        var row = EcsRead.Row(e);
        ex.DrawLegacy(b, at, e, in row, in row.Get<AnimationState>(), in row.Get<MobileRenderState>(), 600, 400, 812.25f, cache);
        return rec.Calls;
    }

    // Ported from the reviewer's Rows(): the unconditional per-look reset loses these rows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_seated_body_retains_equipment_rows_in_selection_draw_and_gpu(bool enabled)
    {
        var (a, t) = Fixture();
        var at = new Atlas(a);
        var mirror = new WorldMirror();
        var e = mirror.UpsertMobile(256, 400, 0, 1000, 1200, 0, 2, 0, false);
        e.AddComponent(new AnimationState { Body = 400, Group = 4, Dir = 2, Facing = 2, Frame = 0, Flags = AnimStateFlags.Visible | AnimStateFlags.Human | AnimStateFlags.Sitting | AnimStateFlags.CharSitting });
        e.AddComponent(new MobileRenderState { Alpha = 255 });
        e.AddComponent(new EquipmentSlots());
        ref var eq = ref e.GetComponent<EquipmentSlots>();
        eq.Count = 1;
        eq.Slots[0] = new EquipSlot
        {
            Item = 0x40000010,
            DrawBody = 512,
            Layer = 22,
            Group = 0xFF
        };
        var ex = new MobileSpriteExtract(a)
        {
            PoseResolverForTests = new RenderFactResolver(RenderMetadata.Empty, enabled)
        };
        var expected = new Vector3(0.34615386f, 0.59615386f, 1);
        ex.BeginSelect(at);
        ex.Select(e, 600, 400, 812.25f);
        Assert.Equal(expected, ex.Selected.ToArray().Single(s => s.Body == 512).SitMod);
        at.BlockBody = true;
        ex.BeginSelect(at);
        ex.Select(e, 600, 400, 812.25f);
        Assert.Equal(expected, Assert.Single(ex.Selected.ToArray()).SitMod);
        at.BlockBody = false;
        var cache = new MobileFrameCache
        {
            SelectGen = 1
        };
        Draw(ex, at, e, cache);
        at.BlockBody = true;
        cache.SelectGen++;
        Assert.Equal(expected, Assert.Single(Draw(ex, at, e, cache)).SitMod);
        ex.Begin(in t, 0, 0);
        ex.Emit(e, 600, 400, 812.25f, new MobileFrameCache());
        MobileSpriteExtract.TryGetFrames(a, 400, 4, 2, false, false, out var first, out _, out _);
        t.AnimFrames[first].Sprite.OrigW = 0;
        t.AnimFrames[first].Sprite.OrigH = 0;
        ex.Begin(in t, 0, 0);
        ex.Emit(e, 600, 400, 812.25f, new MobileFrameCache());
        Assert.Equal(3, ex.Instances.Length);
        AllocationAssert.Zero(() =>
        {
            ex.Begin(in t, 0, 0);
            ex.Select(e, 600, 400, 812.25f);
            ex.Begin(in t, 0, 0);
            ex.Emit(e, 600, 400, 812.25f);
        }, operationsPerBatch: 1000);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authored_rows_do_not_replace_retained_fallback_history(bool warmLegacy)
    {
        var (a, t) = Fixture();
        var at = new Atlas(a);
        var mirror = new WorldMirror();
        var e = mirror.UpsertMobile(256, 400, 0, 1000, 1200, 0, 2, 0, false);
        e.AddComponent(new AnimationState { Body = 400, Group = 4, Dir = 2, Facing = 2, Frame = 0, Flags = AnimStateFlags.Visible | AnimStateFlags.Human | AnimStateFlags.Sitting | AnimStateFlags.CharSitting });
        e.AddComponent(new MobileRenderState { Alpha = 255 });
        e.AddComponent(new EquipmentSlots());
        ref var eq = ref e.GetComponent<EquipmentSlots>();
        eq.Count = 1;
        eq.Slots[0] = new EquipSlot
        {
            Item = 0x40000010,
            DrawBody = 512,
            Layer = 22,
            Group = 0xFF
        };
        var ex = new MobileSpriteExtract(a)
        {
            PoseResolverForTests = new RenderFactResolver(RenderMetadata.Empty, false)
        };
        if (warmLegacy)
        {
            ex.BeginSelect(at);
            ex.Select(e, 600, 400, 812.25f);
        }

        var profiles = new RenderProfiles(new[] { new RenderProfile(1, landmarks: new[] { new RenderPoint(0, 5), new RenderPoint(0, 12), new RenderPoint(0, 30) }) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Seated, null, null, null, 0, null, new PoseVisualFacts(PoseVisualFields.LandmarkProfile, 0, LandmarkProfile: 1)) }, profiles);
        ex.PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        ex.BeginSelect(at);
        ex.Select(e, 600, 400, 812.25f);
        Assert.True((ex.Selected.ToArray().Single(s => s.Body == 512).Flags & DynamicSpriteFlags.AuthoredSeat) != 0);
        foreach (bool enabled in new[] { false, true })
        {
            ex.PoseResolverForTests = new RenderFactResolver(RenderMetadata.Empty, enabled);
            at.BlockBody = true;
            ex.BeginSelect(at);
            ex.Select(e, 600, 400, 812.25f);
            var equipment = Assert.Single(ex.Selected.ToArray());
            Assert.Equal(warmLegacy ? new Vector3(0.34615386f, 0.59615386f, 1) : new Vector3(0, 0, 1), equipment.SitMod);
            Assert.False((equipment.Flags & DynamicSpriteFlags.AuthoredSeat) != 0);
        }
    }
}
