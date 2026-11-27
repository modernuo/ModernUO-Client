using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Render;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileConflictTests
{
    private static readonly Rectangle Bounds = new(0, 0, 80, 140);

    private static EffectOrderPiece[] Conflict() =>
    [
        new(Bounds, 200.28f, 100, 7, 10, 202.28f, new Point(10, 0)),
        new(Bounds, 202.28f, 100, 7, 10, 202.28f, new Point(10, 0)),
        new(Bounds, 201.28f, 101, 7, 20, 200.28f, new Point(-10, 0)),
        new(Bounds, 203.28f, 101, 7, 20, 200.28f, new Point(-10, 0))
    ];

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void InvertedInactiveRangePreservesActiveClampIncludingNearestRecursion(bool gpu, bool nearest)
    {
        // Different anchors intentionally exercise both bounds within one owner through Resolve.
        // Legacy: scalar [-2.99, 199.99] is feasible, but keys [4294960936, 2592038] wrap.
        // GPU: the sole feasible key is 2592036, but scalar [200.01, 199.99] is inverted.
        var pieces = new List<EffectOrderPiece>
        {
            new(Bounds, gpu ? 200 : -3, 100, gpu ? 3 : 7, 10, 199),
            new(Bounds, 200, 100, gpu ? 5 : 7, 10, 202)
        };
        if (nearest)
            // Its separate envelope makes the common active range infeasible, forcing ResolveNearest
            // to recurse into owner 10 (nearest to the effect). That unit retains the inactive inversion.
            pieces.Add(new(Bounds, 300, 100, 7, 20, 300, new Point(100, 0)));
        uint camera = BakeJob.CameraDepthKey(200);
        var result = EffectMobileOrder.Resolve(Bounds, 201, 100, pieces.ToArray(), [], true, gpu, camera);

        if (nearest)
        {
            // Owner 10's mixed sides split it. Owner 20's behind endpoint keeps both whole.
            Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, result.Decision);
            Assert.Equal(gpu ? 300f : 299.99f, result.Depth);
            Assert.Equal(gpu ? 3872038u : 3871911u, result.Key);
            Assert.Equal(20, result.ChosenMobile);
            Assert.Equal(0, result.BlockingMobile);
            Whole(pieces.ToArray(), result, gpu, camera);
        }
        else
        {
            Assert.Equal(EffectOrderDecision.Adjusted, result.Decision);
            Assert.Equal(gpu ? 200f : 199.99f, result.Depth);
            Assert.Equal(gpu ? 2592036u : 2591911u, result.Key);
            Assert.Equal(0, result.ChosenMobile);
            Assert.Equal(0, result.BlockingMobile);
            Assert.True(EffectMobileOrder.Passes(result, pieces[0], gpu, camera));
            Assert.False(EffectMobileOrder.Passes(result, pieces[1], gpu, camera));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingChosenEndpointIsStillAResolvedConflict(bool gpu)
    {
        EffectOrderPiece[] pieces =
        [
            new(Bounds, 200, 100, 7, 10, 201), new(Bounds, 202, 100, 7, 10, 201),
            new(Bounds, 204, 100, 7, 20, 205), new(Bounds, 206, 100, 7, 20, 205)
        ];
        var r = EffectMobileOrder.Resolve(Bounds, 202.01f, 100, pieces, [], true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
        Assert.Equal(10, r.ChosenMobile);
        Whole(pieces, r, gpu);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    public void ExtractUsesLiveSourceAndExactGpuKeyWhileOffSubmissionBytesMatch(bool gpu, int source)
    {
        var world = new World();
        var frame = new EffectMobileFrame();
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            var mobile = Mobile.Create(world, (uint)source);
            var art = new SpriteEntry[0x4000 + 0x37CC + 1];
            art[^1] = new SpriteEntry { Page = 9, X = 1523, Y = 1115, W = 69, H = 99,
                TrimX = 11, OrigW = 80, OrigH = 140 };
            var arts = new ArtLoader(new UOFileManager(default, Path.GetTempPath(), null));
            arts.SetTablesForTests(art);
            var tables = new GpuSpriteTables(art, [], null, 3000, 100, false);
            var extract = new EffectSpriteExtract(arts);
            var input = new EffectSpriteInput { Kind = EffectState.KIND_FIXED, Drawable = true,
                Graphic = 0x37CC, AnimGraphic = 0x37CC, X = 100, Source = mobile,
                SourceDepth = source == 10 ? 201.29f : 205.29f };
            frame.Begin(gpu, 0);
            MobileFrameCache.LegacyEntry[] entries =
            [
                new() { Kind = 1, Add = 0, Hue = Vector3.One, Source = new Rectangle(0, 0, 40, 80) },
                new() { Kind = 1, Add = 2, Hue = Vector3.One, Source = new Rectangle(0, 0, 40, 80) }
            ];
            frame.CollectLegacy(entries, 0, 0, 10, 100, 200);
            frame.CollectLegacy(entries, 0, 0, 20, 100, 204);

            byte[] Submit()
            {
                SpriteInstance[] instances = new SpriteInstance[1];
                int count = 0;
                GpuEffectResolve.Resolve(in tables, in extract.Sprite, 0, 0, ref instances, ref count);
                Assert.Equal(1, count);
                return MemoryMarshal.AsBytes(instances.AsSpan()).ToArray();
            }

            EffectMobileOrder.OverrideForTests = false;
            extract.Select(in input, 0, 0, 201.29f);
            byte[] original = Submit();
            extract.OrderFrame = frame;
            extract.Select(in input, 0, 0, 201.29f);
            Assert.Equal(original, Submit());
            Assert.Null(extract.Sprite.OrderedKey);

            EffectMobileOrder.OverrideForTests = true;
            extract.Select(in input, 0, 0, 201.29f);
            float endpoint = source == 10 ? 203 : 207;
            if (gpu) Assert.Equal(EffectMobileOrder.Key(endpoint, 100, 7) + 1, extract.Sprite.OrderedKey);
            else Assert.Equal(endpoint + .01f, extract.Sprite.Sprite.Depth);
            Assert.Equal(source, input.OrderOwner);
            input.Source = null;
            Assert.Equal(0, input.OrderOwner);
            input.Source = mobile;
            input.Kind = EffectState.KIND_DRAG;
            Assert.Equal(0, input.OrderOwner);
        }
        finally
        {
            EffectMobileFrame.End();
            EffectMobileOrder.OverrideForTests = previous;
            world.Clear();
        }
    }

    private static void Whole(ReadOnlySpan<EffectOrderPiece> pieces, EffectOrderResult result, bool gpu, uint camera = 0)
    {
        int owner = 0;
        bool front = false;
        foreach (var p in pieces)
        {
            bool pass = EffectMobileOrder.Passes(result, p, gpu, camera);
            if (owner == p.Owner) Assert.Equal(front, pass);
            else { owner = p.Owner; front = pass; }
        }
    }

    [Theory]
    [InlineData(false, 10, 200.27f)]
    [InlineData(true, 10, 200.27f)]
    [InlineData(false, 20, 203.29f)]
    [InlineData(true, 20, 203.29f)]
    public void AttachmentOnEitherMobileWinsOverDistance(bool gpu, int source, float expected)
    {
        var pieces = Conflict();
        var r = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, pieces, [], true, gpu, 0, source, new Point(9, 0));
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
        Assert.Equal(source, r.ChosenMobile);
        if (!gpu) Assert.Equal(expected, r.Depth);
        Whole(pieces, r, gpu);
        Assert.Equal(source == 20, EffectMobileOrder.Passes(r, pieces[0], gpu, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DistanceAndSerialTiesIgnoreEnumerationAndUnsignedSerialSign(bool gpu)
    {
        var pieces = Conflict();
        foreach (var input in new[] { pieces, pieces.Skip(2).Concat(pieces.Take(2)).ToArray() })
        {
            var nearest = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, input, [], true, gpu, 0, 0, new Point(-9, 0));
            Assert.Equal(20, nearest.ChosenMobile);
            var tie = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, input, [], true, gpu, 0);
            Assert.Equal(10, tie.ChosenMobile);
            Whole(input, tie, gpu);
        }
        for (int i = 0; i < 2; i++) pieces[i] = pieces[i] with { Owner = unchecked((int)0x80000000u) };
        Assert.Equal(20, EffectMobileOrder.Resolve(Bounds, 201.79f, 100, pieces, [], true, gpu, 0).ChosenMobile);
        // An attachment outside the overlapping units cannot override the distance metric.
        Assert.Equal(20, EffectMobileOrder.Resolve(Bounds, 201.79f, 100, pieces, [], true, gpu, 0, 999).ChosenMobile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtherUnitAndSceneryBlockersFallBackToNextMobile(bool gpu)
    {
        var pieces = Conflict();
        // Chosen mobile must remain behind at equality. Its lower endpoint splits owner 20.
        pieces[2] = pieces[2] with { Depth = 199.28f };
        var r = EffectMobileOrder.Resolve(Bounds, 202.28f, 100, pieces, [], true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
        Assert.Equal(20, r.ChosenMobile);
        Assert.Equal(0, r.BlockingMobile);
        Whole(pieces, r, gpu);

        pieces = Conflict();
        EffectOrderPiece[] scenery = [new(Bounds, 200.28f, 100, 7, 0, 0)];
        r = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, pieces, scenery, true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
        Assert.Equal(20, r.ChosenMobile);
        Assert.Equal(0, r.BlockingMobile);
        Whole(pieces, r, gpu);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidationIncludesNonIntersectingPartsAndGpuWindowClamps(bool gpu)
    {
        var pieces = Conflict();
        pieces[2] = pieces[2] with { Depth = 199.28f, Bounds = new Rectangle(1000, 1000, 20, 20) };
        var r = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, pieces, [], true, gpu, 0, 10);
        Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
        Assert.Equal(20, r.ChosenMobile);
        Assert.Equal(0, r.BlockingMobile);
        Whole(pieces, r, gpu);
        if (gpu)
        {
            r = EffectMobileOrder.Resolve(Bounds, 201.79f, 100, Conflict(), [], true, true, uint.MaxValue / 2, 10);
            Assert.False(r.Ordered);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedMount016SplitChoosesNearestNpcOrAttachedRider(bool gpu)
    {
        // bench-001613/mount-016-legacy:13019-13020: actual overlapping strips, M and E.
        // Bounds were not logged, so use one shared overlap rectangle; anchors are the recorded
        // tile projections relative to effect=(1228,1721,0), with no inferred offscreen strips.
        EffectOrderPiece[] pieces =
        [
            new(Bounds, 2949.28f, 1228, 7, 241827, 2949.28f, new Point(44, -44)),
            new(Bounds, 2951.28f, 1228, 7, 241827, 2949.28f, new Point(44, -44)),
            new(Bounds, 2953.29f, 1227, 7, 304326, 2953.29f, new Point(-88, 40))
        ];
        uint camera = BakeJob.CameraDepthKey(2950);
        foreach (int source in new[] { 0, 304326 })
        {
            var r = EffectMobileOrder.Resolve(Bounds, 2950.79f, 1228, pieces, [], true, gpu, camera, source);
            Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
            Assert.Equal(source == 0 ? 241827 : 304326, r.ChosenMobile);
            Whole(pieces, r, gpu, camera);
        }
        var off = EffectMobileOrder.Resolve(Bounds, 2950.79f, 1228, pieces, [], false, gpu, camera);
        Assert.True(EffectMobileOrder.Passes(off, pieces[0], gpu, camera));
        Assert.False(EffectMobileOrder.Passes(off, pieces[1], gpu, camera));
    }

    // Frame-zero metadata from classic-1.6 anim.bin SHA256
    // a0b87aff2fd9dbbcedae9accd7a587f4c2f2426afdfeb0321de282a33b87b447.
    // Rider 400/group25: dirs3=(28,57,14,17), 7=(29,51,13,25), 0=(28,56,18,20).
    // Mounts group2: 243/dir3=(102,65,50,-4), 794/dir7=(78,121,40,-41),
    // 1729/dir0=(99,102,49,-10); NPC401/group4/dir0=(24,62,13,-4).
    // Records are (width,height,centerX,centerY); no atlas pixel data is required.
    private static MobileFrameCache.LegacyEntry[] Geometry(int mount, bool npc = false)
    {
        var entries = new List<MobileFrameCache.LegacyEntry>();
        void Layer(int w, int h, int cx, int cy, int seat, int drawSeat = 0, bool mirror = false)
        {
            Span<(int Y, int H)> strips = stackalloc (int, int)[AnimationRules.MaxStrips(h)];
            int n = AnimationRules.Strips(h, cy, seat, strips);
            for (int i = 0; i < n; i++)
                if (strips[i].H > 0)
                    entries.Add(new() { X = -(mirror ? w - cx : cx), Y = -h - cy + drawSeat + strips[i].Y,
                        Kind = 1, Add = 2 * i, Hue = Vector3.One, Source = new Rectangle(0, 0, w, strips[i].H) });
        }
        if (npc) Layer(24, 62, 13, -4, 0, mirror: true);
        else switch (mount)
        {
            case 0x3E94: Layer(102, 65, 50, -4, 0); Layer(28, 57, 14, 17, 0); break;
            case 0x3EBD: Layer(78, 121, 40, -41, 0); Layer(29, 51, 13, 25, 0); break;
            case 0x3EE4: Layer(99, 102, 49, -10, -4, mirror: true); Layer(28, 56, 18, 20, -4, -4, true); break;
        }
        return entries.ToArray();
    }

    [Theory]
    [InlineData(false, 0x3E94, -1, -1)]
    [InlineData(true, 0x3E94, -1, -1)]
    [InlineData(false, 0x3EBD, 1, 1)]
    [InlineData(true, 0x3EBD, 1, 1)]
    [InlineData(false, 0x3EE4, 0, 0)]
    [InlineData(true, 0x3EE4, 0, 0)]
    public void ThreeTriageGapPosesHavePositiveRealGeometryOverlap(bool gpu, int mount, int dx, int dy)
    {
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, BakeJob.CameraDepthKey(2950));
        try
        {
            void Collect(int owner, int px, int py, float depth, bool npc)
            {
                var entries = Geometry(mount, npc);
                if (!gpu) frame.CollectLegacy(entries, px, py, owner, 1227, depth);
                else
                {
                    var instances = entries.Select(e => new SpriteInstance { X = px + e.X, Y = py + e.Y,
                        Whf = SpriteInstance.PackWhf(e.Source.Width, e.Source.Height, 0),
                        Depth = EffectMobileOrder.Key(depth + 1 + e.Add, 1227, 7) }).ToArray();
                    frame.CollectGpu(instances, 0, 0, owner, 1227, depth + 1, new Point(px + 22, py + 19));
                }
            }
            // Owned rider plus adjacent NPC, then two mounted units. Depth separation also exercises
            // nonintersecting closed envelopes; geometry overlaps in screen space in all three poses.
            foreach (bool npc in new[] { true, false })
            {
                frame.Begin(gpu, BakeJob.CameraDepthKey(2950));
                Collect(10, 0, 0, 2948.28f, false);
                Collect(20, 22, 0, 2952.28f, npc);
                // 37CC OrigW/H=80/140, trim=(11,0) from classic-1.6 art/sprites.bin.
                var effect = new Rectangle((dx - dy) * 22 - 18, (dx + dy) * 22 - 96, 80, 140);
                Assert.Contains(frame.Strips.ToArray(), s => s.Owner == 10 && effect.Intersects(s.Bounds));
                Assert.Contains(frame.Strips.ToArray(), s => s.Owner == 20 && effect.Intersects(s.Bounds));
                foreach (int source in new[] { 10, 20 })
                {
                    float depth = source == 10 ? 2949.79f : 2953.79f;
                    var r = EffectMobileOrder.Resolve(effect, depth, 1227, frame.Strips, [], true, gpu,
                        frame.CameraKey, source, new Point((dx - dy) * 22, (dx + dy) * 22));
                    Assert.Equal(EffectOrderDecision.ConflictResolvedByNearest, r.Decision);
                    Assert.Equal(source, r.ChosenMobile);
                    Whole(frame.Strips, r, gpu, frame.CameraKey);
                }
            }
        }
        finally { EffectMobileFrame.End(); }
    }
}
