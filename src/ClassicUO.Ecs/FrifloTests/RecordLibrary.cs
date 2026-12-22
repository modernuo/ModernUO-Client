using System;
using System.Linq;
using ClassicUO.Ecs;
using Friflo.Engine.ECS;

namespace ClassicUO.UnitTests.Ecs
{
    // What tests outside this folder need to know of the library's insides (the replay's static state tripwire).
    internal static class RecordLibrary
    {
        /// <summary>Builds the library's process-wide schemas (TestEnvironment has why).</summary>
        public static void CreateSchemas()
        {
            EcsSchema.Register();
            EntityStore.GetEntitySchema();
        }

        /// <summary>What <c>EcsRead.Slot</c> holds for a component type kept in a plain array.</summary>
        public static int SlotOf(Type component)
        {
            var schema = EntityStore.GetEntitySchema();
            object type = schema.GetType().GetMethods().Single(m => m.Name == "GetComponentType" && m.IsGenericMethod && m.GetParameters().Length == 0)
                .MakeGenericMethod(component).Invoke(schema, null);

            return ((ComponentType)type).StructIndex + 1;
        }

        /// <summary>A default view the library keeps in unused backing slots: enumerating it dereferences null.</summary>
        public static object EmptyView => default(EntityScripts);

        public static bool IsEmptyView(object obj) => obj is EntityScripts scripts && scripts.Equals(default(EntityScripts));
    }
}
