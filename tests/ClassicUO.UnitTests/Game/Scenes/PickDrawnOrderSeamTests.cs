// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.UnitTests.Network.Packets;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;
using EcsEntity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Game.Scenes
{
    // pick_drawn_order through the client's globals (GameSeam): the real DrawnDepth(Mobile) -> MobileDepth -> SelectForPick path
    // with its ECS lookup and RealScreenPosition, pixel tests on the animation picker, seated records, items and corpses
    [Collection("SpanBuffersCollection")]
    public sealed class PickDrawnOrderSeamTests : IDisposable
    {
        private const ushort HUMAN = 400, HORSE = 200;

        private readonly GameSeam _seam = new GameSeam();
        private readonly AnimationsLoader _anims;

        public PickDrawnOrderSeamTests()
        {
            (AnimationsLoader fixture, GpuSpriteTables _) = DynamicSpriteTests.AnimFixture(5);
            _anims = _seam.Game.UO.FileManager.Animations;
            _anims.SetTablesForTests(fixture.PackBodies, fixture.PackDirs, fixture.PackFrames);
            PickDrawnOrder.BeginWalk();
        }

        public void Dispose()
        {
            PickDrawnOrder.OverrideForTests = null;
            PickDrawnOrder.BeginWalk();
            _seam.Dispose();
        }

        private PixelPicker Picker => (PixelPicker)_seam.Game.UO.Animations.GetType()
            .GetField("_picker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_seam.Game.UO.Animations);

        private static ulong Key(ushort body, byte group, byte dir, int frame) =>
            body | ((ulong)(uint)frame << 16) | ((ulong)group << 32) | ((ulong)dir << 40);

        private void SetMask(ushort body, in DynamicSprite s, bool opaque)
        {
            ref readonly AnimFrameEntry f = ref _anims.PackFrames[s.Id];
            int n = f.Sprite.OrigW * f.Sprite.OrigH;
            Picker.Set(Key(body, s.Group, s.Dir, s.Frame), f.Sprite.OrigW, f.Sprite.OrigH, Enumerable.Repeat(opaque ? uint.MaxValue : 0u, n).ToArray());
        }

        // a mobile of the world, mirrored with an AnimationState (MobileEntityLookup finds it), at (100, 100), drawn at (600, 400)
        private (Mobile Mobile, EcsEntity Entity) NewMobile(World world, string name)
        {
            Mobile m = world.GetOrCreateMobile(0x100);
            EcsEntity e = DynamicSpriteTests.MobileCase(world.Ecs.Mirror, name);
            m.X = 100;
            m.Y = 100;
            m.Z = 0;
            m.PriorityZ = 1;
            m.RealScreenPosition = new Point(600, 400);

            return (m, e);
        }

        private DynamicSprite[] Records(EcsEntity e, float depth)
        {
            var extract = new MobileSpriteExtract(_anims);
            extract.BeginSelect();
            extract.Select(e, 600, 400, depth);

            return extract.Selected.ToArray().Where(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW && s.SrcH > 0).ToArray();
        }

        private Point Inside(in DynamicSprite s) => new Point(s.X + _anims.PackFrames[s.Id].Sprite.OrigW / 2, s.Y + s.SrcH / 2);

        [Fact]
        public void Mobile_Drawn_Depth_Is_The_Record_Under_The_Cursor()
        {
            var world = new World();
            (Mobile m, EcsEntity e) = NewMobile(world, "plain");
            float depth = m.CalculateDepthZ();
            DynamicSprite[] records = Records(e, depth);
            Assert.Contains(records, r => r.Depth == MobileSpriteExtract.DepthOf(depth, 1, 0f));
            Assert.Contains(records, r => r.Depth == MobileSpriteExtract.DepthOf(depth, 1, 2f));

            foreach (DynamicSprite s in records)
            {
                Assert.Equal(s.Depth, PickDrawnOrder.DrawnDepth(m, Inside(in s)));
            }

            // nothing under the cursor: the base depth
            Assert.Equal(depth, PickDrawnOrder.DrawnDepth(m, new Point(-5000, -5000)));
        }

        [Fact]
        public void Mobile_Without_A_Mirrored_AnimationState_Takes_The_Base_Depth()
        {
            var world = new World();
            Mobile m = world.GetOrCreateMobile(0x200);
            m.X = 10;
            m.Y = 20;
            m.PriorityZ = 1;
            world.Ecs.Mirror.Remove(0x200);
            Assert.False(MobileEntityLookup.TryGet(m, out _));
            Assert.Equal(m.CalculateDepthZ(), PickDrawnOrder.DrawnDepth(m, Point.Zero));
        }

        // mirrored with an AnimationState (the lookup finds it) but without a component the select reads: the base depth
        [Theory]
        [InlineData("equipment")]
        [InlineData("render")]
        [InlineData("animation")]
        public void Mobile_Entity_Missing_A_Component_Takes_The_Base_Depth(string missing)
        {
            var world = new World();
            (Mobile m, EcsEntity e) = NewMobile(world, "plain");
            float depth = m.CalculateDepthZ();
            DynamicSprite lower = Records(e, depth).First(r => r.Depth == MobileSpriteExtract.DepthOf(depth, 1, 2f));
            Point mouse = Inside(in lower);
            Assert.Equal(lower.Depth, PickDrawnOrder.DrawnDepth(m, mouse));

            switch (missing)
            {
                case "equipment": e.RemoveComponent<EquipmentSlots>(); break;
                case "render": e.RemoveComponent<MobileRenderState>(); break;
                default: e.RemoveComponent<AnimationState>(); break;
            }

            Assert.Equal(depth, PickDrawnOrder.DrawnDepth(m, mouse));
        }

        // a static with height one diagonal ahead: bare keys pick it over the whole mobile; drawn, the lower strip (base + 3)
        // is in front of it and the upper strip (base + 1) behind
        [Fact]
        public void Takes_Mobile_Against_A_Static_Ahead_In_Both_Switch_States()
        {
            var world = new World();
            (Mobile m, EcsEntity e) = NewMobile(world, "plain");
            var ahead = new Static(world) { Graphic = 0x0080, X = 101, Y = 100, Z = 0 };
            ahead.PriorityZ = 1;
            float depth = m.CalculateDepthZ();
            DynamicSprite[] records = Records(e, depth);
            DynamicSprite upper = records.First(r => r.Depth == MobileSpriteExtract.DepthOf(depth, 1, 0f));
            DynamicSprite lower = records.First(r => r.Depth == MobileSpriteExtract.DepthOf(depth, 1, 2f));

            foreach ((DynamicSprite strip, bool staticDrawnFront) in new[] { (upper, true), (lower, false) })
            {
                SelectedObject.TranslatedMousePositionByViewport = Inside(in strip);

                PickDrawnOrder.OverrideForTests = false;
                PickDrawnOrder.BeginWalk();
                Assert.True(PickDrawnOrder.Takes(ahead, m), "switch off: the bare key picks the static ahead");

                PickDrawnOrder.OverrideForTests = true;
                PickDrawnOrder.BeginWalk();
                Assert.Equal(staticDrawnFront, PickDrawnOrder.Takes(ahead, m));
                Assert.Equal(!staticDrawnFront, PickDrawnOrder.Takes(m, ahead));
            }
        }

        [Fact]
        public void Opaque_Pixel_Wins_Over_A_Nearer_Transparent_Record()
        {
            var world = new World();
            (Mobile _, EcsEntity e) = NewMobile(world, "plain");
            DynamicSprite[] records = Records(e, 300f);
            DynamicSprite body = records.First(r => r.Body == HUMAN);
            // another layer over the same rows (the horse's mask), made nearer
            DynamicSprite robe = body;
            robe.Body = HORSE;
            robe.Depth += 5f;
            var pair = new[] { body, robe };
            Point mouse = Inside(in body);

            // no mask: both cover the point, the nearer is taken
            Assert.Equal(robe.Depth, PickDrawnOrder.AtPoint(pair, _anims, mouse, -1f, true));

            SetMask(body.Body, in body, true);
            SetMask(robe.Body, in robe, false);
            Assert.Equal(body.Depth, PickDrawnOrder.AtPoint(pair, _anims, mouse, -1f, true));
        }

        [Fact]
        public void Seated_Records_Are_Hit_By_Their_Sections()
        {
            var world = new World();
            (Mobile m, EcsEntity e) = NewMobile(world, "sitting");
            float depth = m.CalculateDepthZ();
            DynamicSprite[] records = Records(e, depth);
            DynamicSprite seated = records.First(r => (r.Flags & DynamicSpriteFlags.Sitted) != 0);
            ref readonly AnimFrameEntry f = ref _anims.PackFrames[seated.Id];

            Point hit = default, miss = default;
            bool foundHit = false, foundMiss = false;

            for (int y = seated.Y - 2; y < seated.Y + f.Sprite.OrigH + 2; y++)
            {
                var p = new Point(seated.X + f.Sprite.OrigW / 2, y);
                bool any = false;

                for (int section = 0; section < 3; section++)
                {
                    any |= RenderProfileGeometry.TrySeatedPixel(f.Sprite.OrigW, f.Sprite.OrigH, seated.X, seated.Y, seated.Flipped, seated.SitMod,
                        section, new RenderPoint(p.X, p.Y), out _);
                }

                if (any && !foundHit)
                {
                    hit = p;
                    foundHit = true;
                }
                else if (!any && y >= seated.Y && !foundMiss)
                {
                    miss = p;
                    foundMiss = true;
                }
            }

            Assert.True(foundHit, "no section row");
            Assert.Equal(seated.Depth, PickDrawnOrder.AtPoint(new[] { seated }, _anims, hit, -1f, false));
            Assert.Equal(seated.Depth, PickDrawnOrder.DrawnDepth(m, hit));

            // the section's own source pixel decides opacity: an opaque seated layer wins over a nearer transparent one
            DynamicSprite nearer = seated;
            nearer.Body = HORSE;
            nearer.Depth += 5f;
            SetMask(seated.Body, in seated, true);
            SetMask(HORSE, in nearer, false);
            Assert.Equal(seated.Depth, PickDrawnOrder.AtPoint(new[] { seated, nearer }, _anims, hit, -1f, true));

            if (foundMiss)
            {
                // inside the frame box but on no section: not under the cursor
                Assert.Equal(-1f, PickDrawnOrder.AtPoint(new[] { seated }, _anims, miss, -1f, false));
            }
        }

        // two overlapping corpse records: the pixel test names the Corpse.def art (body 200), not the raw body's mask
        [Fact]
        public void Corpse_Pixels_Resolve_Through_Corpse_Def()
        {
            _anims.PackBodies[HUMAN].CorpseBody = HORSE;
            var world = new World();
            (Mobile _, EcsEntity e) = NewMobile(world, "plain");
            DynamicSprite a = Records(e, 300f).First(r => r.Body == HUMAN);
            DynamicSprite b = a;
            a.Flags |= DynamicSpriteFlags.Corpse;
            b.Flags |= DynamicSpriteFlags.Corpse;
            b.Frame = (byte)(a.Frame + 1);
            b.Depth = a.Depth + 2f;
            Point mouse = Inside(in a);

            SetMask(HORSE, in a, true);
            SetMask(HUMAN, in b, true);
            Assert.Equal(a.Depth, PickDrawnOrder.AtPoint(new[] { a, b }, _anims, mouse, -1f, true));
        }

        [Fact]
        public void Item_Depth_Art_Is_Its_Record_And_A_Corpse_Its_Strip_Or_The_Base()
        {
            (ArtLoader arts, GpuSpriteTables _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, _anims);
            ItemSpriteInput art = DynamicSpriteTests.ItemCase("plain");
            Assert.Equal(PickDrawnOrder.ArtDepth(250f), PickDrawnOrder.ItemDepth(extract, in art, true, _anims, 300, 300, 250f, new Point(-5000, -5000)));

            var corpse = new ItemSpriteInput
            {
                Graphic = 0x2006, Amount = HUMAN, AnimGraphic = HUMAN, Layer = 3, AllowedToDraw = true, AlphaHue = 255,
                CorpseSource = new World().GetOrCreateItem(0x40000001)
            };
            Assert.True(extract.Select(in corpse, true, 300, 300, 250f));
            DynamicSprite[] records = extract.Selected.ToArray();
            Assert.NotEmpty(records);

            foreach (DynamicSprite s in records.Where(r => r.Kind == DynamicSpriteKind.Animation && r.SrcH > 0))
            {
                Assert.Equal(s.Depth, PickDrawnOrder.ItemDepth(extract, in corpse, true, _anims, 300, 300, 250f, Inside(in s)));
            }

            Assert.Equal(250f, PickDrawnOrder.ItemDepth(extract, in corpse, true, _anims, 300, 300, 250f, new Point(-5000, -5000)));
        }
    }
}
