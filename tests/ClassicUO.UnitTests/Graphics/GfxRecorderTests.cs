#if CUO_DEVTOOLS
// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class GfxRecorderTests : IDisposable
    {
        private readonly string _path = Path.GetTempFileName();

        public void Dispose() => File.Delete(_path);

        private static RecordingGfxDevice New() => new() { NameByUse = true, RecordData = true };

        private static List<string> Take(RecordingGfxDevice device)
        {
            var calls = device.Calls.ToList();
            device.Calls.Clear();
            device.Names.Clear();

            return calls;
        }

        private static byte[] Bytes(int count, int seed)
        {
            var bytes = new byte[count];
            new Random(seed).NextBytes(bytes);

            return bytes;
        }

        private sealed class Client
        {
            public readonly RecordingGfxDevice Device = New();
            public GfxTexture Page, Small;
            public GfxTarget Ui;
            public GfxBuffer Vertices, Indices, Instances, Fixed;

            public void Load()
            {
                Page = Device.CreateTexture(16, 8, GfxFormat.Rgba8);
                Small = Device.CreateTexture(5, 3, GfxFormat.Bgr565);
                Ui = Device.CreateTarget(32, 16, GfxFormat.BackBuffer, GfxDepthBuffer.DepthStencil, true);
                Vertices = Device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true);
                Indices = Device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
                Instances = Device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 3, true);
                Device.Update(Page, new Rectangle(2, 1, 4, 5), Bytes(80, 1));
                Device.Update(Page, new Rectangle(3, 2, 9, 2), Bytes(72, 2));
                Device.Update(Small, Small.Bounds, Bytes(30, 3));
                Device.Write(Indices, 0, Bytes(12, 4), GfxWrite.Discard);
                Device.Write(Instances, 44, Bytes(44, 5), GfxWrite.Append);
            }

            public void Frame(int seed)
            {
                Device.BeginPass(Ui, GfxLoad.Keep, GfxLoad.Clear, new GfxClear(new Vector4(0.1f, 0.2f, 0.3f, 0.4f), 0.5f, 7));
                Device.SetViewport(new Rectangle(1, 2, 20, 10));
                Device.SetScissor(GfxClip.Rect, new Rectangle(3, 4, 5, 6));
                Device.SetPipeline(GfxProgram.Hue, GfxBlend.Multiply, GfxDepth.StencilWrite, 200);
                Device.SetUniforms(new GfxUniforms { MatrixTransform = Matrix.CreateScale(seed), WorldMatrix = Matrix.Identity, ViewportSize = new Vector2(20, 10), GeoCam = seed });
                for (int slot = 0; slot < 4; slot++) Device.Bind(slot, slot == 3 ? null : slot == 1 ? Small : Page, slot == 1 ? GfxSampler.LinearClamp : GfxSampler.PointClamp);
                Device.Write(Vertices, 0, Bytes(192, seed), GfxWrite.Discard);
                Device.DrawIndexed(Vertices, Indices, 3, 3);
                Device.Clear(GfxClearParts.Stencil, new GfxClear(default, 1, 3));
                Device.BeginPass(null, GfxLoad.Clear, GfxLoad.Discard, new GfxClear(Vector4.One));
                Device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                GfxTexture passing = Device.CreateTexture(2, 2, GfxFormat.Rgba8);
                Device.Update(passing, passing.Bounds, Bytes(16, seed));
                Fixed = Device.CreateBuffer(GfxBufferKind.Indices16, 6, false);
                Device.Write(Fixed, 0, Bytes(6, seed), GfxWrite.Discard);
                Device.Bind(0, passing, GfxSampler.PointClamp);
                Device.Update(Page, new Rectangle(0, 0, 1, 1), Bytes(4, seed));
                Device.DrawInstanced(Instances, 1, 2);
                Device.Bind(0, Ui, GfxSampler.LinearClamp);
                Device.DrawInstanced(Instances, 0, 1);
                passing.Dispose();
                Fixed.Dispose();
                GfxRecorder.EndFrame(Device);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        public void ARecordedFrame_PlaysBackTheSameCalls(int skip)
        {
            var client = new Client();
            _ = new GfxRecorder(client.Device, _path, skip, 2);
            client.Load();

            if (skip != 0)
            {
                client.Device.CreateTexture(1, 1, GfxFormat.Rgba8).Dispose();
                client.Frame(8);
                client.Frame(9);
                Assert.Equal("forget", Take(client.Device)[^1]);
                client.Device.Calls.Add("forget");
            }

            client.Frame(1);
            client.Frame(2);
            List<string> expected = Take(client.Device);
            Assert.Equal((800, 600), GfxPlayer.Size(_path));

            RecordingGfxDevice other = New();
            var player = new GfxPlayer(other, _path);
            List<string> before = Take(other);

            if (skip == 0)
            {
                Assert.Empty(before);
            }
            else
            {
                Assert.Contains("target:32x16,BackBuffer,DepthStencil,preserve", before);
                Assert.DoesNotContain("texture:1x1,Rgba8", before);
            }

            int frames = 0;
            player.Play(() => frames++);
            Assert.Equal(expected, Take(other));
            Assert.Equal((2, 2), (player.Frames, frames));

            // again, with all that the frames themselves make
            player.Play(null);
            Assert.Equal(expected.Count(c => c.StartsWith("draw") || c.StartsWith("instances")), Take(other).Count(c => c.StartsWith("draw") || c.StartsWith("instances")));
            player.Dispose();
        }

        [Fact]
        public void TheContentsBeforeTheFirstFrame_AreInTheFile()
        {
            var client = new Client();
            _ = new GfxRecorder(client.Device, _path, 1, 1);
            client.Load();
            client.Frame(3);
            client.Frame(4);
            var expected = new byte[16 * 8 * 4];

            foreach ((Rectangle rect, byte[] data) in new[] { (new Rectangle(2, 1, 4, 5), Bytes(80, 1)), (new Rectangle(3, 2, 9, 2), Bytes(72, 2)), (new Rectangle(0, 0, 1, 1), Bytes(4, 3)) })
            {
                for (int y = 0; y < rect.Height; y++) Array.Copy(data, y * rect.Width * 4, expected, ((rect.Y + y) * 16 + rect.X) * 4, rect.Width * 4);
            }

            RecordingGfxDevice other = New();
            _ = new GfxPlayer(other, _path);
            Assert.Contains("data:" + Convert.ToHexString(expected), other.Calls);
            Assert.Contains("data:" + Convert.ToHexString(Bytes(30, 3)), other.Calls);
            Assert.Contains("data:" + Convert.ToHexString(Bytes(192, 3)), other.Calls);
        }

        [Fact]
        public void TheSizeOfTheBackBuffer_IsTheOneTheFramesWereDrawnAt()
        {
            var client = new Client();
            var log = new List<string>();
            _ = new GfxRecorder(client.Device, _path, 1, 1, log.Add);
            client.Load();
            client.Device.BackBuffer = new Rectangle(0, 0, 640, 480);
            client.Frame(3);
            client.Device.BackBuffer = new Rectangle(0, 0, 1024, 768); // after the last frame that is skipped
            client.Frame(4);
            Assert.Equal((1024, 768), GfxPlayer.Size(_path));
            Assert.Equal($"GfxRecorder: complete: 1 frames in {_path}", Assert.Single(log));
        }

        [Fact]
        public void AResizeWhileRecording_StopsIt_WithTheFramesBefore()
        {
            var client = new Client();
            var log = new List<string>();
            _ = new GfxRecorder(client.Device, _path, 0, 3, log.Add);
            client.Load();
            client.Frame(1);
            Take(client.Device);
            client.Device.BackBuffer = new Rectangle(0, 0, 640, 480);
            client.Frame(2);
            client.Frame(3);
            Assert.Equal($"GfxRecorder: stopped: the back buffer changed from 800x600 to 640x480; 1 of 3 frames in {_path}", Assert.Single(log));
            Assert.Equal((800, 600), GfxPlayer.Size(_path));
            RecordingGfxDevice other = New();
            using var player = new GfxPlayer(other, _path);
            int frames = 0;
            Take(other);
            player.Play(() => frames++);
            Assert.Equal((1, 1), (player.Frames, frames));
            Assert.Equal(2, Take(other).Count(c => c.StartsWith("instances")));
        }

        [Theory]
        [InlineData(1)] // only the last byte is missing
        [InlineData(17)] // the whole end, as when the client closed early
        [InlineData(100)]
        [InlineData(int.MaxValue)] // nothing was written
        public void ARecordingThatIsNotComplete_IsRefusedWithThatReason(int missing)
        {
            var client = new Client();
            _ = new GfxRecorder(client.Device, _path, 0, 1);
            client.Load();
            client.Frame(1);
            var all = new MemoryStream();

            using (var from = new GZipStream(File.OpenRead(_path), CompressionMode.Decompress)) from.CopyTo(all);

            using (var to = new GZipStream(File.Create(_path), CompressionLevel.Fastest)) to.Write(all.ToArray(), 0, Math.Max(0, (int)all.Length - missing));

            Assert.Contains("not complete", Assert.Throws<InvalidDataException>(() => new GfxPlayer(New(), _path)).Message);
            Assert.Contains("not complete", Assert.Throws<InvalidDataException>(() => GfxPlayer.Size(_path)).Message);
        }

        [Fact]
        public void AFileThatWasCutOff_IsRefusedWithThatReason()
        {
            var client = new Client();
            _ = new GfxRecorder(client.Device, _path, 0, 1);
            client.Load();
            client.Frame(1);
            byte[] bytes = File.ReadAllBytes(_path);
            File.WriteAllBytes(_path, bytes[..(bytes.Length / 2)]);
            Assert.Contains("not complete", Assert.Throws<InvalidDataException>(() => new GfxPlayer(New(), _path)).Message);
        }

        [Theory]
        [InlineData(null, 600, 60)]
        [InlineData("2+3", 2, 3)]
        [InlineData("3", 600, 3)]
        public void TheFramesToRecord_AreSkipAndCount_OrTheCountAlone(string text, int skip, int count)
        {
            var client = new Client();
            var log = new List<string>();
            Assert.NotNull(GfxRecorder.Create(client.Device, _path, text, log.Add));
            client.Load();

            for (int i = 0; i < skip + count; i++)
            {
                Assert.Empty(log);
                GfxRecorder.EndFrame(client.Device);
            }

            Assert.Contains($"complete: {count} frames", Assert.Single(log));
        }

        [Theory]
        [InlineData("x")]
        [InlineData("1+")]
        [InlineData("+1")]
        [InlineData("1+2+3")]
        [InlineData("5+0")]
        [InlineData("-1+2")]
        public void AnotherTextForTheFrames_IsLogged_AndNothingIsRecorded(string text)
        {
            var log = new List<string>();
            Assert.Null(GfxRecorder.Create(New(), _path, text, log.Add));
            Assert.Contains("nothing is recorded", Assert.Single(log));
        }

        [Fact]
        public void AnotherFile_IsRefused()
        {
            using (var file = new GZipStream(File.Create(_path), CompressionLevel.Fastest)) file.Write(new byte[40]);
            Assert.Throws<InvalidDataException>(() => new GfxPlayer(New(), _path));
        }
    }
}
#endif
