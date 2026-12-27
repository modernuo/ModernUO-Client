// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>The resources, uploads and submits of <see cref="SdlGpuGfxDevice"/>, on <see cref="FakeSdlGpu"/>.</summary>
    public sealed class SdlGpuUploadTests : IDisposable
    {
        private const int MiB = 1 << 20;

        private FakeSdlGpu _gpu;
        private SdlGpuGfxDevice _device;
        private SdlGpuBuffer _vertices, _indices;

        public SdlGpuUploadTests() => Start("vulkan");

        private void Start(string driver)
        {
            _gpu = new FakeSdlGpu(driver);
            _device = new SdlGpuGfxDevice(_gpu, 1, 64, 32);
            _gpu.StartNames();
            _vertices = Buffer(GfxBufferKind.QuadVertices, 48 * 100);
            _indices = Buffer(GfxBufferKind.Indices16, 120);
            _gpu.Take();
        }

        public void Dispose() => Assert.Empty(_gpu.Errors);

        private SdlGpuBuffer Buffer(GfxBufferKind kind, int bytes, bool dynamic = true) => (SdlGpuBuffer)_device.CreateBuffer(kind, bytes, dynamic);

        private SdlGpuTarget Target(int width = 16, int height = 8) =>
            (SdlGpuTarget)_device.CreateTarget(width, height, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);

        private static byte[] Bytes(int count, int seed)
        {
            var data = new byte[count];
            new Random(seed).NextBytes(data);

            return data;
        }

        private void Pass(SdlGpuTarget target, SDL_GPULoadOp load = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR)
        {
            var colour = new SDL_GPUColorTargetInfo { texture = target.Handle, load_op = load, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE };
            var depth = new SDL_GPUDepthStencilTargetInfo
            {
                texture = target.DepthHandle, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
                store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, stencil_store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
            };
            _device.SetPass(target, colour, depth);
        }

        // what a draw of the backend will do
        private void Draw(SdlGpuBuffer vertices, SdlGpuBuffer indices = null, GfxTexture texture = null)
        {
            IntPtr pass = _device.Pass();
            _device.BindVertices(0, vertices);
            if (indices != null) _device.BindIndices(indices);
            _gpu.Draw(pass, texture == null ? IntPtr.Zero : ((SdlGpuTexture)texture).Handle);
        }

        private static int Count(List<string> calls, string start) => calls.Count(c => c.StartsWith(start));

        // ---- buffers ----

        [Fact]
        public void Discard_Cycles_AndRebindsBeforeTheNextDraw()
        {
            byte[] first = Bytes(480, 1), second = Bytes(480, 2);
            Pass(Target());
            _device.Write(_vertices, 0, first, GfxWrite.Discard);
            Draw(_vertices, _indices);
            _gpu.Take();

            _device.Write(_vertices, 0, second, GfxWrite.Discard);
            Draw(_vertices, _indices);
            Assert.Equal(["upload:buffer1 0+480 cycle", "bind vertices0:buffer1", "draw"], _gpu.Take());

            _device.Write(_indices, 0, Bytes(12, 3), GfxWrite.Discard);
            Draw(_vertices, _indices);
            Assert.Equal(["upload:buffer2 0+12 cycle", "bind indices:buffer2", "draw"], _gpu.Take());

            // nothing changed, nothing bound
            Draw(_vertices, _indices);
            Assert.Equal(["draw"], _gpu.Take());

            _device.Submit();
            Assert.Equal(first, _gpu.Draws[0].Vertices[..480]);
            Assert.Equal(second, _gpu.Draws[1].Vertices[..480]);
        }

        [Fact]
        public void Append_NeverCycles()
        {
            byte[] data = Bytes(480 * 3, 4);
            Pass(Target());
            _device.Write(_vertices, 0, data.AsSpan(0, 480), GfxWrite.Discard);
            Draw(_vertices);
            _device.Write(_vertices, 480, data.AsSpan(480, 480), GfxWrite.Append);
            Draw(_vertices);
            _device.Submit();

            // also in the next frame, while the GPU still draws this one
            Pass(Target());
            _device.Write(_vertices, 960, data.AsSpan(960, 480), GfxWrite.Append);
            Draw(_vertices);
            _device.Submit();

            List<string> calls = _gpu.Take();
            Assert.Equal(1, calls.Count(c => c.Contains(" cycle")));
            Assert.Equal(2, Count(calls, "bind")); // one a pass
            Assert.Equal(data[..960], _gpu.Draws[1].Vertices[..960]);
            Assert.Equal(data, _gpu.Draws[2].Vertices[..data.Length]);
        }

        // a batch appends and draws in turns; each upload has two barriers in SDL
        [Fact]
        public void AppendsThatFollowEachOther_AreOneUpload()
        {
            byte[] data = Bytes(4800, 5);
            Pass(Target());
            _device.Write(_vertices, 0, data.AsSpan(0, 480), GfxWrite.Discard);

            for (int at = 480; at < data.Length; at += 480)
            {
                _device.Write(_vertices, at, data.AsSpan(at, 480), GfxWrite.Append);
                Draw(_vertices);
            }

            _device.Submit();
            Assert.Equal(["upload:buffer1 0+480 cycle", "upload:buffer1 480+4320"], _gpu.Take().Where(c => c.StartsWith("upload")));
            Assert.Equal(data, _gpu.Draws[^1].Vertices);
        }

        [Fact]
        public void AnAppendThatWaits_IsRecorded_BeforeItsBufferCyclesOrGoes()
        {
            byte[] first = Bytes(480, 6), second = Bytes(480, 7), other = Bytes(480, 8);
            Pass(Target());
            _device.Write(_vertices, 0, first, GfxWrite.Discard);
            _device.Write(_vertices, 480, second, GfxWrite.Append);
            Draw(_vertices);
            _device.Write(_vertices, 0, other, GfxWrite.Discard);
            _device.Write(_vertices, 480, other, GfxWrite.Append);
            Draw(_vertices);
            _vertices.Dispose();
            _device.Submit();

            Assert.Equal(first.Concat(second), _gpu.Draws[0].Vertices[..960]);
            Assert.Equal(other.Concat(other), _gpu.Draws[1].Vertices[..960]);
        }

        [Fact]
        public void ABufferThatIsWrittenOnce_IsNotCycled()
        {
            SdlGpuBuffer fixedIndices = Buffer(GfxBufferKind.Indices16, 24, false);
            _device.Write(fixedIndices, 0, new byte[24], GfxWrite.Discard);
            _device.Submit();
            Assert.DoesNotContain(_gpu.Take(), c => c.Contains(" cycle"));
        }

        // ---- the frame ----

        [Fact]
        public void AnUploadInAPass_DoesNotEndThePass()
        {
            GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            Pass(Target());
            Draw(_vertices);
            _gpu.Take();
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Update(texture, texture.Bounds, new byte[256]);
            Draw(_vertices);
            Assert.DoesNotContain(_gpu.Take(), c => c == "end" || c.StartsWith("pass"));
            _device.Submit();
        }

        [Fact]
        public void UploadsGoBeforeDraws_InTheSubmit()
        {
            Pass(Target());
            Draw(_vertices); // the drawing begins first
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            Draw(_vertices);
            Assert.True(_device.Submit());
            Assert.Equal(["submit:uploads", "submit:drawing"], _gpu.Take().Where(c => c.Contains("submit")));
        }

        [Fact]
        public void AFrameWithoutUploads_SubmitsOnce()
        {
            Pass(Target());
            Draw(_vertices);
            _device.Submit();
            List<string> calls = _gpu.Take();
            Assert.Equal(["submit:drawing"], calls.Where(c => c.Contains("submit")));
            Assert.Equal(1, Count(calls, "acquire"));

            // and one with nothing at all makes no call
            _device.Submit();
            Assert.Empty(_gpu.Take());
        }

        [Fact]
        public void TheRing_IsMappedOncePerFrame()
        {
            for (int frame = 0; frame < 3; frame++)
            {
                for (int i = 0; i < 10; i++) _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);

                _device.Submit();
                Assert.Equal(["map:ring"], _gpu.Take().Where(c => c.StartsWith("map")));
            }
        }

        // ---- the ring ----

        [Fact]
        public void UploadBiggerThanTheRing_IsSplit()
        {
            byte[] data = Bytes(20 * MiB, 9);
            var texture = (SdlGpuTexture)_device.CreateTexture(1024, 5120, GfxFormat.Rgba8);
            _gpu.InFlight = 2;
            _device.Update(texture, texture.Bounds, data);
            Pass(Target());
            Draw(_vertices, texture: texture);
            _device.Submit();
            _gpu.Finish();

            List<string> calls = _gpu.Take();
            Assert.Equal(["upload:texture3 0,0 1024x1024", "upload:texture3 0,1024 1024x1024"], calls.Where(c => c.StartsWith("upload")).Take(2));
            Assert.Equal(5, Count(calls, "upload"));
            Assert.Equal("submit:drawing", calls.Last(c => c.Contains("submit")));
            Assert.True(data.AsSpan().SequenceEqual(_gpu.Draws[0].Texture));

            SdlGpuBuffer big = Buffer(GfxBufferKind.Indices16, 9 * MiB);
            _device.Write(big, 0, data.AsSpan(0, 9 * MiB), GfxWrite.Discard);
            Pass(Target());
            Draw(_vertices, big);
            _device.Submit();
            _gpu.Finish();
            Assert.Equal(1, _gpu.Take().Count(c => c.Contains(" cycle"))); // only the first piece
            Assert.True(data.AsSpan(0, 9 * MiB).SequenceEqual(_gpu.Draws[1].Indices));
            Assert.Equal(SdlGpuUploads.RingSize, _gpu.TransferBytes);
        }

        // the GPU is behind: what it has not copied yet is not overwritten, and the ring does not grow
        [Fact]
        public void AFullRing_WaitsForTheOldestSubmit()
        {
            SdlGpuBuffer big = Buffer(GfxBufferKind.Indices16, 3 * MiB);
            _gpu.InFlight = 100;

            for (int frame = 0; frame < 12; frame++)
            {
                _device.Write(big, 0, Bytes(3 * MiB, frame), GfxWrite.Discard);
                Pass(Target());
                Draw(_vertices, big);
                _device.Submit();
                Assert.Equal(frame < 2 ? 0 : 1, Count(_gpu.Take(), "wait"));
            }

            _gpu.Finish();
            Assert.Equal(SdlGpuUploads.RingSize, _gpu.TransferBytes);

            for (int frame = 0; frame < 12; frame++)
            {
                Assert.True(Bytes(3 * MiB, frame).AsSpan().SequenceEqual(_gpu.Draws[frame].Indices), $"frame {frame}");
            }
        }

        // SDL would make a buffer and copy the data once more for each upload that is not laid out so; FakeSdlGpu reports one
        [Fact]
        public void TextureData_IsLaidOut_AsDirect3D12WantsIt()
        {
            Start("direct3d12");
            GfxTexture colours = _device.CreateTexture(100, 40, GfxFormat.Rgba8), small = _device.CreateTexture(100, 40, GfxFormat.Bgr565);
            byte[] a = Bytes(4 * 33 * 21, 1), b = Bytes(2 * 7 * 5, 2);
            _device.Update(colours, new Rectangle(3, 4, 33, 21), a);
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Update(small, new Rectangle(1, 2, 7, 5), b);
            Pass(Target());
            Draw(_vertices, texture: colours);
            Draw(_vertices, texture: small);
            _device.Submit();
            Assert.Equal(a, Region(_gpu.Draws[0].Texture, 100, 4, new Rectangle(3, 4, 33, 21)));
            Assert.Equal(b, Region(_gpu.Draws[1].Texture, 100, 2, new Rectangle(1, 2, 7, 5)));
        }

        private static byte[] Region(byte[] texture, int width, int pixel, Rectangle rect) =>
            Enumerable.Range(rect.Y, rect.Height).SelectMany(y => texture.AsSpan((y * width + rect.X) * pixel, rect.Width * pixel).ToArray()).ToArray();

        // ---- what GfxDevice promises, though every upload of a frame runs before every draw of it ----

        // The rules of GfxWrite, at random: every draw reads what was written since the last Discard, whatever is written later.
        [Theory]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(3, 3)]
        [InlineData(4, 8)]
        public void EveryDraw_ReadsWhatWasInTheBuffer_WhenItWasIssued(int seed, int inFlight)
        {
            const int Size = 48 * 16384;
            var random = new Random(seed);
            SdlGpuBuffer[] buffers = [Buffer(GfxBufferKind.QuadVertices, Size), Buffer(GfxBufferKind.QuadVertices, Size)];
            byte[][] contents = [new byte[Size], new byte[Size]];
            int[] written = new int[2];
            var expected = new List<byte[]>();
            _gpu.InFlight = inFlight;

            for (int frame = 0; frame < 30; frame++)
            {
                Pass(Target());

                for (int i = 0; i < 12; i++)
                {
                    int which = random.Next(2), count = 48 * random.Next(1, 3000);
                    byte[] data = Bytes(count, random.Next());
                    bool discard = written[which] == 0 || written[which] + count > Size || random.Next(10) == 0;
                    int offset = discard ? 0 : written[which];
                    _device.Write(buffers[which], offset, data, discard ? GfxWrite.Discard : GfxWrite.Append);
                    data.CopyTo(contents[which], offset);
                    written[which] = offset + count;

                    if (random.Next(5) == 0)
                    {
                        // a submit in the middle of the frame
                        _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]);
                    }

                    int drawn = random.Next(2);

                    if (written[drawn] != 0)
                    {
                        Draw(buffers[drawn]);
                        expected.Add(contents[drawn].AsSpan(0, written[drawn]).ToArray());
                    }
                }

                _device.Submit();
            }

            _gpu.Finish();
            Assert.Equal(expected.Count, _gpu.Draws.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(expected[i].AsSpan().SequenceEqual(_gpu.Draws[i].Vertices.AsSpan(0, expected[i].Length)), $"draw {i}");
            }

            Assert.Equal(SdlGpuUploads.RingSize, _gpu.TransferBytes);
        }

        // A region of an atlas is written before its first draw and again in a later frame; and other regions between draws.
        [Fact]
        public void EveryDraw_ReadsTheRegionsItSamples_AsTheyWere()
        {
            const int Cell = 16, Cells = 16;
            var random = new Random(5);
            GfxTexture atlas = _device.CreateTexture(Cell * Cells, Cell, GfxFormat.Rgba8);
            var contents = new byte[Cells][];
            var expected = new List<(int Cell, byte[] Data)>();
            _gpu.InFlight = 3;

            for (int frame = 0; frame < 40; frame++)
            {
                var sampled = new bool[Cells];
                Pass(Target());

                for (int i = 0; i < 10; i++)
                {
                    int cell = random.Next(Cells);

                    if (!sampled[cell])
                    {
                        // twice: the later one counts
                        for (int n = 0; n < 2; n++)
                        {
                            contents[cell] = Bytes(Cell * Cell * 4, random.Next());
                            _device.Update(atlas, new Rectangle(cell * Cell, 0, Cell, Cell), contents[cell]);
                        }
                    }

                    int drawn = random.Next(Cells);

                    if (contents[drawn] != null)
                    {
                        Draw(_vertices, texture: atlas);
                        expected.Add((drawn, contents[drawn]));
                        sampled[drawn] = true;
                    }
                }

                _device.Submit();
            }

            _gpu.Finish();
            Assert.Equal(expected.Count, _gpu.Draws.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].Data, Region(_gpu.Draws[i].Texture, Cell * Cells, 4, new Rectangle(expected[i].Cell * Cell, 0, Cell, Cell)));
            }
        }

        // ---- textures and targets ----

        [Fact]
        public void PackedFormats_AreOffered_OnlyWhereSdlHasThem()
        {
            Assert.True(_device.Supports(GfxFormat.Bgr565, false) && _device.Supports(GfxFormat.Bgra5551, false));
            Assert.False(_device.Supports(GfxFormat.Bgr565, true) || _device.Supports(GfxFormat.Bgra5551, true) || _device.Supports(GfxFormat.BackBuffer, false));
            Assert.True(_device.Supports(GfxFormat.Rgba8, true) && _device.Supports(GfxFormat.BackBuffer, true) && _device.Supports(GfxFormat.R32F, true));

            _device.CreateTexture(4, 4, GfxFormat.Bgr565);
            _device.CreateTexture(4, 4, GfxFormat.Bgra5551);
            Assert.Equal(["create:texture3 4x4 B5G6R5_UNORM 1", "create:texture4 4x4 B5G5R5A1_UNORM 1"], _gpu.Take());

            var without = new FakeSdlGpu();
            without.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM);
            without.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM);
            var device = new SdlGpuGfxDevice(without, 1, 8, 8);
            Assert.False(device.Supports(GfxFormat.Bgr565, false) || device.Supports(GfxFormat.Bgra5551, false));
            Assert.Throws<ArgumentException>(() => device.CreateTexture(4, 4, GfxFormat.Bgr565));
        }

        [Fact]
        public void DepthFormats_AreThoseTheChipHas()
        {
            Target();
            _device.CreateTarget(4, 4, GfxFormat.R32F, GfxDepthBuffer.Depth, true);
            _device.CreateTarget(4, 4, GfxFormat.BackBuffer, GfxDepthBuffer.None, true);
            Assert.Equal(
            [
                "create:texture3 16x8 R8G8B8A8_UNORM 3", "create:texture4 16x8 D24_UNORM_S8_UINT 4",
                "create:texture5 4x4 R32_FLOAT 3", "create:texture6 4x4 D24_UNORM 4", "create:texture7 4x4 R8G8B8A8_UNORM 3"
            ], _gpu.Take());

            var amd = new FakeSdlGpu();
            amd.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D24_UNORM);
            amd.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D24_UNORM_S8_UINT);
            var device = new SdlGpuGfxDevice(amd, 1, 8, 8);
            device.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            Assert.Equal(["D32_FLOAT_S8_UINT", "D32_FLOAT"], amd.Take().Where(c => c.EndsWith(" 4")).Select(c => c.Split(' ')[2]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NoMemoryForATarget_GivesNull_AndNamesTheReason(bool depth)
        {
            _gpu.NoMemoryFor = info => (info.usage & SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET) != 0 == depth;
            int alive = _gpu.Alive;
            Assert.Null(Target());
            Assert.Contains("16x8", _device.TargetError);
            Assert.Contains(depth ? "depth" : "colour", _device.TargetError);
            Assert.Contains("fake reason", _device.TargetError);
            Assert.Equal(alive, _gpu.Alive);

            _gpu.NoMemoryFor = _ => false;
            Assert.NotNull(Target());
            Assert.Null(_device.TargetError);
        }

        [Fact]
        public void NoMemoryForATextureOrABuffer_Throws_WithTheReason()
        {
            _gpu.NoMemoryFor = _ => true;
            Assert.Contains("fake reason", Assert.Throws<InvalidOperationException>(() => _device.CreateTexture(4, 4, GfxFormat.Rgba8)).Message);
            Assert.Throws<InvalidOperationException>(() => new SdlGpuGfxDevice(_gpu, 1, 8, 8));

            // nothing of the device that could not be made is left
            var empty = new FakeSdlGpu { NoMemoryFor = _ => true };
            Assert.Throws<InvalidOperationException>(() => new SdlGpuGfxDevice(empty, 1, 8, 8));
            Assert.Equal(0, empty.Alive);
        }

        // ---- reading back ----

        [Fact]
        public void ReadPixels_TopRowFirst_AndThePassGoesOn()
        {
            SdlGpuTarget target = Target(4, 3);
            byte[] rows = Enumerable.Range(0, 48).Select(n => (byte)n).ToArray();
            _device.Update(target, target.Bounds, rows);
            Pass(target, SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD);
            Draw(_vertices, _indices);
            _gpu.Take();

            var read = new byte[2 * 2 * 4];
            Assert.True(_device.ReadPixels(target, new Rectangle(1, 1, 2, 2), read));
            Assert.Equal(rows[20..28].Concat(rows[36..44]), read);

            // one submit of each, and the wait
            Assert.Equal(["end", "download:texture3", "submit:uploads", "submit:drawing", "wait"], _gpu.Take().Where(c => !c.StartsWith("map")));

            // what was drawn stays, and the new pass knows no buffer
            Draw(_vertices, _indices);
            Assert.Equal(["acquire:commands3", "pass:texture3 LOAD texture4 LOAD/LOAD", "bind vertices0:buffer1", "bind indices:buffer2", "draw"], _gpu.Take());
            _device.Submit();
        }

        [Fact]
        public void ReadPixels_OfTheBackBuffer_AndOfAFailedSubmit()
        {
            Assert.Equal(new Rectangle(0, 0, 64, 32), _device.TargetBounds);
            _device.ReadPixels(null, new Rectangle(0, 0, 64, 32), new byte[64 * 32 * 4]);
            Assert.Contains("download:texture1", _gpu.Take());

            _gpu.FailSubmits = true;
            byte[] read = [1, 2, 3, 4];
            Assert.False(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), read));
            Assert.Equal(new byte[4], read);
            Assert.DoesNotContain("wait", _gpu.Take());
        }

        // ---- fences and failures ----

        [Fact]
        public void Submitted_GivesTheFenceOfTheDrawing()
        {
            var receiver = new Receiver();
            List<IntPtr> fences = receiver.Fences;
            _device.Receiver = receiver;
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Submit();
            Assert.Empty(fences); // no drawing

            Pass(Target());
            Draw(_vertices);
            _device.Submit();
            Draw(_vertices);
            _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]); // ends what was drawn before it, too
            Assert.Equal(2, fences.Count);
            Assert.All(fences, fence => Assert.True(_gpu.IsDone(1, fence)));

            _gpu.FailSubmits = true;
            Draw(_vertices);
            Assert.False(_device.Submit());
            Assert.Equal(IntPtr.Zero, fences[^1]);

            foreach (IntPtr fence in fences.Take(2)) _gpu.ReleaseFence(1, fence); // the receiver's
            Assert.Equal([true, true, false], receiver.Sent);

            // it is told of a submit that it wanted no fence for, and gets none, also not that of a read-back
            _gpu.FailSubmits = false;
            receiver.WantsFence = false;
            int made = _gpu.Fences;
            Draw(_vertices);
            Assert.True(_device.Submit());
            Assert.Equal(made, _gpu.Fences);
            Draw(_vertices);
            _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]);
            Assert.Equal([true, true, false, true, true], receiver.Sent);
            Assert.Equal([IntPtr.Zero, IntPtr.Zero], fences.Skip(3));
        }

        private sealed class Receiver : ISubmitReceiver
        {
            public readonly List<IntPtr> Fences = new();
            public readonly List<bool> Sent = new();
            public bool WantsFence { get; set; } = true;

            public void Submitted(bool sent, IntPtr fence)
            {
                Sent.Add(sent);
                Fences.Add(fence);
            }
        }

        private sealed class NoReceiver : ISubmitReceiver
        {
            public bool WantsFence => true;
            public void Submitted(bool sent, IntPtr fence) { }
        }

        // FakeSdlGpu fails the test when it is asked about a fence that is none
        [Fact]
        public void AFailedSubmit_NeverWaitsOnANullFence()
        {
            SdlGpuBuffer big = Buffer(GfxBufferKind.Indices16, 3 * MiB);
            _gpu.InFlight = 2;

            for (int frame = 0; frame < 20; frame++)
            {
                _gpu.FailSubmits = frame is > 3 and < 14;
                _device.Write(big, 0, Bytes(3 * MiB, frame), GfxWrite.Discard);
                Pass(Target());
                Draw(_vertices, big);
                Assert.Equal(!_gpu.FailSubmits, _device.Submit());
            }

            Assert.Equal(20, _device.FailedSubmits); // the uploads and the drawing of ten frames
            Assert.Equal("fake reason", _device.SubmitError);
            _gpu.Finish();
            Assert.Equal(SdlGpuUploads.RingSize, _gpu.TransferBytes);
            Assert.Equal(10, _gpu.Draws.Count);
            Assert.True(Bytes(3 * MiB, 19).AsSpan().SequenceEqual(_gpu.Draws[^1].Indices));
        }

        // SDL would give the fence to the next submit while the GPU still has to signal it. FakeSdlGpu refuses such a release
        [Fact]
        public void AReadBackWhoseWaitFails_KeepsItsFence_UntilTheGpuIsDone()
        {
            _gpu.InFlight = 10;
            Pass(Target());
            Draw(_vertices);
            _gpu.FailWaits = true;
            Assert.False(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]));
            Draw(_vertices);
            _device.Submit(); // not done: still kept
            Assert.Equal(1, _gpu.Fences);

            _gpu.FailWaits = false;
            _gpu.Finish();
            Draw(_vertices);
            _device.Submit();
            Assert.Equal(0, _gpu.Fences);
        }

        [Fact]
        public void AStaticBuffer_WhoseWriteWasRefused_CanBeWrittenAgain()
        {
            GfxBuffer buffer = _device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            _device.Submit();
            _gpu.FailMap = true;
            Assert.False(_device.Write(buffer, 0, new byte[12], GfxWrite.Discard));
            _gpu.FailMap = false;
            _device.Submit(); // asked once a frame
            Assert.True(_device.Write(buffer, 0, new byte[12], GfxWrite.Discard));
            Assert.Throws<InvalidOperationException>(() => _device.Write(buffer, 0, new byte[12], GfxWrite.Discard));
        }

        // without its indices nothing would ever be drawn: another backend can still start
        [Fact]
        public void ABatcherWhoseIndicesAreRefused_IsNotMade()
        {
            _device.Submit();
            _gpu.FailMap = true;
            Assert.Contains("fake reason", Assert.Throws<InvalidOperationException>(() => new ClassicUO.Renderer.UltimaBatcher2D(_device)).Message);
            _gpu.FailMap = false;
        }

        // SDL_gpu_d3d12.c executes the commands before it takes their fence: no fence does not mean that nothing is copied
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheRing_IsNotWrittenAgain_WithoutProofThatTheGpuIsDone(bool idleFails)
        {
            SdlGpuBuffer first = Buffer(GfxBufferKind.Indices16, 4 * MiB), second = Buffer(GfxBufferKind.Indices16, 4 * MiB), third = Buffer(GfxBufferKind.Indices16, 4 * MiB);
            _gpu.InFlight = 10;
            _gpu.FailIdle = idleFails;
            _device.Write(first, 0, Bytes(4 * MiB, 1), GfxWrite.Discard);
            _device.Write(second, 0, Bytes(4 * MiB, 2), GfxWrite.Discard);
            _gpu.SubmitsWithoutProof = 1;
            Pass(Target());
            Draw(_vertices, first);
            _device.Submit();

            Draw(_vertices, first);
            _device.Write(third, 0, Bytes(4 * MiB, 3), GfxWrite.Discard); // needs the memory of the first
            Draw(_vertices, second);
            _device.Submit();
            _gpu.Finish();
            Assert.All(_gpu.Draws.Where((_, i) => i != 2), d => Assert.True(Bytes(4 * MiB, 1).AsSpan().SequenceEqual(d.Indices)));
            Assert.True(Bytes(4 * MiB, 2).AsSpan().SequenceEqual(_gpu.Draws[2].Indices));
        }

        [Fact]
        public void AFailedWait_FreesNothing()
        {
            SdlGpuBuffer[] buffers = Enumerable.Range(0, 3).Select(_ => Buffer(GfxBufferKind.Indices16, 4 * MiB)).ToArray();
            _gpu.InFlight = 10;

            for (int i = 0; i < 2; i++)
            {
                _device.Write(buffers[i], 0, Bytes(4 * MiB, i), GfxWrite.Discard);
                Pass(Target());
                Draw(_vertices, buffers[i]);
                _device.Submit();
            }

            _gpu.FailWaits = _gpu.FailIdle = true;
            int failures = _device.FailedSubmits;
            _device.Write(buffers[2], 0, Bytes(4 * MiB, 2), GfxWrite.Discard);
            Assert.True(_device.FailedSubmits > failures);
            _gpu.FailWaits = _gpu.FailIdle = false;
            _gpu.Finish();
            Assert.True(Bytes(4 * MiB, 0).AsSpan().SequenceEqual(_gpu.Draws[0].Indices));
            Assert.True(Bytes(4 * MiB, 1).AsSpan().SequenceEqual(_gpu.Draws[1].Indices));

            _device.Submit(); // asked once a frame
            _device.Write(buffers[2], 0, Bytes(4 * MiB, 2), GfxWrite.Discard); // and it goes on
            Draw(_vertices, buffers[2]);
            _device.Submit();
            _gpu.Finish();
            Assert.True(Bytes(4 * MiB, 2).AsSpan().SequenceEqual(_gpu.Draws[^1].Indices));
        }

        // The batcher's indices are written once, and an atlas page has no second copy of a sprite: neither may stay empty.
        [Theory]
        [InlineData("acquire")]
        [InlineData("submit")]
        [InlineData("no proof")]
        public void ALostUpload_IsMadeAgain_WithTheNextFrame(string what)
        {
            SdlGpuBuffer once = Buffer(GfxBufferKind.Indices16, 120, false), gone = Buffer(GfxBufferKind.Indices16, 120, false), kept = Buffer(GfxBufferKind.QuadVertices, 480);
            GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _gpu.InFlight = 2;
            _gpu.FailAcquire = what == "acquire";
            _gpu.FailSubmits = what == "submit";
            _gpu.SubmitsWithoutProof = what == "no proof" ? 2 : 0;
            _device.Write(once, 0, Bytes(120, 1), GfxWrite.Discard);
            _device.Write(gone, 0, Bytes(120, 1), GfxWrite.Discard);
            _device.Update(texture, texture.Bounds, Bytes(256, 2));
            _device.Write(kept, 0, Bytes(480, 3), GfxWrite.Discard); // a mesh that is drawn for many frames
            Pass(Target());
            _device.Submit();
            Assert.True(_device.FailedSubmits > 0);

            _gpu.FailAcquire = _gpu.FailSubmits = false;
            gone.Dispose(); // is not written any more

            for (int frame = 0; frame < 3; frame++)
            {
                Draw(kept, once, texture);
                Assert.True(_device.Submit());
            }

            _gpu.Finish();
            Assert.True(Bytes(120, 1).AsSpan().SequenceEqual(_gpu.Draws[^1].Indices));
            Assert.True(Bytes(256, 2).AsSpan().SequenceEqual(_gpu.Draws[^1].Texture));
            Assert.True(Bytes(480, 3).AsSpan().SequenceEqual(_gpu.Draws[^1].Vertices));
            Assert.True(Bytes(120, 1).AsSpan().SequenceEqual(_gpu.Draws[^2].Indices));
        }

        // SDL takes a released fence for its next submit and resets it, before it looks which command buffers are done
        [Fact]
        public void AnUploadFence_IsReleased_AfterTheDrawingSubmit()
        {
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            Pass(Target());
            Draw(_vertices);
            _device.Submit();
            Assert.Empty(_gpu.Errors);
        }

        [Fact]
        public void SubmitError_IsTheLastReason_OfEitherCommandBuffer()
        {
            _gpu.FailSubmits = true;
            _gpu.Reason = "drawing";
            Pass(Target());
            Draw(_vertices);
            _device.Submit();
            Assert.Equal("drawing", _device.SubmitError);

            _gpu.Reason = "uploads";
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Submit();
            Assert.Equal("uploads", _device.SubmitError);
            Assert.Equal(2, _device.FailedSubmits);
        }

        [Fact]
        public void BindingWithoutAPass_IsNotRemembered()
        {
            _gpu.FailAcquire = true;
            Pass(Target());
            Assert.Equal(IntPtr.Zero, _device.Pass());
            _device.BindVertices(0, _vertices);
            _device.BindIndices(_indices);
            _device.Submit();

            _gpu.FailAcquire = false;
            _gpu.Take();
            Draw(_vertices, _indices);
            Assert.Equal(["bind vertices0:buffer1", "bind indices:buffer2", "draw"], _gpu.Take().Where(c => c.StartsWith("bind") || c == "draw"));
            _device.Submit();
        }

        [Fact]
        public void TheCounters_GiveRingWaits_AndTheBytesOfTheLastFrame()
        {
            SdlGpuBuffer big = Buffer(GfxBufferKind.Indices16, 3 * MiB);
            GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _gpu.InFlight = 100;

            for (int frame = 0; frame < 4; frame++)
            {
                _device.Write(big, 0, new byte[3 * MiB], GfxWrite.Discard);
                _device.Update(texture, texture.Bounds, new byte[256]);
                _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]); // a submit within the frame
                _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
                Pass(Target());
                Draw(_vertices, big);
                _device.Submit();
                Assert.Equal(3 * MiB + 256 + 48, _device.LastFrameUploadBytes);
            }

            Assert.Equal(0, _device.RingWaits); // what was done is waited for too, and that is not counted
            _gpu.Finish();

            for (int frame = 0; frame < 4; frame++)
            {
                _device.Write(big, 0, new byte[3 * MiB], GfxWrite.Discard);
                Pass(Target());
                Draw(_vertices, big);
                _device.Submit();
            }

            Assert.Equal(2, _device.RingWaits);
            _device.Submit();
            Assert.Equal(0, _device.LastFrameUploadBytes);
        }

        [Fact]
        public void WithoutACommandBuffer_TheCallsDoNothing()
        {
            GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            _gpu.FailAcquire = true;
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Write(_vertices, 48, new byte[48], GfxWrite.Append);
            _device.Update(texture, texture.Bounds, new byte[256]);
            Pass(Target());
            Assert.Equal(IntPtr.Zero, _device.Pass());
            byte[] read = [1, 2, 3, 4];
            _device.ReadPixels(null, new Rectangle(0, 0, 1, 1), read);
            Assert.Equal(new byte[4], read);
            Assert.False(_device.Submit());

            _gpu.FailAcquire = false;
            Draw(_vertices);
            Assert.True(_device.Submit());
        }

        [Fact]
        public void Dispose_GivesEverythingBack()
        {
            _gpu.InFlight = 2;
            GfxTexture texture = _device.CreateTexture(8, 8, GfxFormat.Rgba8);
            SdlGpuTarget target = Target();

            for (int frame = 0; frame < 3; frame++)
            {
                _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
                Pass(target);
                Draw(_vertices);
                _device.Submit();
            }

            // in the middle of a frame
            _device.Write(_vertices, 0, new byte[48], GfxWrite.Discard);
            _device.Write(_vertices, 48, new byte[48], GfxWrite.Append);
            Draw(_vertices);
            _vertices.Dispose();
            _indices.Dispose();
            texture.Dispose();
            _device.Dispose();
            _device.Dispose();
            Assert.Equal(0, _gpu.Alive); // the target too: SDL_DestroyGPUDevice would leak it
            Assert.True(target.IsDisposed);
            target.Dispose(); // after the device, whose native one may be gone: no call
        }

        [Fact]
        public void SteadyFrames_AllocateNothing()
        {
            var gpu = new SilentSdlGpu();
            var device = new SdlGpuGfxDevice(gpu, 1, 64, 32);
            var vertices = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 100, true);
            var indices = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.Indices16, 120, true);
            GfxTexture texture = device.CreateTexture(64, 64, GfxFormat.Rgba8);
            var target = (SdlGpuTarget)device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            var data = new byte[64 * 64 * 4];
            device.Receiver = new NoReceiver();

            AllocationAssert.Zero(() =>
            {
                device.SetPass(target, new SDL_GPUColorTargetInfo { texture = target.Handle }, default);

                for (int i = 0; i < 10; i++)
                {
                    device.Write(vertices, 0, data.AsSpan(0, 480), GfxWrite.Discard);
                    device.Write(vertices, 480, data.AsSpan(0, 480), GfxWrite.Append);
                    device.Write(indices, 0, data.AsSpan(0, 120), GfxWrite.Discard);
                    device.Update(texture, texture.Bounds, data);
                    device.Pass();
                    device.BindVertices(0, vertices);
                    device.BindIndices(indices);
                }

                device.Submit();
            }, operationsPerBatch: 20);

            Assert.True(gpu.Submits > 40);
        }
    }
}
