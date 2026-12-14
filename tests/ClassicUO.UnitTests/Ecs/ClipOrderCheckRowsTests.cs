// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Uo.Pack;
using Uo.Render;
using Xunit;
using EcsEntity = Friflo.Engine.ECS.Entity;

namespace ClassicUO.UnitTests.Ecs
{
    [CollectionDefinition(nameof(ClipOrderCheckCollection), DisableParallelization = true)]
    public sealed class ClipOrderCheckCollection
    {
    }

    // CUO_CLIP_ORDER_CHECK (ClipOrderCheck.Layer) is handed the rows and adds the mobile extract emitted, so with
    // mobile_strip_order on it checks the near rows' add, not a recomputed StripAdd(i)
    [Collection(nameof(ClipOrderCheckCollection))]
    public class ClipOrderCheckRowsTests
    {
        private const float Base = 812.25f;

        // a seated record is drawn on the rows of its sections (RenderProfileGeometry.TrySeatedPixel: waist, knees, feet)
        private static int SeatedRows(int h, Microsoft.Xna.Framework.Vector3 mod)
        {
            int rows = 0;

            for (int y = 0; y < h; y++)
            {
                for (int section = 0; section < 3; section++)
                {
                    for (int x = -16; x < 64; x++)
                    {
                        if (RenderProfileGeometry.TrySeatedPixel(48, h, 0, 0, false, mod, section, new RenderPoint(x, y), out _))
                        {
                            rows = y + 1;
                        }
                    }
                }
            }

            return rows;
        }

        [Theory]
        [InlineData(false, "equipped")]
        [InlineData(true, "equipped")]
        [InlineData(false, "sitting")]
        [InlineData(true, "sitting")]
        public void Checker_Sees_The_Emitted_Adds(bool stripOrder, string name)
        {
            int nearRows = 0;

            for (int seed = 1; seed <= 8; seed++)
            {
                (AnimationsLoader anims, GpuSpriteTables tables) = DynamicSpriteTests.AnimFixture(seed);
                var extract = new MobileSpriteExtract(anims);
                EcsEntity e = DynamicSpriteTests.MobileCase(new WorldMirror(), name);

                // the drawn records: (rows, depth) of every non-shadow record
                extract.Begin(in tables, 0, 0);
                extract.StripOrderForTests = stripOrder;
                extract.Select(e, 600, 400, Base);
                var drawn = extract.Selected.ToArray()
                    .Where(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW)
                    .Select(s => (s.SrcY, (s.Flags & DynamicSpriteFlags.Sitted) != 0 ? SeatedRows(s.SrcH, s.SitMod) : s.SrcH, s.Depth)).OrderBy(r => r).ToList();

                var seen = new List<(int, int, float)>();
                ClipOrderCheck.LayerForTests = (rows, adds) =>
                {
                    for (int i = 0; i < rows.Length; i++)
                    {
                        seen.Add((rows[i].Y, rows[i].H, MobileSpriteExtract.DepthOf(Base, 1, adds[i])));
                    }
                };
                ClipOrderCheck.Armed = true;

                try
                {
                    extract.Begin(in tables, 0, 0);
                    extract.StripOrderForTests = stripOrder;
                    extract.Emit(e, 600, 400, Base);
                }
                finally
                {
                    ClipOrderCheck.Armed = false;
                    ClipOrderCheck.LayerForTests = null;
                }

                Assert.NotEmpty(drawn);
                Assert.Equal(drawn, seen.OrderBy(r => r).ToList());
                nearRows += seen.Count(r => r.Item3 == Base + 1f + MobileStripOrder.NearAdd);
            }

            if (stripOrder && name != "sitting")
            {
                Assert.True(nearRows > 0, "no near rows: the fixture does not exercise mobile_strip_order");
            }
            else
            {
                Assert.Equal(0, nearRows);
            }
        }
    }
}
#endif
