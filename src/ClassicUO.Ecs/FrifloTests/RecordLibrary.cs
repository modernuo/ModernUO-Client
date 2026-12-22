using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

        /// <summary>The <c>EcsRead.Slot</c> types a session may initialise.</summary>
        public static IEnumerable<Type> ReadSlots()
        {
            Type slot = typeof(EcsRead).GetNestedType("Slot`1", BindingFlags.NonPublic);

            return new[]
            {
                typeof(ClassicUO.Ecs.AnimationTimer), typeof(ClassicUO.Ecs.ContainedIn), typeof(ClassicUO.Ecs.EffectState),
                typeof(ClassicUO.Ecs.EntityName), typeof(ClassicUO.Ecs.EquippedOn), typeof(ClassicUO.Ecs.Facing),
                typeof(ClassicUO.Ecs.Flags), typeof(ClassicUO.Ecs.Graphic), typeof(ClassicUO.Ecs.Hue),
                typeof(ClassicUO.Ecs.ItemData), typeof(ClassicUO.Ecs.MobileClock), typeof(ClassicUO.Ecs.MobileTraits),
                typeof(ClassicUO.Ecs.Position), typeof(ClassicUO.Ecs.Steps)
            }.Select(component => slot.MakeGenericType(component));
        }

        /// <summary>A default view the library keeps in unused backing slots: enumerating it dereferences null.</summary>
        public static object EmptyView => default(EntityScripts);

        public static bool IsEmptyView(object obj) => obj is EntityScripts scripts && scripts.Equals(default(EntityScripts));
    }
}
