// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class BasicTypesTests
    {
        public static TheoryData<Type, int, string> Layouts => new()
        {
            { typeof(Point), 8, "X@0 Y@4" },
            { typeof(Rectangle), 16, "X@0 Y@4 Width@8 Height@12" },
            { typeof(Color), 4, "packedValue@0" },
            { typeof(Vector2), 8, "X@0 Y@4" },
            { typeof(Vector3), 12, "X@0 Y@4 Z@8" },
            { typeof(Vector4), 16, "X@0 Y@4 Z@8 W@12" },
            { typeof(Matrix), 64, "M11@0 M12@4 M13@8 M14@12 M21@16 M22@20 M23@24 M24@28 M31@32 M32@36 M33@40 M34@44 M41@48 M42@52 M43@56 M44@60" },
            { typeof(Quaternion), 16, "X@0 Y@4 Z@8 W@12" },
            { typeof(Plane), 16, "Normal@0 D@12" },
            { typeof(BoundingBox), 24, "Min@0 Max@12" },
            { typeof(BoundingSphere), 16, "Center@0 Radius@12" },
            { typeof(Ray), 24, "Position@0 Direction@12" }
        };

        [Fact]
        public void Types_LiveInOurAssembly()
        {
            Type[] types = Layouts.Select(row => (Type)row[0])
                .Concat(new[] { typeof(MathHelper), typeof(BoundingFrustum), typeof(ContainmentType), typeof(PlaneIntersectionType) })
                .Concat(typeof(Color).GetInterfaces().Where(i => i.Name.StartsWith("IPackedVector")))
                .ToArray();

            Assert.All(types, t => Assert.Equal("Uo.Xna", t.Assembly.GetName().Name));

            // a second definition left in FNA.dll would be another type of the same name
            string[] ours = typeof(Point).Assembly.GetTypes().Where(t => t.Namespace?.StartsWith("Microsoft.Xna.") == true).Select(t => t.FullName).ToArray();
            string[] fnas = typeof(Microsoft.Xna.Framework.Game).Assembly.GetTypes().Select(t => t.FullName).ToArray();
            Assert.Empty(ours.Intersect(fnas));
        }

        // FNA uses internals of the types (Color.packedValue, the int Clamp); nobody else may
        [Fact]
        public void Internals_AreOpenToFnaOnly()
        {
            Assert.Equal(new[] { "FNA" }, typeof(Point).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>().Select(a => a.AssemblyName));
        }

        [Theory]
        [MemberData(nameof(Layouts))]
        public void Layouts_AreUnchanged(Type type, int size, string fields)
        {
            Assert.Equal(size, Marshal.SizeOf(type));
            Assert.Equal(fields, string.Join(" ", type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(f => f.Name + "@" + Marshal.OffsetOf(type, f.Name))));
        }

        [Fact]
        public void Semantics_AreUnchanged()
        {
            // Contains is half open: the left and top edge are inside, the right and bottom edge are not
            var r = new Rectangle(10, 20, 5, 7);
            Assert.True(r.Contains(10, 20));
            Assert.True(r.Contains(new Point(14, 26)));
            Assert.False(r.Contains(15, 20));
            Assert.False(r.Contains(10, 27));
            Assert.True(r.Contains(r));

            // rectangles that only touch do not intersect
            Assert.False(r.Intersects(new Rectangle(15, 20, 5, 7)));
            Assert.True(r.Intersects(new Rectangle(14, 26, 5, 7)));
            Assert.Equal(new Rectangle(14, 26, 1, 1), Rectangle.Intersect(r, new Rectangle(14, 26, 5, 7)));
            Assert.Equal(new Rectangle(0, 0, 0, 0), Rectangle.Intersect(r, new Rectangle(15, 20, 5, 7)));

            // IsEmpty means all four fields are zero, not an empty area
            Assert.True(new Rectangle().IsEmpty);
            Assert.False(new Rectangle(1, 0, 0, 0).IsEmpty);
            Assert.False(new Rectangle(0, 0, 3, 0).IsEmpty);

            // colour times float scales alpha too, and truncates
            Color half = new Color(255, 101, 3, 255) * 0.5f;
            Assert.Equal((127, 50, 1, 127), (half.R, half.G, half.B, half.A));

            // the constructors clamp; R is the low byte
            Assert.Equal(new Color(255, 0, 7, 255), new Color(300, -5, 7));
            Assert.Equal(new Color(0, 255, 0, 255), new Color(-1f, 2f, 0f, 9f));
            Assert.Equal(0x04030201u, new Color(1, 2, 3, 4).PackedValue);
            Assert.Equal(new Color(1, 2, 3, 4), new Color { PackedValue = 0x04030201u });

            Assert.True(float.IsNaN(Vector2.Normalize(Vector2.Zero).X));
            Assert.Equal(new Vector3(0f, 1f, 0f), Vector3.Up);
            Assert.Equal("{X:3 Y:4}", new Point(3, 4).ToString());
        }

        [Fact]
        public void Matrix_ResultsAreBitExact()
        {
            string[] expected = BasicTypesExpected.Lines.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(expected, BasicTypesCalculations.Run());
        }
    }
}
