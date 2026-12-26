// SPDX-License-Identifier: BSD-2-Clause

using System.Linq;
using ClassicUO.Graphics;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class GfxBoundaryTests
    {
        // Our interface may use the math types of src/Uo.Xna and nothing else of the XNA names: not in a signature, not in a method body.
        [Fact]
        public void The_Interface_Uses_Only_The_Math_Types_Of_Xna()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(GfxDevice).Assembly.Location);
            Assert.DoesNotContain(module.GetTypeReferences(), t => t.FullName.StartsWith("SDL"));
            string[] xna = module.GetTypeReferences().Select(t => t.FullName).Where(n => n.StartsWith("Microsoft.Xna.")).ToArray();

            Assert.Contains("Microsoft.Xna.Framework.Rectangle", xna);
            Assert.Empty(xna.Except(new[]
            {
                "Microsoft.Xna.Framework.Rectangle", "Microsoft.Xna.Framework.Matrix", "Microsoft.Xna.Framework.Vector2",
                "Microsoft.Xna.Framework.Vector4"
            }));
        }
    }
}
