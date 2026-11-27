using System.Buffers.Binary;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseDecodeBudgetTests
{
    [Fact]
    public void DecoderLimitsApplyOnlyInsideMetadataScopeAndRestoreAfterFailure()
    {
        using (RenderPoseDecodeBudget.Enter(RenderPoseReadBudget.Draft))
        {
            RenderPoseDecodeBudget.Begin(100, 100, 9, 0, 0);
            Assert.Throws<InvalidOperationException>(() => RenderPoseDecodeBudget.Frame(5000, 1));
            Assert.Throws<InvalidOperationException>(() => RenderPoseDecodeBudget.Count(4097));
            Assert.Throws<InvalidOperationException>(() => RenderPoseDecodeBudget.Begin(67_108_865, 0, 9, 0, 0));
        }
        // Ordinary conversion retains its existing decoder policy.
        RenderPoseDecodeBudget.Frame(5000, 1); RenderPoseDecodeBudget.Count(4097);
    }

    [Fact]
    public void PixelBudgetIsCumulativeWithinOneDirection()
    {
        using var scope = RenderPoseDecodeBudget.Enter(new(10, 15));
        RenderPoseDecodeBudget.Begin(100, 100, 9, 0, 0);
        RenderPoseDecodeBudget.Frame(3, 4);
        Assert.Throws<InvalidOperationException>(() => RenderPoseDecodeBudget.Frame(2, 2));
        RenderPoseDecodeBudget.Begin(100, 100, 9, 0, 1);
        RenderPoseDecodeBudget.Frame(2, 2);
    }

    [Theory]
    [InlineData(1, true)] [InlineData(67_108_865, false)] [InlineData(-1, false)]
    public void BwtFrequencyExpansionIsBoundedBeforeLegacyDecoderAllocation(int frequency, bool valid)
    {
        byte[] decoded = new byte[1024]; BinaryPrimitives.WriteInt32LittleEndian(decoded, frequency);
        byte[] encoded = new byte[1029];
        var table = Enumerable.Range(0, 256).Select(n => (byte)n).ToArray();
        for (int i = 0; i < decoded.Length; i++)
        {
            int at = Array.IndexOf(table, decoded[i]); encoded[i + 4] = (byte)at;
            for (int j = at; j > 0; j--) table[j] = table[j - 1];
            table[0] = decoded[i];
        }
        using var scope = RenderPoseDecodeBudget.Enter(RenderPoseReadBudget.Draft);
        if (valid)
        {
            RenderPoseDecodeBudget.Bwt(encoded);
            Assert.Equal(new byte[] { 0 }, ClassicUO.Utility.BwtDecompress.Decompress(encoded));
        }
        else Assert.Throws<InvalidOperationException>(() => RenderPoseDecodeBudget.Bwt(encoded));
    }
}
