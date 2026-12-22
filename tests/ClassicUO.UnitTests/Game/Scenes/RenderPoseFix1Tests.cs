using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;
using Entity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Ecs;

[Collection("LookPrefetch")]
public class RenderPoseFix1Tests
{
    // The review fixture fixes action 4/5 at frame IDs 791/812 and widths 21/29.
    private static (AnimationsLoader, GpuSpriteTables) Fixture()
    {
        var bodies = new AnimBodyEntry[1024];
        for (int i = 0; i < bodies.Length; i++)
            bodies[i].AliasBody = bodies[i].CorpseBody = AnimConst.NoBody;
        var dirs = new List<AnimDirEntry>();
        var frames = new List<AnimFrameEntry>();
        foreach (ushort body in new ushort[] { 200, 400, 512, 513 })
        {
            bodies[body] = new AnimBodyEntry { FirstDir = (uint)dirs.Count, ActionCount = 35,
                Type = body >= 512 ? AnimType.Equipment : body == 400 ? AnimType.Human : AnimType.Animal,
                AliasBody = AnimConst.NoBody, CorpseBody = AnimConst.NoBody };
            for (int a = 0; a < 35; a++)
            for (int d = 0; d < 8; d++)
            {
                int count = (a + d) % 4 + 1;
                dirs.Add(new AnimDirEntry { FirstFrame = (uint)frames.Count, FrameCount = (ushort)count });
                for (int f = 0; f < count; f++)
                {
                    ushort w = (ushort)(21 + (a + d) % 3 * 8), h = (ushort)(31 + (a + d) % 4 * 21);
                    var sprite = new SpriteEntry { OrigW = w, OrigH = h, W = w, H = h, X = 13, Y = 17 };
                    frames.Add(new AnimFrameEntry { Sprite = sprite, CenterX = (short)(w / 2 - 3), CenterY = (short)(-3 - a % 7) });
                }
            }
        }
        var anims = new AnimationsLoader(new UOFileManager(default, Path.GetTempPath(), null));
        var array = frames.ToArray();
        anims.SetTablesForTests(bodies, dirs.ToArray(), array);
        return (anims, new GpuSpriteTables(Array.Empty<SpriteEntry>(), array, null, 3000, 40, false));
    }

    private static Entity Mobile()
    {
        var e = new WorldMirror().UpsertMobile(0x100, 400, 0, 1000, 1200, 0, 2, 0, false);
        e.AddComponent(new AnimationState { Body = 400, Group = 4, Facing = 5, Dir = 2, Frame = 0,
            Flags = AnimStateFlags.Visible | AnimStateFlags.Human });
        e.AddComponent(new MobileRenderState { Alpha = 255 });
        e.AddComponent(new EquipmentSlots());
        return e;
    }

    private sealed class Residency : IDynamicPageResidency
    {
        public bool Missing;
        public bool Resident(in SpriteInstance sprite) => !Missing;
        public void Request(in SpriteInstance sprite) { }
    }

    private sealed class Atlas : ILegacySpriteSource
    {
        private static readonly GfxTexture Texture = TestTexture.New();
        private readonly AnimationsLoader _anims;
        private readonly Dictionary<(ushort, byte, byte, bool), SpriteInfo[]> _frames = new();
        private SpriteInfo _dummy;
        public bool Missing;
        public Atlas(AnimationsLoader anims) => _anims = anims;
        public ref readonly SpriteInfo Art(uint id) => ref _dummy;
        public Span<SpriteInfo> Frames(ushort body, byte group, byte dir, bool equip, bool corpse)
        {
            if (Missing) return Span<SpriteInfo>.Empty;
            var key = (body, group, dir, equip);
            if (!_frames.TryGetValue(key, out var result))
            {
                result = Array.Empty<SpriteInfo>();
                if (MobileSpriteExtract.TryGetFrames(_anims, body, group, dir, equip, corpse, out uint first, out int count, out _))
                {
                    result = new SpriteInfo[count];
                    for (int i = 0; i < count; i++)
                    {
                        var f = _anims.PackFrames[first + i];
                        result[i] = new SpriteInfo { Texture = Texture, UV = new Rectangle(11, 19, f.Sprite.OrigW, f.Sprite.OrigH),
                            Center = new Point(f.CenterX, f.CenterY) };
                    }
                }
                _frames.Add(key, result);
            }
            return result;
        }
    }

