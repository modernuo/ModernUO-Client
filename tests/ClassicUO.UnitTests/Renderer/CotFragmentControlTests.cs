#if CUO_DEVTOOLS
using System;
using System.Reflection;
using ClassicUO.Game.Scenes;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class CotFragmentControlTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type CheckType = typeof(GameScene).GetNestedType("CotShadowCheck", BindingFlags.NonPublic)!;

    [Fact]
    public void TriageFloatBoundaryDoesNotClaimExteriorOwnership()
    {
        float centre = 951.2f, anchor = centre + 80f;
        Assert.Equal(79.99993896484375, (double)(anchor - centre));
        Assert.Equal(254, (int)(MathF.Pow((anchor - centre) / 80f, 3) * 255));
        var f = new Fixture(centre, 80);
        f.Read();
        Assert.Equal(0, f.Counts.Fragment);
    }

    [Theory]
    [InlineData(951.2f, 80f)]
    [InlineData(-951.2f, 80f)]
    [InlineData(0f, .1f)]
    [InlineData(8192.3f, 240f)]
    public void ControlsBracketRadiusWithRepresentableMargins(float centre, float radius)
    {
        var f = new Fixture(centre, radius);
        Assert.Equal(42, f.Count);
        for (int kind = 0; kind < 3; kind++)
        for (int pass = 0; pass < 2; pass++)
        {
            int first = (kind * 2 + pass) * 7;
            double inside = (double)f.Inputs[first + 4].AnchorX - centre;
            double outside = (double)f.Inputs[first + 5].AnchorX - centre;
            Assert.InRange(inside / radius, .85, .9);
            Assert.InRange(outside / radius, 1.1, 1.15);
        }
        f.Read();
        Assert.Equal(0, f.Counts.Fragment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundaryEnvelopeAllowsEitherComplementaryPassOwner(bool exterior)
    {
        var f = new Fixture(951.2f, 80);
        Assert.Equal(42, f.Count);
        f.Bytes.AsSpan(6 * 4, 4).Fill(exterior ? (byte)255 : (byte)0);
        f.Bytes.AsSpan(13 * 4, 4).Fill(exterior ? (byte)0 : (byte)254);
        f.Read();
        Assert.Equal(0, f.Counts.Fragment);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(255, 254)]
    [InlineData(128, 0)]
    public void BoundaryEnvelopeRejectsMissingDuplicateAndMidrangeOutput(byte opaque, byte translucent)
    {
        var f = new Fixture(951.2f, 80);
        Assert.Equal(42, f.Count);
        f.Bytes.AsSpan(6 * 4, 4).Fill(opaque);
        f.Bytes.AsSpan(13 * 4, 4).Fill(translucent);
        f.Read();
        Assert.True(f.Counts.Fragment > 0);
    }

    [Fact]
    public void BoundedInsideControlStillRejectsWrongPassOwnership()
    {
        var f = new Fixture(951.2f, 80);
        f.Bytes.AsSpan(3 * 4, 4).Fill(255);
        f.Read();
        Assert.True(f.Counts.Fragment > 0);
    }

    [Fact]
    public void BoundaryRejectsOwnershipSplitAcrossChannels()
    {
        var f = new Fixture(951.2f, 80);
        new byte[] { 255, 0, 255, 0 }.CopyTo(f.Bytes, 6 * 4);
        new byte[] { 0, 255, 0, 255 }.CopyTo(f.Bytes, 13 * 4);
        f.Read();
        Assert.True(f.Counts.Fragment > 0);
    }

    [Theory]
    [InlineData(1)] [InlineData(7)] [InlineData(8)] [InlineData(13)] [InlineData(41)]
    public void CapacityCannotLeaveAnUnpairedBoundaryControl(int remaining)
    {
        var checker = Activator.CreateInstance(CheckType, true)!;
        int count = Uo.Render.Renderer.CotProbeCapacity - remaining;
        CheckType.GetField("_count", Fields)!.SetValue(checker, count);
        CheckType.GetMethod("AddFragmentControls", Fields)!.Invoke(checker,
            [new FrameUniforms { CotCenterX = 951.2f, CotRadius = 80 }]);
        Assert.Equal(count, (int)CheckType.GetField("_count", Fields)!.GetValue(checker)!);
        Assert.Equal(1, (int)CheckType.GetField("_overflow", Fields)!.GetValue(checker)!);
    }

    private sealed class Fixture
    {
        private readonly object _checker = Activator.CreateInstance(CheckType, true)!;
        public readonly CotProbeInput[] Inputs;
        public readonly byte[] Bytes;
        public readonly int Count;
        public CotSelectionCheck.Counts Counts => (CotSelectionCheck.Counts)CheckType.GetField("_failures", Fields)!.GetValue(_checker)!;

        public Fixture(float centre, float radius)
        {
            var uniforms = new FrameUniforms { CotCenterX = centre, CotCenterY = 32.3f, CotRadius = radius, CotGradient = 1 };
            CheckType.GetMethod("AddFragmentControls", Fields)!.Invoke(_checker, [uniforms]);
            CheckType.GetField("_probeUniforms", Fields)!.SetValue(_checker, uniforms);
            Inputs = (CotProbeInput[])CheckType.GetField("_inputs", Fields)!.GetValue(_checker)!;
            Bytes = (byte[])CheckType.GetField("_rgba", Fields)!.GetValue(_checker)!;
            Count = (int)CheckType.GetField("_count", Fields)!.GetValue(_checker)!;
            // Float arithmetic models the probe's shader contract independently of checker expectations.
            // This is a CPU reduction, not execution of HLSL.
            for (int n = 0; n < Count; n++)
            {
                var p = Inputs[n];
                float dx = p.AnchorX - centre;
                float ratio = MathF.Sqrt(dx * dx / (radius * radius));
                byte scalar = (byte)(Math.Min(1f, ratio) * Math.Min(1f, ratio) * Math.Min(1f, ratio) * 255f);
                bool preview = (p.Instance.Light & SpriteInstance.LightCotPreview) != 0;
                bool custom = (p.Instance.Light & SpriteInstance.LightCotOverride) != 0;
                bool covered = preview || custom ? p.PadY == 3 : p.PadY == 3 ? ratio < 1 : ratio >= 1;
                byte alpha = covered ? custom ? (byte)192 : preview ? (byte)((scalar + 1) / 2) : scalar : (byte)0;
                Bytes.AsSpan(n * 4, 4).Fill(alpha);
            }
        }

        public void Read() => CheckType.GetMethod("ReadProbe", Fields)!.Invoke(_checker, [Count, 1L]);
    }
}
#endif
