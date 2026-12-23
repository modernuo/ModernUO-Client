// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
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

        // What the client still uses of FNA's graphics: the settings of the device, its reset and the back buffer's pixels, and
        // the vertex layouts, which the FNA backend reads. DllMap names ColorWriteChannels only to find FNA's assembly.
        private static readonly string[] Types =
        {
            "GraphicsDevice", "GraphicsAdapter", "GraphicsProfile", "PresentationParameters", "PresentInterval", "SurfaceFormat",
            "DepthFormat", "RenderTargetUsage", "SpriteEffects", "IVertexType", "VertexDeclaration", "VertexElement",
            "VertexElementFormat", "VertexElementUsage", "ColorWriteChannels"
        };

        private static readonly string[] DeviceMembers =
        {
            "get_PresentationParameters", "get_Adapter", "add_DeviceReset", "Reset", "GetBackBufferData"
        };

        // Textures, targets, passes, states and draws go through GfxDevice: one made behind it would leave it with wrong state.
        // Read from the compiled code, so it does not matter what a variable is called. It sees the variant it was built with.
        [Fact]
        public void The_Client_Uses_Of_Fnas_Graphics_Only_The_Devices_Settings()
        {
            var types = new SortedSet<string>(StringComparer.Ordinal);
            var members = new SortedSet<string>(StringComparer.Ordinal);

            foreach (Type inside in new[] { typeof(GameScene), typeof(UltimaBatcher2D) })
            {
                using ModuleDefinition module = ModuleDefinition.ReadModule(inside.Assembly.Location);
                // the backend's own view of a texture or the device
                Assert.DoesNotContain(module.GetTypeReferences(), t => t.FullName.StartsWith("ClassicUO.Graphics.Fna.IFna"));
                types.UnionWith(module.GetTypeReferences().Select(t => t.FullName).Where(n => n.StartsWith(Xna)).Select(n => n.Substring(Xna.Length)));
                members.UnionWith(module.GetMemberReferences().Where(m => m.DeclaringType.GetElementType().FullName == Xna + "GraphicsDevice").Select(m => m.Name));
            }

            Assert.Contains("GraphicsDevice", types);
            Assert.Empty(types.Except(Types));
            Assert.Contains("Reset", members);
            Assert.Empty(members.Except(DeviceMembers));
        }
    }
}
