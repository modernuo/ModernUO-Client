// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaTypesTests
    {
        private const string Xna = "Microsoft.Xna.Framework.Graphics.", Manager = "Microsoft.Xna.Framework.GraphicsDeviceManager";

        // What is left of FNA's graphics by module, and nothing in any other: the vertex layouts, which the FNA backend reads,
        // and two enums
        private static readonly Dictionary<string, string[]> Types = new()
        {
            ["cuo"] = new[] { "SpriteEffects" },
            ["ClassicUO.Renderer"] = new[]
            {
                "SurfaceFormat", "SpriteEffects", "IVertexType", "VertexDeclaration", "VertexElement", "VertexElementFormat", "VertexElementUsage"
            }
        };

        // every module of ours next to the tests but the backend itself; also those that use nothing of FNA today
        private static List<ModuleDefinition> Modules()
        {
            var modules = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
                .Where(f => Path.GetFileName(f) is var name && (name == "cuo.dll" || name.StartsWith("ClassicUO.") || name.StartsWith("Uo.")))
                .Where(f => Path.GetFileName(f) is not ("ClassicUO.Graphics.Fna.dll" or "ClassicUO.UnitTests.dll"))
                .Select(ModuleDefinition.ReadModule).ToList();

            // those that reference FNA
            foreach (string name in new[] { "cuo", "ClassicUO.Renderer", "ClassicUO.Graphics", "ClassicUO.IO", "ClassicUO.Utility" })
            {
                Assert.Contains(modules, m => m.Assembly.Name.Name == name);
            }

            return modules;
        }

        // Textures, targets, passes, states and draws go through GfxDevice, the device itself through FnaHost. Read from the
        // compiled code, so it does not matter what a variable is called. It sees the variant it was built with.
        [Fact]
        public void Only_The_Backend_Uses_Fnas_Device()
        {
            foreach (ModuleDefinition module in Modules())
            {
                string name = module.Assembly.Name.Name;
                string[] types = module.GetTypeReferences().Select(t => t.FullName).ToArray();
                string[] graphics = types.Where(t => t.StartsWith(Xna)).Select(t => t.Substring(Xna.Length)).ToArray();

                Assert.Empty(graphics.Except(Types.GetValueOrDefault(name, Array.Empty<string>())).Select(t => $"{name}: {t}"));
                // the backend's own view of a texture or the device
                Assert.DoesNotContain(types, t => t.StartsWith("ClassicUO.Graphics.Fna.IFna"));
                Assert.DoesNotContain("Microsoft.Xna.Framework.FNALoggerEXT", types);
                // calls past FNA, for which an IntPtr is enough
                Assert.DoesNotContain(module.ModuleReferences, r => r.Name.Contains("FNA3D", StringComparison.OrdinalIgnoreCase));
                module.Dispose();
            }
        }

        // The game makes the manager and hands it to the host; phase 2 replaces both. The full name of a member has the types of
        // its signature and its generic arguments in it.
        [Fact]
        public void Only_The_Games_Constructor_Names_The_Device_Manager()
        {
            foreach (ModuleDefinition module in Modules())
            {
                TypeDefinition[] types = module.GetTypes().ToArray();
                string[] users = types.SelectMany(t => t.Methods).Where(Uses).Select(m => m.FullName).ToArray();
                Assert.Equal(module.Assembly.Name.Name == "cuo" ? new[] { "System.Void ClassicUO.GameController::.ctor()" } : Array.Empty<string>(), users);
                Assert.DoesNotContain(types, t => Named(t.BaseType) || t.Interfaces.Any(i => Named(i.InterfaceType)) || t.Fields.Any(Named)
                    || t.Properties.Any(Named) || t.Events.Any(Named));
                module.Dispose();
            }

            static bool Uses(MethodDefinition m) => Named(m) || m.HasBody &&
                (m.Body.Variables.Any(v => Named(v.VariableType)) || m.Body.Instructions.Any(i => i.Operand is MemberReference r && Named(r)));

            static bool Named(MemberReference r) => r?.FullName.Contains(Manager) == true;
        }
    }
}
