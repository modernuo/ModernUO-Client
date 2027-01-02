using MUOC.Renderer;
using FluentAssertions;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace MUOC.UnitTests.Renderer
{
    // B8, the UI render cache: a kept UI target is reused only when the new recording equals the last one drawn.
    public class RecordedPassTests
    {
        private static readonly object TexA = new(), TexB = new();

        private static RecordedSegment Segment(int start, int count) => new()
        {
            Start = start,
            Count = count,
            Scissor = new Rectangle(0, 0, 1280, 720),
            Transform = Matrix.Identity,
            Viewport = new Rectangle(0, 0, 1280, 720),
            Brightlight = float.NaN,
            CircleRadius = float.NaN,
            AfterBegin = true
        };

        private static UltimaBatcher2D.PositionNormalTextureColor4[] Vertices(int n)
        {
            var v = new UltimaBatcher2D.PositionNormalTextureColor4[n];

            for (int i = 0; i < n; i++)
            {
                v[i].Position0 = new Vector3(i * 10, 5, 0);
                v[i].Position1 = new Vector3(i * 10 + 8, 5, 0);
                v[i].Position2 = new Vector3(i * 10, 13, 0);
                v[i].Position3 = new Vector3(i * 10 + 8, 13, 0);
                v[i].Hue0 = v[i].Hue1 = v[i].Hue2 = v[i].Hue3 = new Vector3(0, 0, 1);
            }

            return v;
        }

        private static bool Equal(List<RecordedSegment> sa, List<RecordedSegment> sb, UltimaBatcher2D.PositionNormalTextureColor4[] va,
            UltimaBatcher2D.PositionNormalTextureColor4[] vb, object[] ta, object[] tb)
            => RecordedPass.RecordingsEqual<object>(sa, sb, va, vb, ta, tb);

        [Fact]
        public void IdenticalRecordings_AreEqual()
        {
            var s = new List<RecordedSegment> { Segment(0, 2), Segment(2, 1) };
            Equal(s, s.ToList(), Vertices(3), Vertices(3), new[] { TexA, TexA, TexB }, new[] { TexA, TexA, TexB }).Should().BeTrue();
        }

        [Fact]
        public void OneVertexValue_Differs()
        {
            var s = new List<RecordedSegment> { Segment(0, 3) };
            var b = Vertices(3);
            b[2].Hue3.Z = 0.5f; // the last float of the last sprite
            Equal(s, s, Vertices(3), b, new[] { TexA, TexA, TexA }, new[] { TexA, TexA, TexA }).Should().BeFalse();
        }

        [Fact]
        public void NegativeZero_CountsAsChanged()
        {
            var s = new List<RecordedSegment> { Segment(0, 1) };
            var a = Vertices(1);
            var b = Vertices(1);
            a[0].Normal0.X = 0f;
            b[0].Normal0.X = -0f;
            Equal(s, s, a, b, new[] { TexA }, new[] { TexA }).Should().BeFalse("bytes are compared: a needless redraw is safe");
        }

        [Fact]
        public void TextureReference_Differs()
        {
            var s = new List<RecordedSegment> { Segment(0, 2) };
            Equal(s, s, Vertices(2), Vertices(2), new[] { TexA, TexA }, new[] { TexA, TexB }).Should().BeFalse();
        }

        [Fact]
        public void SpriteCount_Differs()
        {
            var s = new List<RecordedSegment> { Segment(0, 2) };
            Equal(s, s, Vertices(2), Vertices(3), new[] { TexA, TexA }, new[] { TexA, TexA, TexA }).Should().BeFalse();
        }

        public static IEnumerable<object[]> StateChanges()
        {
            yield return new object[] { "split", (Func<RecordedSegment, RecordedSegment>)(s => { s.Count = 1; return s; }) };
            yield return new object[] { "blend", (Func<RecordedSegment, RecordedSegment>)(s => { s.Blend = MUOC.Graphics.GfxBlend.Additive; return s; }) };
            yield return new object[] { "scissor on", (Func<RecordedSegment, RecordedSegment>)(s => { s.ScissorEnabled = true; return s; }) };
            yield return new object[] { "scissor rect", (Func<RecordedSegment, RecordedSegment>)(s => { s.Scissor = new Rectangle(10, 10, 100, 100); return s; }) };
            yield return new object[] { "transform", (Func<RecordedSegment, RecordedSegment>)(s => { s.Transform = Matrix.CreateScale(1.5f); return s; }) };
            yield return new object[] { "viewport size", (Func<RecordedSegment, RecordedSegment>)(s => { s.Viewport.Width = 1920; return s; }) };
            yield return new object[] { "viewport origin", (Func<RecordedSegment, RecordedSegment>)(s => { s.Viewport.X = 10; return s; }) };
            yield return new object[] { "stencil reference", (Func<RecordedSegment, RecordedSegment>)(s => { s.StencilRef = 1; return s; }) };
            yield return new object[] { "brightlight", (Func<RecordedSegment, RecordedSegment>)(s => { s.Brightlight = 1.5f; return s; }) };
            yield return new object[] { "transparency circle", (Func<RecordedSegment, RecordedSegment>)(s => { s.CircleRadius = 64; return s; }) };
            yield return new object[] { "transparency circle's centre", (Func<RecordedSegment, RecordedSegment>)(s => { s.CircleCentre = new Vector2(3, 4); return s; }) };
            yield return new object[] { "effect apply", (Func<RecordedSegment, RecordedSegment>)(s => { s.AfterBegin = false; return s; }) };
        }

        [Theory]
        [MemberData(nameof(StateChanges))]
        public void SegmentState_Differs(string what, Func<RecordedSegment, RecordedSegment> change)
        {
            var a = new List<RecordedSegment> { Segment(0, 2) };
            var b = new List<RecordedSegment> { change(Segment(0, 2)) };
            Equal(a, b, Vertices(2), Vertices(2), new[] { TexA, TexA }, new[] { TexA, TexA }).Should().BeFalse(what);
        }

        [Fact]
        public void NewPass_IsInvalid()
        {
            var pass = new RecordedPass();
            pass.IsValid.Should().BeFalse("the first frame after creation always draws");
        }
    }

    // B8: a stage's outcome (GameController.UiCacheState.Resolve)
    public class UiCacheResolveTests
    {
        private static RecordingResult Resolve(RecordingResult r, bool env, int before, int after)
            => MUOC.GameController.UiCacheState.Resolve(r, env, before, after);

        [Fact]
        public void SameRecording_NothingElseChanged_IsKept()
            => Resolve(RecordingResult.Same, true, 7, 7).Should().Be(RecordingResult.Same);

        [Fact]
        public void SameRecording_TextureUploadedWhileDrawing_IsRedrawn()
            // the minimap rewrites its atlas slot during its draw: same texture, UVs and vertices (Codex audit P2)
            => Resolve(RecordingResult.Same, true, 7, 8).Should().Be(RecordingResult.Changed);

        [Fact]
        public void SameRecording_EnvironmentChanged_IsRedrawn()
            => Resolve(RecordingResult.Same, false, 7, 7).Should().Be(RecordingResult.Changed);

        [Theory]
        [InlineData(RecordingResult.Changed)]
        [InlineData(RecordingResult.Aborted)]
        public void OtherResults_PassThrough(RecordingResult r)
            => Resolve(r, true, 7, 8).Should().Be(r);
    }

    // B8 compares recorded draws by texture reference, so every texture upload must bump TextureUploads (a texture changed in
    // place, like the minimap's atlas slot, would otherwise leave a stale cached UI).
    public class TextureUploadSitesTests
    {
        // in the compiled code, so whatever the receiver is called
        [Fact]
        public void EveryTextureUpload_BumpsTheEpoch()
        {
            var missing = new List<string>();
            int sites = 0;

            foreach (System.Reflection.Assembly assembly in new[] { typeof(MUOC.GameController).Assembly, typeof(UltimaBatcher2D).Assembly,
                         typeof(MUOC.Assets.UOFileManager).Assembly, typeof(MUOC.Utility.Logging.Log).Assembly })
            {
                using ModuleDefinition module = ModuleDefinition.ReadModule(assembly.Location);

                foreach (MethodDefinition method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
                {
                    List<MethodReference> calls = method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToList();

                    for (int i = 0; i < calls.Count; i++)
                    {
                        if (!IsUpload(calls[i]))
                        {
                            continue;
                        }

                        sites++;

                        if (!calls.Skip(i + 1).Any(c => c.Name == nameof(TextureUploads.Changed) && c.DeclaringType.Name == nameof(TextureUploads)))
                        {
                            missing.Add(method.FullName);
                        }
                    }
                }
            }

            sites.Should().BeGreaterThan(5, "the scan must find the known upload sites");
            missing.Should().BeEmpty();
        }

        private static bool IsUpload(MethodReference call) =>
            call.DeclaringType.Name == nameof(MUOC.Graphics.GfxDevice) && call.Name == nameof(MUOC.Graphics.GfxDevice.Update) ||
            call.DeclaringType.Name is "Texture2D" or "RenderTarget2D" && call.Name.StartsWith("SetData", StringComparison.Ordinal);
    }
}