    private sealed class Recorder : ISpriteCapture
    {
        public readonly List<LegacyDraw> Calls = new();
        public bool Draw(GfxTexture t, Vector2 p, Rectangle s, Vector3 h, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
        {
            Calls.Add(new LegacyDraw { Texture = t, Position = p, Source = s, Hue = h, Flip = flip, Depth = depth, Mode = mode });
            return true;
        }
        public bool DrawRotated(GfxTexture t, Vector2 p, Rectangle s, Vector3 h, float rotation, float depth) => throw new NotSupportedException();
        public bool DrawSitted(GfxTexture t, Vector2 p, Rectangle s, Vector3 m, Vector3 h, bool flip, float depth) => throw new NotSupportedException();
    }

    private static List<LegacyDraw> Draw(MobileSpriteExtract extract, Atlas atlas, Entity e, MobileFrameCache cache)
    {
        var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
        var recorder = new Recorder();
        batcher.Capture = recorder;
        var row = EcsRead.Row(e);
        extract.DrawLegacy(batcher, atlas, e, in row, in row.Get<AnimationState>(), in row.Get<MobileRenderState>(), 600, 400, 812.25f, cache);
        return recorder.Calls;
    }

    private static RenderMetadata Metadata(string family = "empty")
    {
        var poses = RenderPoses.Empty;
        if (family is "other-body" or "body")
            poses = new RenderPoses(new[] { new RenderPoseRecord(family == "body" ? (ushort)400 : (ushort)200, PoseKind.Live, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(3, 7))) }, RenderProfiles.Empty);
        if (family is "absent" or "refused")
        {
            var manifest = new Manifest();
            if (family == "refused")
                manifest.RenderMetadata = new() { new RenderMetadataDescriptor { Path = RenderPoseFile.PosesPath } };
            poses = PackPoseMetadata.Load(Path.GetTempPath(), manifest, out var reason);
            Assert.Equal(family == "refused", reason != null);
            Assert.Same(RenderPoses.Empty, poses);
        }
        return new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
    }

