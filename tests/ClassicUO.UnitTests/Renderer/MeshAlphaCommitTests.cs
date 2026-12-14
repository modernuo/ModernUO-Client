// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Collections.Generic;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

// MeshLayer defers ResetAlpha's reset to CommitAlpha and marks the vertex buffer only on a changed value. These replay
// random frames against the old immediate reset and require the same vertex alphas at every flush point, and an upload
// whenever the old buffer contents would differ from the last upload.
public class MeshAlphaCommitTests
{
    // the old MeshLayer alpha path: reset every tracked sprite to 1 at once, track (with duplicates) and mark every write
    private sealed class OldAlpha
    {
        public float[] Z;
        private readonly List<int> _dirty = new();

        public OldAlpha(int count)
        {
            Z = new float[count];
            Array.Fill(Z, 1f);
        }

        public void Reset()
        {
            foreach (int i in _dirty) Z[i] = 1f;
            _dirty.Clear();
        }

        public void SetVisible(int index, byte alphaHue, bool circle)
        {
            float alpha;
            if (circle) alpha = (alphaHue == 0 ? 1f : alphaHue / 255f) + 1f;
            else if (alphaHue != 0 && alphaHue != 0xFF) alpha = alphaHue / 255f;
            else return;
            Z[index] = alpha;
            _dirty.Add(index);
        }

        public void Rebuild()
        {
            Array.Fill(Z, 1f);
            _dirty.Clear();
        }
    }

    private static MeshLayer NewLayer(int count)
    {
        var layer = new MeshLayer();
        layer.EnsureCapacity(count);
        layer.Count = count;
        Rebuild(layer, count);
        return layer;
    }

    // ChunkMesh's build: Reset, every quad written at alpha 1
    private static void Rebuild(MeshLayer layer, int count)
    {
        layer.Reset();
        layer.Count = count;
        for (int i = 0; i < count; i++)
        {
            ref var v = ref layer.Vertices[i];
            v.Hue0.Z = v.Hue1.Z = v.Hue2.Z = v.Hue3.Z = 1f;
        }
    }

    private static void AssertSame(MeshLayer layer, OldAlpha old, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ref var v = ref layer.Vertices[i];
            Assert.Equal(old.Z[i], v.Hue0.Z);
            Assert.Equal(old.Z[i], v.Hue3.Z);
        }
    }

    private static readonly byte[] Alphas = { 0, 0xFF, 0x80, 0x10, 0xB2 };

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 64)]
    [InlineData(3, 200)]
    [InlineData(4, 700)]
    public void DeferredResetMatchesImmediateReset(int seed, int count)
    {
        var rng = new Random(seed);
        var layer = NewLayer(count);
        var old = new OldAlpha(count);
        // what the vertex buffer holds: the vertices at the last upload
        var uploaded = (float[])old.Z.Clone();
        bool[] circle = new bool[count];
        byte[] alpha = new byte[count];
        bool[] visible = new bool[count];
        for (int frame = 0; frame < 300; frame++)
        {
            // a standing stretch keeps the inputs; otherwise some sprites change flag, alpha or visibility
            if (rng.Next(0, 3) != 0)
            {
                int changes = rng.Next(0, Math.Max(1, count / 4));
                for (int c = 0; c < changes; c++)
                {
                    int i = rng.Next(0, count);
                    circle[i] = rng.Next(0, 2) == 0;
                    alpha[i] = Alphas[rng.Next(0, Alphas.Length)];
                    visible[i] = rng.Next(0, 4) != 0;
                }
            }
            if (rng.Next(0, 40) == 0)
            {
                Rebuild(layer, count);
                old.Rebuild();
                Array.Copy(old.Z, uploaded, count);
            }

            layer.ResetVisibility();
            layer.ResetAlpha();
            old.Reset();
            for (int i = 0; i < count; i++)
            {
                if (!visible[i]) continue;
                int writes = rng.Next(0, 8) == 0 ? 2 : 1;
                for (int w = 0; w < writes; w++)
                {
                    layer.SetVisible(i, alpha[i], circle[i]);
                    old.SetVisible(i, alpha[i], circle[i]);
                }
            }

            // sometimes the fill's commit is missed (a layer not drawn): the next ResetAlpha or flush applies it
            int point = rng.Next(0, 4);
            if (point == 0) continue;
            if (point == 1) layer.CommitAlpha();
            int bytes = layer.TakeAlphaUploadForTests();
            AssertSame(layer, old, count);
            bool differs = false;
            for (int i = 0; i < count; i++) differs |= uploaded[i] != old.Z[i];
            if (differs) Assert.Equal(count * UltimaBatcher2D.PositionNormalTextureColor4.SIZE_IN_BYTES, bytes);
            Array.Copy(old.Z, uploaded, count);
        }
    }

    [Fact]
    public void StandingFullCircleUploadsOnceWalkingZChangeUploadsAgain()
    {
        const int count = 256;
        var layer = NewLayer(count);
        bool Eligible(int i, int playerZ) => i * 2 >= playerZ + 5;
        int Frame(int playerZ)
        {
            layer.ResetVisibility();
            layer.ResetAlpha();
            for (int i = 0; i < count; i++) layer.SetVisible(i, 0xFF, Eligible(i, playerZ));
            layer.CommitAlpha();
            return layer.TakeAlphaUploadForTests();
        }
        int full = count * UltimaBatcher2D.PositionNormalTextureColor4.SIZE_IN_BYTES;
        Assert.Equal(full, Frame(0));
        for (int i = 0; i < 10; i++) Assert.Equal(0, Frame(0));
        Assert.Equal(full, Frame(40));
        Assert.Equal(0, Frame(40));
        Assert.Equal(full, Frame(0));
    }

    [Fact]
    public void StandingFrameDoesNotAllocate()
    {
        const int count = 512;
        var layer = NewLayer(count);
        void Frame()
        {
            layer.ResetVisibility();
            layer.ResetAlpha();
            for (int i = 0; i < count; i++) layer.SetVisible(i, 0xFF, (i & 3) != 0);
            layer.CommitAlpha();
            layer.TakeAlphaUploadForTests();
        }
        Frame();
        AllocationAssert.Zero(Frame);
    }
}
