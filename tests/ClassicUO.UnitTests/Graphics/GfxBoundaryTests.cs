// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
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
            string[] xna = module.GetTypeReferences().Select(t => t.FullName).Where(n => n.StartsWith("Microsoft.Xna.")).ToArray();

            Assert.Contains("Microsoft.Xna.Framework.Rectangle", xna);
            Assert.Empty(xna.Except(new[]
            {
                "Microsoft.Xna.Framework.Rectangle", "Microsoft.Xna.Framework.Matrix", "Microsoft.Xna.Framework.Vector2",
                "Microsoft.Xna.Framework.Vector4"
            }));
        }

        // The project also starts SDL and reads and writes pictures with it. What a backend implements stays free of SDL.
        [Fact]
        public void Only_The_Start_And_The_Pictures_Use_Sdl()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(GfxDevice).Assembly.Location);
            string[] users = module.Types.Where(t => Within(t).Any(Sdl)).Select(t => t.Name).Order().ToArray();

            Assert.Equal(new[] { nameof(DecodedImage), nameof(Images), nameof(SdlPlatform) }, users);

            // the members of a type and of those inside it, and what its code names
            static IEnumerable<MemberReference> Within(TypeDefinition type) => type.Fields.Cast<MemberReference>().Concat(type.Methods)
                .Concat(type.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions.Select(i => i.Operand).OfType<MemberReference>()
                    .Concat(m.Body.Variables.Select(v => v.VariableType))))
                .Concat(type.NestedTypes.SelectMany(Within));

            static bool Sdl(MemberReference member) => member.FullName.Contains("SDL3.");
        }
    }
}
