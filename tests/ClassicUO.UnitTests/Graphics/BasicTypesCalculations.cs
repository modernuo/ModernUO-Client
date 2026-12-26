// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// What <see cref="BasicTypesExpected"/> was recorded with: one line of result bits per calculation. Only operations
    /// that IEEE 754 defines to the last bit (+ - * / and the square root); sine and tangent differ between the systems'
    /// maths libraries, so nothing here calls them.
    /// </summary>
    internal static class BasicTypesCalculations
    {
        internal static List<string> Run()
        {
            var lines = new List<string>();

            void F(string name, params float[] values) => lines.Add(name + ": " + string.Join(" ", Array.ConvertAll(values, Bits)));
            void M(string name, Matrix m) => F(name, m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            void V2(string name, Vector2 v) => F(name, v.X, v.Y);
            void V3(string name, Vector3 v) => F(name, v.X, v.Y, v.Z);
            void V4(string name, Vector4 v) => F(name, v.X, v.Y, v.Z, v.W);
            void Q(string name, Quaternion q) => F(name, q.X, q.Y, q.Z, q.W);
            void C(string name, Color c) => lines.Add(name + ": " + c.PackedValue.ToString("x8", CultureInfo.InvariantCulture));

            var a = new Matrix(1.1f, -0.7f, 0.3f, 0.01f, 0.2f, 1.9f, -0.6f, 0.03f, -0.9f, 0.4f, 2.3f, -0.02f, 13.7f, -22.1f, 5.3f, 1.3f);
            var b = new Matrix(0.3f, 1.7f, -2.1f, 0.9f, 3.3f, -0.1f, 0.7f, 1.1f, -1.3f, 2.9f, 0.6f, -0.4f, 7.1f, 0.33f, -8.9f, 0.77f);
            var u2 = new Vector2(3.7f, -1.3f);
            var w2 = new Vector2(-0.9f, 12.1f);
            var u3 = new Vector3(3.7f, -1.3f, 0.7f);
            var w3 = new Vector3(-0.9f, 12.1f, 5.3f);
            var u4 = new Vector4(3.7f, -1.3f, 0.7f, 1.9f);
            var w4 = new Vector4(-0.9f, 12.1f, 5.3f, -0.1f);
            Quaternion p = Quaternion.Normalize(new Quaternion(0.1f, -0.7f, 0.3f, 0.9f));
            Quaternion r = Quaternion.Normalize(new Quaternion(-0.6f, 0.2f, 0.8f, 0.4f));

            // the client's own: the batcher's projection and the camera (origin, scale, offset, and the way back)
            Matrix ortho = Matrix.CreateOrthographicOffCenter(0f, 1366f, 767f, 0f, short.MinValue, short.MaxValue);
            Matrix camera = Matrix.CreateTranslation(-683.5f, -383.25f, 0f) * Matrix.CreateScale(1f / 1.7f, 1f / 1.7f, 1f) * Matrix.CreateTranslation(683f, 383f, 0f);
            M("Ortho", ortho);
            M("Camera", camera);
            M("Camera.Invert", Matrix.Invert(camera));
            M("Camera*Ortho", camera * ortho);
            V2("Camera.Transform", Vector2.Transform(new Vector2(411f, 97f), camera));
            V2("Camera.Back", Vector2.Transform(new Vector2(411f, 97f), Matrix.Invert(camera)));

            M("Multiply", a * b);
            Matrix.Multiply(ref b, ref a, out Matrix product);
            M("Multiply.Ref", product);
            M("MultiplyScalar", a * 0.37f);
            M("Add", a + b);
            M("Subtract", a - b);
            M("Divide", a / b);
            M("DivideScalar", a / 0.37f);
            M("Negate", -a);
            M("Invert", Matrix.Invert(a));
            M("Invert.B", Matrix.Invert(b));
            F("Determinant", a.Determinant(), b.Determinant());
            M("Transpose", Matrix.Transpose(a));
            M("Lerp", Matrix.Lerp(a, b, 0.37f));
            M("Orthographic", Matrix.CreateOrthographic(1366f, 767f, 0.1f, 97.3f));
            M("Perspective", Matrix.CreatePerspective(4f, 3f, 0.1f, 97.3f));
            M("PerspectiveOffCenter", Matrix.CreatePerspectiveOffCenter(-1.1f, 2.3f, -0.7f, 1.9f, 0.1f, 97.3f));
            M("LookAt", Matrix.CreateLookAt(u3, w3, Vector3.Up));
            M("World", Matrix.CreateWorld(u3, w3, Vector3.Up));
            M("FromQuaternion", Matrix.CreateFromQuaternion(p));
            M("TransformByQuaternion", Matrix.Transform(a, p));
            M("Billboard", Matrix.CreateBillboard(u3, w3, Vector3.Up, null));
            M("Shadow", Matrix.CreateShadow(w3, new Plane(0.1f, 0.9f, -0.3f, 4.7f)));
            M("Reflection", Matrix.CreateReflection(new Plane(0.1f, 0.9f, -0.3f, 4.7f)));
            Matrix parts = Matrix.CreateScale(1.7f, 0.6f, 2.9f) * Matrix.CreateFromQuaternion(p) * Matrix.CreateTranslation(w3);
            lines.Add("Decompose: " + parts.Decompose(out Vector3 scale, out Quaternion rotation, out Vector3 translation));
            V3("Decompose.Scale", scale);
            Q("Decompose.Rotation", rotation);
            V3("Decompose.Translation", translation);

            V2("Vector2.Transform", Vector2.Transform(u2, a));
            V2("Vector2.TransformNormal", Vector2.TransformNormal(u2, a));
            V2("Vector2.TransformQuaternion", Vector2.Transform(u2, p));
            V2("Vector2.Normalize", Vector2.Normalize(u2));
            V2("Vector2.NormalizeZero", Vector2.Normalize(Vector2.Zero));
            V2("Vector2.Lerp", Vector2.Lerp(u2, w2, 0.37f));
            V2("Vector2.Reflect", Vector2.Reflect(u2, w2));
            V2("Vector2.Hermite", Vector2.Hermite(u2, w2, w2, u2, 0.37f));
            V2("Vector2.CatmullRom", Vector2.CatmullRom(u2, w2, w2 * 3f, u2 / 7f, 0.37f));
            V2("Vector2.SmoothStep", Vector2.SmoothStep(u2, w2, 0.37f));
            V2("Vector2.Barycentric", Vector2.Barycentric(u2, w2, u2 * w2, 0.37f, 0.11f));
            F("Vector2.Scalars", u2.Length(), u2.LengthSquared(), Vector2.Distance(u2, w2), Vector2.DistanceSquared(u2, w2), Vector2.Dot(u2, w2));

            V3("Vector3.Transform", Vector3.Transform(u3, a));
            V3("Vector3.TransformNormal", Vector3.TransformNormal(u3, a));
            V3("Vector3.TransformQuaternion", Vector3.Transform(u3, p));
            V3("Vector3.Cross", Vector3.Cross(u3, w3));
            V3("Vector3.Normalize", Vector3.Normalize(u3));
            V3("Vector3.NormalizeZero", Vector3.Normalize(Vector3.Zero));
            V3("Vector3.Lerp", Vector3.Lerp(u3, w3, 0.37f));
            V3("Vector3.Reflect", Vector3.Reflect(u3, w3));
            V3("Vector3.Hermite", Vector3.Hermite(u3, w3, w3, u3, 0.37f));
            V3("Vector3.Divide", u3 / w3);
            F("Vector3.Scalars", u3.Length(), u3.LengthSquared(), Vector3.Distance(u3, w3), Vector3.DistanceSquared(u3, w3), Vector3.Dot(u3, w3));

            // the land normals (Land.cs) use the ref overloads
            Vector3.Cross(ref u3, ref w3, out Vector3 cross);
            Vector3.Add(ref cross, ref w3, out Vector3 sum);
            Vector3.Normalize(ref sum, out Vector3 normal);
            V3("Vector3.LandNormal", normal);

            V4("Vector4.Transform", Vector4.Transform(u4, a));
            V4("Vector4.TransformQuaternion", Vector4.Transform(u4, p));
            V4("Vector4.Normalize", Vector4.Normalize(u4));
            V4("Vector4.Lerp", Vector4.Lerp(u4, w4, 0.37f));
            V4("Vector4.Divide", u4 / 0.37f);
            F("Vector4.Scalars", u4.Length(), u4.LengthSquared(), Vector4.Distance(u4, w4), Vector4.Dot(u4, w4));

            Q("Quaternion.Normalize", p);
            Q("Quaternion.Multiply", p * r);
            Q("Quaternion.Concatenate", Quaternion.Concatenate(p, r));
            Q("Quaternion.Divide", p / r);
            Q("Quaternion.Inverse", Quaternion.Inverse(new Quaternion(0.1f, -0.7f, 0.3f, 0.9f)));
            Q("Quaternion.Lerp", Quaternion.Lerp(p, r, 0.37f));
            Q("Quaternion.FromMatrix", Quaternion.CreateFromRotationMatrix(Matrix.CreateFromQuaternion(r)));

            var plane = new Plane(u3, w3, new Vector3(4.1f, 0.3f, -7.7f));
            F("Plane.Points", plane.Normal.X, plane.Normal.Y, plane.Normal.Z, plane.D);
            Plane moved = Plane.Transform(plane, p);
            F("Plane.Transform", moved.Normal.X, moved.Normal.Y, moved.Normal.Z, moved.D);
            var frustum = new BoundingFrustum(Matrix.CreateLookAt(u3, w3, Vector3.Up) * Matrix.CreatePerspective(4f, 3f, 0.1f, 97.3f));
            Vector3[] corners = frustum.GetCorners();

            for (int i = 0; i < corners.Length; i++)
            {
                V3("Frustum.Corner" + i.ToString(CultureInfo.InvariantCulture), corners[i]);
            }

            BoundingSphere sphere = BoundingSphere.CreateFromPoints(corners);
            F("Sphere", sphere.Center.X, sphere.Center.Y, sphere.Center.Z, sphere.Radius);
            BoundingBox box = BoundingBox.CreateFromPoints(corners);
            F("Box", box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
            F("Ray.Box", new Ray(u3, Vector3.Normalize(w3)).Intersects(box) ?? -1f);

            F("MathHelper.Angles", MathHelper.ToRadians(33.7f), MathHelper.ToDegrees(1.37f), MathHelper.WrapAngle(17.3f), MathHelper.WrapAngle(-17.3f));
            F("MathHelper.Curves", MathHelper.Lerp(3.7f, -1.3f, 0.37f), MathHelper.SmoothStep(3.7f, -1.3f, 0.37f), MathHelper.Hermite(3.7f, 0.9f, -1.3f, 0.3f, 0.37f),
                MathHelper.CatmullRom(3.7f, 0.9f, -1.3f, 0.3f, 0.37f), MathHelper.Barycentric(3.7f, 0.9f, -1.3f, 0.3f, 0.37f));

            C("Color.Floats", new Color(0.1f, 0.5f, 0.77f, 0.999f));
            C("Color.Vector4", new Color(new Vector4(0.1f, 1.5f, -0.77f, 0.3f)));
            C("Color.Times", new Color(201, 77, 13, 255) * 0.37f);
            C("Color.Lerp", Color.Lerp(Color.CornflowerBlue, Color.DarkOrange, 0.37f));
            C("Color.Premultiplied", Color.FromNonPremultiplied(201, 77, 13, 99));
            C("Color.PremultipliedVector", Color.FromNonPremultiplied(new Vector4(0.9f, 0.3f, 0.77f, 0.41f)));
            V4("Color.ToVector4", new Color(201, 77, 13, 99).ToVector4());

            return lines;
        }

        // the sign and payload of a computed NaN differ between processors
        private static string Bits(float value) => float.IsNaN(value) ? "nan" : BitConverter.SingleToInt32Bits(value).ToString("x8", CultureInfo.InvariantCulture);
    }
}
