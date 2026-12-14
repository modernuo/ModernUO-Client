// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;
using EcsEntity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [CollectionDefinition(nameof(PickDrawnOrderCollection), DisableParallelization = true)]
    public sealed class PickDrawnOrderCollection
    {
    }

    // pick_drawn_order (PickDrawnOrder): of two objects under the cursor the one drawn in front is picked, by the drawn depth
    // at the cursor instead of the bare base key
    [Collection(nameof(PickDrawnOrderCollection))]
    public class PickDrawnOrderTests
    {
        private static Static NewStatic(World world, ushort x, ushort y, sbyte z, short priorityZ)
        {
            var s = new Static(world) { Graphic = 0x0080, X = x, Y = y, Z = z };
            s.PriorityZ = priorityZ;

            return s;
        }

        // a mobile on (100, 100, 0) and a static with height one diagonal ahead on (101, 100, 0): bare keys order the static
        // over the mobile, but the mobile's lower strip (base + 3) draws over the static (its base + 0.5) and its upper strip
        // (base + 1) under it
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Mobile_Lower_Strip_Over_A_Static_Ahead_Is_Picked(bool stripOrder)
        {
            var world = new World();
            // Chunk.AddGameObject: a mobile's PriorityZ is z + 1, a static with height z + 1
            Static ahead = NewStatic(world, 101, 100, 0, 1);
            float mobileBase = 200 + (127 + 1) * 0.01f;
            float staticDrawn = PickDrawnOrder.DrawnDepth(ahead, Point.Zero);
            Assert.Equal(PickDrawnOrder.ArtDepth(ahead.CalculateDepthZ()), staticDrawn);
            Assert.True(ahead.CalculateDepthZ() >= mobileBase, "bare keys: the static is picked over the mobile");

            int lowerChecked = 0, upperChecked = 0;

            for (int seed = 1; seed <= 8; seed++)
            {
                (AnimationsLoader anims, GpuSpriteTables tables) = DynamicSpriteTests.AnimFixture(seed);
                var extract = new MobileSpriteExtract(anims);
                EcsEntity e = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
                extract.Begin(in tables, 0, 0);
                extract.StripOrderForTests = stripOrder;
                extract.Select(e, 600, 400, mobileBase);
                DynamicSprite[] records = extract.Selected.ToArray();

                foreach (DynamicSprite s in records.Where(r => (int)r.Hue.Y != ShaderHueTranslator.SHADER_SHADOW && r.SrcH > 0))
                {
                    int w = anims.PackFrames[s.Id].Sprite.OrigW;
                    var mouse = new Point(s.X + w / 2, s.Y + s.SrcH / 2);
                    float mobileDrawn = PickDrawnOrder.AtPoint(records, anims, mouse, -1f, false);
                    Assert.Equal(s.Depth, mobileDrawn);

                    // the static is later in the walk: it takes the selection only when drawn at least as near
                    bool staticTakes = staticDrawn >= mobileDrawn;
                    bool drawnFront = s.Depth <= staticDrawn;
                    Assert.Equal(drawnFront, staticTakes);

                    if (s.Depth == MobileSpriteExtract.DepthOf(mobileBase, 1, 0f))
                    {
                        upperChecked++;
                        Assert.True(staticTakes, "the upper strip draws under the static ahead");
                    }
                    else
                    {
                        lowerChecked++;
                        Assert.False(staticTakes, $"strip at {s.Depth} draws over the static ahead at {staticDrawn}");
                    }
                }
            }

            Assert.True(lowerChecked > 0 && upperChecked > 0, "the fixture does not exercise both strips");
        }

        [Fact]
        public void AtPoint_Falls_Back_When_No_Record_Is_Under_The_Point()
        {
            (AnimationsLoader anims, GpuSpriteTables tables) = DynamicSpriteTests.AnimFixture(1);
            var extract = new MobileSpriteExtract(anims);
            EcsEntity e = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
            extract.Begin(in tables, 0, 0);
            extract.Select(e, 600, 400, 300f);
            DynamicSprite[] records = extract.Selected.ToArray();

            Assert.Equal(-7f, PickDrawnOrder.AtPoint(System.ReadOnlySpan<DynamicSprite>.Empty, anims, Point.Zero, -7f, false));
            // far from every record: the fallback (the base depth), not the nearest record
            Assert.Equal(-7f, PickDrawnOrder.AtPoint(records, anims, new Point(-5000, -5000), -7f, false));
        }

        // a transparent custom-house piece draws 0.01 under a static on its tile with the same base key (MultiView.Draw), but
        // later in the walk the bare key picked it
        [Fact]
        public void Transparent_House_Piece_Behind_A_Static_On_Its_Tile()
        {
            var world = new World();
            Static st = NewStatic(world, 50, 60, 5, 6);
            var piece = new Multi(world) { Graphic = 0x0090, X = 50, Y = 60, Z = 5, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT };
            piece.PriorityZ = 6;
            Assert.Equal(st.CalculateDepthZ(), piece.CalculateDepthZ());
            Assert.True(PickDrawnOrder.DrawnDepth(piece, Point.Zero) < PickDrawnOrder.DrawnDepth(st, Point.Zero));

            try
            {
                PickDrawnOrder.OverrideForTests = false;
                Assert.True(PickDrawnOrder.Takes(piece, st), "switch off: the bare key keeps the walk's later object");
                Assert.True(PickDrawnOrder.Takes(st, piece));

                PickDrawnOrder.OverrideForTests = true;
                PickDrawnOrder.BeginWalk();
                Assert.False(PickDrawnOrder.Takes(piece, st), "switch on: the static drawn in front stays picked");
                Assert.True(PickDrawnOrder.Takes(st, piece));

                // an opaque piece ties with the static: the walk's later object, both ways
                piece.State = 0;
                Assert.True(PickDrawnOrder.Takes(piece, st));
                Assert.True(PickDrawnOrder.Takes(st, piece));
            }
            finally
            {
                PickDrawnOrder.OverrideForTests = null;
                PickDrawnOrder.BeginWalk();
            }
        }

        // the walk's winner keeps its drawn depth for one walk and one cursor position: a piece that turned opaque since is
        // compared by its new depth after BeginWalk or a cursor move
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Winner_Depth_Is_Forgotten_Across_Walks_And_Cursor_Moves(bool byWalk)
        {
            var world = new World();
            Static behind = NewStatic(world, 49, 60, 5, 6);
            var winner = new Multi(world) { Graphic = 0x0090, X = 50, Y = 60, Z = 5, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT };
            winner.PriorityZ = 6;
            var later = new Multi(world) { Graphic = 0x0091, X = 50, Y = 60, Z = 5, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT };
            later.PriorityZ = 6;

            try
            {
                PickDrawnOrder.OverrideForTests = true;
                SelectedObject.TranslatedMousePositionByViewport = new Point(10, 10);
                PickDrawnOrder.BeginWalk();
                Assert.True(PickDrawnOrder.Takes(winner, behind));
                // within the walk and at the same cursor, the kept depth (transparent, base + 0.49) still stands
                winner.State = 0;
                Assert.True(PickDrawnOrder.Takes(later, winner), "the kept depth is used within one walk");

                winner.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT;
                PickDrawnOrder.BeginWalk();
                Assert.True(PickDrawnOrder.Takes(winner, behind));
                winner.State = 0;

                if (byWalk)
                {
                    PickDrawnOrder.BeginWalk();
                }
                else
                {
                    SelectedObject.TranslatedMousePositionByViewport = new Point(11, 10);
                }

                // the opaque piece (base + 0.5) is now in front of the transparent one (base + 0.49)
                Assert.False(PickDrawnOrder.Takes(later, winner));
            }
            finally
            {
                PickDrawnOrder.OverrideForTests = null;
                PickDrawnOrder.BeginWalk();
                SelectedObject.TranslatedMousePositionByViewport = Point.Zero;
            }
        }

        // GameScene starts every walk with BeginWalk, so a winner never outlives its walk
        [Fact]
        public void GameScene_Fill_Begins_The_Pick_Walk()
        {
            string root = WriteSiteScanner.FindRepoRoot();
            string code = File.ReadAllText(Path.Combine(root, "src", "ClassicUO.Client", "Game", "Scenes", "GameScene.cs"));
            int start = code.IndexOf("private void FillGameObjectListCore<", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = code.IndexOf("if (!_world.InGame)", start, StringComparison.Ordinal);
            Assert.True(end > start);
            Assert.Contains("PickDrawnOrder.BeginWalk();", code.Substring(start, end - start));
        }
    }
}
