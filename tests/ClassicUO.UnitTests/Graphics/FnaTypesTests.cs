// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaTypesTests
    {
        private const string Xna = "Microsoft.Xna.Framework.Graphics.";

        // What the client still uses of FNA's graphics: the vertex layouts, which the FNA backend reads, and two enums
        private static readonly string[] Types =
        {
            "SurfaceFormat", "SpriteEffects", "IVertexType", "VertexDeclaration", "VertexElement", "VertexElementFormat", "VertexElementUsage"
        };

        // Textures, targets, passes, states and draws go through GfxDevice, the device itself through FnaHost. Read from the
        // compiled code, so it does not matter what a variable is called. It sees the variant it was built with.
        [Fact]
        public void The_Client_Does_Not_Use_Fnas_Device()
        {
            foreach (Type inside in new[] { typeof(GameScene), typeof(UltimaBatcher2D) })
            {
                using ModuleDefinition module = ModuleDefinition.ReadModule(inside.Assembly.Location);
                string[] types = module.GetTypeReferences().Select(t => t.FullName).ToArray();
                // the backend's own view of a texture or the device
                Assert.DoesNotContain(types, t => t.StartsWith("ClassicUO.Graphics.Fna.IFna"));
                string[] graphics = types.Where(t => t.StartsWith(Xna)).Select(t => t.Substring(Xna.Length)).ToArray();
                Assert.Contains("SpriteEffects", graphics);
                Assert.Empty(graphics.Except(Types));
                Assert.DoesNotContain("Microsoft.Xna.Framework.FNALoggerEXT", types);
            }
        }

        // The game makes the manager and hands it to the host; phase 2 replaces both.
        [Fact]
        public void Only_The_Games_Constructor_Names_The_Device_Manager()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(GameScene).Assembly.Location);
            string[] users = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && m.Body.Instructions.Any(i =>
                    i.Operand is MemberReference r && (Named(r) || Named(r.DeclaringType)))).Select(m => m.FullName).ToArray();

            Assert.Equal(new[] { "System.Void ClassicUO.GameController::.ctor()" }, users);
            Assert.DoesNotContain(module.GetTypes().SelectMany(t => t.Fields), f => Named(f.FieldType));

            static bool Named(MemberReference r) => r?.FullName == "Microsoft.Xna.Framework.GraphicsDeviceManager";
        }
    }
}
