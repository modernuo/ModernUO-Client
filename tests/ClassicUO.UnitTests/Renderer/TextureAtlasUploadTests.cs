// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Graphics;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    [Collection(nameof(DeviceLostStateCollection))]
    public sealed class TextureAtlasUploadTests : IDisposable
    {
        private readonly RecordingGfxDevice _device = new();

        public void Dispose() => GpuSuspend.Exit();

        private static uint[] Pixels(int count, uint seed) => Enumerable.Range(0, count).Select(i => seed + (uint)i).ToArray();

        private static uint[] Read(GfxTexture texture, Rectangle r)
        {
            ReadOnlySpan<uint> all = MemoryMarshal.Cast<byte, uint>(((RecordingGfxDevice.Texture)texture).Pixels);
            var result = new uint[r.Width * r.Height];

            for (int y = 0; y < r.Height; y++)
            {
                all.Slice((r.Y + y) * texture.Width + r.X, r.Width).CopyTo(result.AsSpan(y * r.Width));
            }

            return result;
        }

        [Fact]
        public void Each_Sprite_Is_One_Upload_Of_Its_Own_Rectangle()
        {
            using var atlas = new TextureAtlas(_device, 32, 32, GfxFormat.Rgba8);
            int epoch = TextureUploads.Epoch;

            GfxTexture a = atlas.AddSprite(Pixels(5 * 7, 1000), 5, 7, out Rectangle ra);
            // a pooled buffer is larger than the sprite
            GfxTexture b = atlas.AddSprite(Pixels(100, 5000), 9, 3, out Rectangle rb);

            Assert.Same(a, b);
            Assert.False(ra.Intersects(rb));
            Assert.Equal(Pixels(5 * 7, 1000), Read(a, ra));
            Assert.Equal(Pixels(9 * 3, 5000), Read(b, rb));
            Assert.Equal(new[] { "texture:32x32,Rgba8", $"update:?@{ra.X},{ra.Y},5,7", $"update:?@{rb.X},{rb.Y},9,3" }, _device.Take());
            Assert.True(TextureUploads.Epoch - epoch >= 2);
        }

        [Fact]
        public void A_Full_Page_Opens_The_Next_One()
        {
            using var atlas = new TextureAtlas(_device, 16, 16, GfxFormat.Rgba8);

            GfxTexture a = atlas.AddSprite(Pixels(100, 1), 10, 10, out _);
            GfxTexture b = atlas.AddSprite(Pixels(100, 2), 10, 10, out _);

            Assert.NotSame(a, b);
            Assert.Equal(2, atlas.TexturesCount);
            atlas.RemovePage(0);
            Assert.True(a.IsDisposed);
            Assert.False(b.IsDisposed);
        }

        [Fact]
        public void A_Lost_Device_Gets_No_Call_And_The_Skip_Is_Counted()
        {
            using var atlas = new TextureAtlas(_device, 16, 16, GfxFormat.Rgba8);
            GfxTexture page = atlas.AddSprite(Pixels(4, 1), 2, 2, out _);
            _device.Take();
            long skipped = GpuSuspend.SkippedUploads;
            GpuSuspend.Enter();

            Assert.Same(page, atlas.AddSprite(Pixels(4, 1), 2, 2, out Rectangle rect));

            Assert.Equal(new Rectangle(0, 0, 2, 2), rect); // controls keep the size
            Assert.Empty(_device.Calls);
            Assert.Equal(skipped + 1, GpuSuspend.SkippedUploads);
        }

        [Fact]
        public void An_Upload_Allocates_Nothing()
        {
            using var atlas = new TextureAtlas(_device, 512, 512, GfxFormat.Rgba8);
            uint[] pixels = Pixels(16, 1);
            _device.Record = false;
            atlas.AddSprite(pixels, 4, 4, out _);
            var allocations = new long[4];

            // the packer's lists grow now and then, so one quiet run is enough
            for (int run = 0; run < allocations.Length; run++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                atlas.AddSprite(pixels, 4, 4, out _);
                allocations[run] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Assert.Contains(0, allocations);
        }
    }
}