    [Theory]
    [InlineData(false, "empty", false)] [InlineData(true, "empty", false)]
    [InlineData(false, "empty", true)] [InlineData(true, "empty", true)]
    [InlineData(false, "other-body", false)] [InlineData(true, "other-body", false)]
    [InlineData(false, "other-body", true)] [InlineData(true, "other-body", true)]
    [InlineData(false, "body", false)] [InlineData(true, "body", false)]
    public void Neutral_owner_swap_keeps_the_reviewers_21_pixel_hold(bool legacy, string family, bool enabled)
    {
        var (anims, tables) = Fixture(); var e = Mobile();
        var ownerA = Metadata(family); var ownerB = Metadata(family);
        Assert.NotSame(ownerA, ownerB);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(ownerA, enabled) };
        var atlas = new Atlas(anims); var pages = new Residency(); extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            extract.Begin(in tables, 0, 0);
            if (legacy) Assert.Equal(21, Draw(extract, atlas, e, cache)[0].Source.Width);
            else { extract.Emit(e, 600, 400, 812.25f, cache); Assert.Equal(21, extract.Instances[0].Width); }
            e.GetComponent<AnimationState>().Group = 5; cache.SelectGen++;
            pages.Missing = atlas.Missing = true;
            extract.PoseResolverForTests = new RenderFactResolver(ownerB, enabled);
            extract.Begin(in tables, 0, 0);
            int before = LookPrefetch.FrameHeld;
            if (legacy)
            {
                var calls = Draw(extract, atlas, e, cache);
                Assert.Equal(2, calls.Count);
                Assert.Equal(21, calls[0].Source.Width);
            }
            else
            {
                extract.Emit(e, 600, 400, 812.25f, cache);
                Assert.Equal(2, extract.Instances.Length);
                Assert.Equal(21, extract.Instances[0].Width);
            }
            Assert.Equal(1, LookPrefetch.FrameHeld - before);
            Assert.Equal(1000u, cache.HoldSince);
            Assert.Equal(0, cache.EmitIncomplete);
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Empty_family_switch_keeps_the_reviewers_21_pixel_hold(bool legacy)
    {
        var (anims, tables) = Fixture();
        var e = Mobile();
        var metadata = Metadata();
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(metadata, false) };
        var atlas = new Atlas(anims);
        var pages = new Residency();
        extract.PageResidency = pages;
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            extract.Begin(in tables, 0, 0);
            int width;
            if (legacy) width = Draw(extract, atlas, e, cache)[0].Source.Width;
            else { extract.Emit(e, 600, 400, 812.25f, cache); width = extract.Instances[0].Width; }
            Assert.Equal(21, width);
            e.GetComponent<AnimationState>().Group = 5; cache.SelectGen++;
            extract.PoseResolverForTests = new RenderFactResolver(metadata, true);
            pages.Missing = atlas.Missing = true;
            extract.Begin(in tables, 0, 0);
            if (legacy)
            {
                var calls = Draw(extract, atlas, e, cache);
                Assert.NotEmpty(calls);
                Assert.Equal(21, calls[0].Source.Width);
            }
            else { extract.Emit(e, 600, 400, 812.25f, cache); Assert.Equal(21, extract.Instances[0].Width); }
            Assert.Equal(1000u, cache.HoldSince);
            Assert.Equal(0, cache.EmitIncomplete);
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false, "empty")] [InlineData(true, "empty")]
    [InlineData(false, "absent")] [InlineData(true, "absent")]
    [InlineData(false, "refused")] [InlineData(true, "refused")]
    [InlineData(false, "other-body")] [InlineData(true, "other-body")]
    [InlineData(false, "body")] [InlineData(true, "body")]
    public void Switch_flip_at_every_missing_hold_expiry_and_ready_transition_matches_fixed_switch(bool legacy, string family)
    {
        // First sight, blank expiry, complete A, hold B, hold expiry, ready B, hold C, ready C, replay C.
        var steps = new (uint Tick, byte Group, bool Missing)[] {
            (1000, 4, true), (1024, 4, true), (1025, 4, true), (1030, 4, false),
            (1040, 5, true), (1089, 5, true), (1090, 5, true), (1091, 5, false),
            (1100, 6, true), (1101, 6, false), (1102, 6, false) };
        var (anims, tables) = Fixture();
        var metadata = Metadata(family);
        var ownerB = Metadata(family);
        var empty = Metadata();
        LookPrefetch.OverrideForTests = true;
        try
        {
            byte[] Run(bool initial, int flip, int swap = int.MaxValue, bool reverse = false, bool toEmpty = false)
            {
                var e = Mobile(); var cache = new MobileFrameCache { SelectGen = 1 };
                var pages = new Residency(); var atlas = new Atlas(anims);
                var extract = new MobileSpriteExtract(anims) { PageResidency = pages };
                using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
                for (int i = 0; i < steps.Length; i++)
                {
                    var step = steps[i];
                    LookPrefetch.TicksForTests = step.Tick;
                    if (e.GetComponent<AnimationState>().Group != step.Group) cache.SelectGen++;
                    e.GetComponent<AnimationState>().Group = step.Group;
                    pages.Missing = atlas.Missing = step.Missing;
                    bool switched = flip == -1 ? (i & 1) != 0 : i >= flip;
                    var owner = i < swap ? (reverse ? ownerB : metadata) : toEmpty ? empty : reverse ? metadata : ownerB;
                    extract.PoseResolverForTests = new RenderFactResolver(owner, switched ? !initial : initial);
                    extract.Begin(in tables, 0, 0);
                    int heldBefore = LookPrefetch.FrameHeld, waitBefore = LookPrefetch.FrameFirstSightWait;
                    if (legacy)
                    {
                        var calls = Draw(extract, atlas, e, cache); writer.Write(calls.Count);
                        foreach (var d in calls)
                        {
                            writer.Write(d.Position.X); writer.Write(d.Position.Y); writer.Write(d.Source.X); writer.Write(d.Source.Y);
                            writer.Write(d.Source.Width); writer.Write(d.Source.Height); writer.Write(d.Depth); writer.Write(d.Flip);
                        }
                    }
                    else
                    {
                        extract.Emit(e, 600, 400, 812.25f, cache);
                        writer.Write(extract.Instances.Length); writer.Write(MemoryMarshal.AsBytes(extract.Instances));
                    }
                    writer.Write(extract.FrameInfo.X); writer.Write(extract.FrameInfo.Y);
                    writer.Write(extract.FrameInfo.Width); writer.Write(extract.FrameInfo.Height);
                    writer.Write(cache.HoldSince); writer.Write(cache.EmitIncomplete);
                    writer.Write(LookPrefetch.FrameHeld - heldBefore);
                    writer.Write(LookPrefetch.FrameFirstSightWait - waitBefore);
                }
                return bytes.ToArray();
            }
            foreach (bool initial in new[] { false, true })
            {
                if (family == "body" && initial) continue;
                byte[] baseline = Run(initial, int.MaxValue);
                // Applicable rows are neutral only while OFF; other families cover all switch histories.
                var flips = family == "body" ? new[] { int.MaxValue } : Enumerable.Range(-1, steps.Length + 1).Append(int.MaxValue);
                foreach (int flip in flips)
                {
                    Assert.Equal(baseline, Run(initial, flip));
                    for (int swap = 0; swap < steps.Length; swap++)
                    {
                        Assert.Equal(baseline, Run(initial, flip, swap));
                        Assert.Equal(baseline, Run(initial, flip, swap, reverse: true));
                        Assert.Equal(baseline, Run(initial, flip, swap, toEmpty: true));
                    }
                }
                if (family == "body")
                    for (int swap = 0; swap < steps.Length; swap++)
                        Assert.Equal(baseline, Run(false, swap, swap, toEmpty: true));
            }
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData("body", false, "empty", true, true)]
    [InlineData("body", false, "other-body", true, true)]
    [InlineData("empty", true, "body", false, true)]
    [InlineData("empty", true, "body", true, false)]
    [InlineData("body", false, "body", true, false)]
    [InlineData("body", true, "empty", false, false)]
    [InlineData("body", true, "body", false, false)]
    [InlineData("body", true, "body", true, false)]
    public void Owner_transition_uses_effective_geometry_from_each_owner(string firstFamily, bool firstEnabled,
        string nextFamily, bool nextEnabled, bool holds)
    {
        var (anims, tables) = Fixture();
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            foreach (bool legacy in new[] { false, true })
            {
                var e = Mobile(); var cache = new MobileFrameCache { SelectGen = 1 };
                var atlas = new Atlas(anims); var pages = new Residency();
                var extract = new MobileSpriteExtract(anims) { PageResidency = pages,
                    PoseResolverForTests = new RenderFactResolver(Metadata(firstFamily), firstEnabled) };
                extract.Begin(in tables, 0, 0);
                if (legacy) Assert.Equal(21, Draw(extract, atlas, e, cache)[0].Source.Width);
                else { extract.Emit(e, 600, 400, 812.25f, cache); Assert.Equal(21, extract.Instances[0].Width); }
                e.GetComponent<AnimationState>().Group = 5; cache.SelectGen++;
                pages.Missing = atlas.Missing = true;
                extract.PoseResolverForTests = new RenderFactResolver(Metadata(nextFamily), nextEnabled);
                extract.Begin(in tables, 0, 0);
                int before = LookPrefetch.FrameHeld;
                if (legacy)
                {
                    var calls = Draw(extract, atlas, e, cache);
                    Assert.Equal(holds ? 2 : 0, calls.Count);
                    if (holds) Assert.Equal(21, calls[0].Source.Width);
                }
                else
                {
                    extract.Emit(e, 600, 400, 812.25f, cache);
                    Assert.Equal(holds ? 21 : 29, extract.Instances[0].Width);
                    Assert.Equal(holds ? (byte)0 : (byte)2, cache.EmitIncomplete);
                }
                Assert.Equal(holds ? 1 : 0, LookPrefetch.FrameHeld - before);
                Assert.Equal(holds ? 1000u : 0u, cache.HoldSince);
            }
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void Authored_recordings_still_invalidate_in_both_switch_directions(bool legacy, bool initiallyEnabled)
    {
        var (anims, tables) = Fixture(); var e = Mobile();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(3, 7))) }, RenderProfiles.Empty);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(metadata, initiallyEnabled) };
        var pages = new Residency(); extract.PageResidency = pages; var atlas = new Atlas(anims);
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            extract.Begin(in tables, 0, 0);
            float before;
            if (legacy) before = Draw(extract, atlas, e, cache)[0].Position.X;
            else { extract.Emit(e, 600, 400, 812.25f, cache); before = extract.Instances[0].X; }
            extract.PoseResolverForTests = new RenderFactResolver(metadata, !initiallyEnabled);
            pages.Missing = atlas.Missing = true;
            extract.Begin(in tables, 0, 0);
            if (legacy) Assert.Empty(Draw(extract, atlas, e, cache));
            else
            {
                extract.Emit(e, 600, 400, 812.25f, cache);
                Assert.NotEqual(before, extract.Instances[0].X);
            }
            Assert.Equal(0u, cache.HoldSince);
            pages.Missing = atlas.Missing = false;
            extract.Begin(in tables, 0, 0);
            if (legacy) Assert.NotEqual(before, Draw(extract, atlas, e, cache)[0].Position.X);
            else { extract.Emit(e, 600, 400, 812.25f, cache); Assert.NotEqual(before, extract.Instances[0].X); }
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Neutral_switch_reuse_preserves_a_later_hold_into_an_authored_look(bool legacy)
    {
        var (anims, tables) = Fixture(); var e = Mobile();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, 5, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(3, 7))) }, RenderProfiles.Empty);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(metadata, false) };
        var pages = new Residency(); extract.PageResidency = pages; var atlas = new Atlas(anims);
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            int RenderWidth()
            {
                extract.Begin(in tables, 0, 0);
                if (legacy)
                {
                    var calls = Draw(extract, atlas, e, cache);
                    Assert.NotEmpty(calls);
                    return calls[0].Source.Width;
                }
                extract.Emit(e, 600, 400, 812.25f, cache);
                return extract.Instances[0].Width;
            }
            Assert.Equal(21, RenderWidth());
            var resolver = new RenderFactResolver(metadata, true);
            extract.PoseResolverForTests = resolver;
            Assert.Equal(21, RenderWidth()); // A has no facts; this switch is a no-op.
            e.GetComponent<AnimationState>().Group = 5; cache.SelectGen++;
            pages.Missing = atlas.Missing = true;
            Assert.Equal(21, RenderWidth()); // B has facts, but the renderer still holds A.
            Assert.True(RenderPosePicking.UseRecordedLook(cache, in resolver, true));
            Assert.Equal(791u, cache.PosePickRecords[0].Id);
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Renderer_switch_reactivates_the_pick_of_its_held_and_replayed_draw(bool legacyFirst)
    {
        var (anims, tables) = Fixture(); var e = Mobile();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground, 0, Ground: new RenderPoint(3, 7))) }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        var pages = new Residency(); extract.PageResidency = pages; var atlas = new Atlas(anims);
        var cache = new MobileFrameCache { SelectGen = 1 };
        LookPrefetch.OverrideForTests = true; LookPrefetch.TicksForTests = 1000;
        try
        {
            void Render(bool legacy)
            {
                extract.Begin(in tables, 0, 0);
                if (legacy) Draw(extract, atlas, e, cache); else extract.Emit(e, 600, 400, 812.25f, cache);
            }
            Render(legacyFirst); Assert.Equal(791u, cache.PosePickRecords[0].Id);
            var first = cache.PosePickRecords.Take(cache.PosePickCount).ToArray();
            e.GetComponent<AnimationState>().Group = 5; cache.SelectGen++;
            Render(!legacyFirst); Assert.Equal(812u, cache.PosePickRecords[0].Id);
            pages.Missing = atlas.Missing = true;
            Render(legacyFirst);
            Assert.True(RenderPosePicking.UseRecordedLook(cache, in resolver, true));
            Assert.Equal(first, cache.PosePickRecords.Take(cache.PosePickCount));
            // The other renderer can still replay B even while pages for a new selection are missing.
            Render(!legacyFirst); Assert.Equal(812u, cache.PosePickRecords[0].Id);
            Render(legacyFirst); Assert.Equal(791u, cache.PosePickRecords[0].Id);
        }
        finally { LookPrefetch.OverrideForTests = null; LookPrefetch.TicksForTests = null; }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Trimmed_authored_partitions_have_identical_fresh_cached_and_gpu_effect_coverage(bool flip)
    {
        var (anims, tables) = Fixture(); var e = Mobile();
        if (flip) e.GetComponent<AnimationState>().Flags |= AnimStateFlags.Mirror;
        const uint first = 791;
        tables.AnimFrames[first].Sprite = new SpriteEntry { OrigW = 21, OrigH = 31, W = 12, H = 20, TrimX = 3, TrimY = 5, X = 13, Y = 17 };
        var random = new Random(6006);
        for (int sample = 0; sample < 80; sample++)
        {
            var slices = new List<RenderSlice>();
            if (sample == 0)
                slices.AddRange(new[] { new RenderSlice(0, 0, 3, 31, 0, 0), new RenderSlice(3, 0, 21, 31, 200, 0) });
            else
            {
                for (int x = 0; x < 21;)
                {
                    int right = Math.Min(21, x + random.Next(1, 9));
                    for (int y = 0; y < 31;)
                    {
                        int bottom = Math.Min(31, y + random.Next(1, 13));
                        slices.Add(new RenderSlice(x, y, right, bottom, random.Next(0, 201), 0)); y = bottom;
                    }
                    x = right;
                }
            }
            var poses = new RenderPoses(new[] { new RenderPoseRecord(400, PoseKind.Live, 4, 5, 0, 1, null,
                new PoseVisualFacts(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)) },
                new RenderProfiles(new[] { new RenderProfile(1, slices.ToArray()) }));
            var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
            extract.Begin(in tables, 0, 0); extract.Select(e, 600, 400, 812.25f);
            var fresh = new EffectMobileFrame(); fresh.Collect(extract.Selected, tables.AnimFrames, 256, 813.25f, new Point(622, 419));
            var gpu = new EffectMobileFrame(); var instances = new SpriteInstance[256]; int n = 0;
            foreach (ref readonly var record in extract.Selected) GpuSpriteResolve.Resolve(in tables, in record, 0, 0, ref instances, ref n);
            gpu.CollectGpu(instances.AsSpan(0, n), 0, 0, 256, 1000, 813.25f, new Point(622, 419));
            var atlas = new Atlas(anims); var cache = new MobileFrameCache { SelectGen = 1 };
            Draw(extract, atlas, e, cache);
            var row = EcsRead.Row(e);
            var replay = extract.SelectOrder(e, in row, 600, 400, 812.25f, cache, atlas);
            Assert.NotEmpty(replay.ToArray());
            var cached = new EffectMobileFrame(); cached.CollectLegacy(replay, 600, 400, 256, 1000, 812.25f, new Point(622, 419));
            Assert.Equal(fresh.Strips.ToArray(), cached.Strips.ToArray());
            Assert.Equal(fresh.Strips.ToArray().Select(p => p.Bounds), gpu.Strips.ToArray().Select(p => p.Bounds));
            for (int i = 0; i < fresh.Strips.Length; i++) Assert.Equal(fresh.Strips[i].Depth, gpu.Strips[i].Depth, 2);
            if (sample == 0)
            {
                Assert.Single(cached.Strips.ToArray());
                if (!flip)
                {
                    var effect = new Rectangle(615, 400, 1, 1);
                    Assert.Equal(814f, EffectMobileOrder.Resolve(effect, 814f, 1000, cached.Strips,
                        ReadOnlySpan<EffectOrderPiece>.Empty, true, false, 0).Depth);
                }
            }
            for (int point = 0; point < 20; point++)
            {
                var bounds = new Rectangle(random.Next(600, 645), random.Next(370, 430), 1, 1);
                foreach (bool gpuMode in new[] { false, true })
                {
                    var expected = EffectMobileOrder.Resolve(bounds, 814f, 1000, fresh.Strips, ReadOnlySpan<EffectOrderPiece>.Empty, true, gpuMode, 0);
                    Assert.Equal(expected, EffectMobileOrder.Resolve(bounds, 814f, 1000, cached.Strips, ReadOnlySpan<EffectOrderPiece>.Empty, true, gpuMode, 0));
                    Assert.Equal(expected, EffectMobileOrder.Resolve(bounds, 814f, 1000, gpu.Strips, ReadOnlySpan<EffectOrderPiece>.Empty, true, gpuMode, 0));
                }
            }
        }
    }
}
