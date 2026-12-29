// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics;

public sealed class SdlGpuSmallBufferTests : IDisposable
{
    private readonly FakeSdlGpu _gpu = new() { InFlight = 8 };
    private readonly SdlGpuGfxDevice _device;
    private readonly SdlGpuTarget _target;
    private const int Size = 24 * 1024;

    public SdlGpuSmallBufferTests()
    {
        _device = new SdlGpuGfxDevice(_gpu, 1, 64, 32);
        _target = (SdlGpuTarget)_device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
        _device.SetPass(_target, new SDL_GPUColorTargetInfo { texture = _target.Handle, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE }, default);
    }

    private SdlGpuBuffer Buffer(int bytes = Size, bool dynamic = true, GfxBufferKind kind = GfxBufferKind.QuadVertices) =>
        (SdlGpuBuffer)_device.CreateBuffer(kind, bytes, dynamic);

    private (IntPtr Handle, uint Offset) Draw(SdlGpuBuffer buffer)
    {
        IntPtr pass = _device.Pass();
        _device.BindVertices(0, buffer);
        _gpu.Draw(pass);
        return _gpu.VertexBindings[^1];
    }

    private void Shared(SdlGpuBuffer a, SdlGpuBuffer b) => Assert.Equal(a.Handle, b.Handle);

    [Fact]
    public void SlotsAreDisjoint_FirstFit_AndOnlySmallDynamicQuadsShare()
    {
        var buffers = Enumerable.Range(0, 42).Select(_ => Buffer()).ToArray();
        foreach (var b in buffers) Shared(buffers[0], b);
        var slots = buffers.Select(Draw).ToArray();
        Assert.Equal(42, slots.Select(s => s.Offset).Distinct().Count());
        Assert.All(slots, s => Assert.Equal(0u, s.Offset % 4096));
        Assert.Equal(Enumerable.Range(0, 42).Select(i => (uint)(i * Size)), slots.Select(s => s.Offset));
        Assert.NotEqual(buffers[0].Handle, Buffer().Handle);
        Assert.NotEqual(buffers[0].Handle, Buffer(Size, false).Handle);
        Assert.NotEqual(buffers[0].Handle, Buffer(Size, kind: GfxBufferKind.Indices16).Handle);
        Assert.NotEqual(buffers[0].Handle, Buffer(262176).Handle);
        buffers[5].Dispose();
        _device.Submit();
        Assert.Equal(slots[5], Draw(Buffer()));
    }

    [Fact]
    public void PendingAppend_Discard_Release_Resize_AndReusePreserveEveryDraw()
    {
        var a = Buffer(); var b = Buffer();
        Shared(a, b);
        var expected = new List<byte[]>();
        for (int i = 0; i < 120; i++)
        {
            byte[] first = Enumerable.Repeat((byte)i, 96).ToArray();
            _device.Write(a, 0, first.AsSpan(0, 48), GfxWrite.Discard);
            _device.Write(a, 48, first.AsSpan(48), GfxWrite.Append);
            Draw(a); expected.Add(first);
            if (i % 3 == 0) { a.Dispose(); a = Buffer(i % 2 == 0 ? Size : Size * 2); }
            if (i % 7 == 0) _device.Submit();
        }
        _device.Submit(); _gpu.Finish();
        Assert.Equal(expected.Count, _gpu.Draws.Count);
        for (int i = 0; i < expected.Count; i++) Assert.Equal(expected[i], _gpu.Draws[i].Vertices[..96]);
        Assert.DoesNotContain(_gpu.Calls, c => c.StartsWith("upload:") && c.EndsWith(" cycle"));

        // The pending run owns a native destination, even if its former managed owner changes both handle and slot.
        using var uploads = new SdlGpuUploads(new SdlGpuCalls(_gpu), 1);
        var other = Buffer(kind: GfxBufferKind.Indices16);
        byte[] pending = Enumerable.Repeat((byte)0xE7, 48).ToArray();
        var saved = (a.Handle, a.Offset);
        uploads.Write(a, 0, pending, false);
        Draw(a);
        try
        {
            (a.Handle, a.Offset) = (other.Handle, a.Offset + 4096);
            uploads.Submit(); _device.Submit(); _gpu.Finish();
            Assert.Equal(pending, _gpu.Draws[^1].Vertices[..48]);
        }
        finally { (a.Handle, a.Offset) = saved; }
    }

    [Theory]
    [InlineData(1)] [InlineData(917)] [InlineData(8123)]
    public void RandomOperationsMatchIndependentDrawModel(int seed)
    {
        var random = new Random(seed);
        var buffers = new SdlGpuBuffer[12];
        var contents = new byte[12][];
        var expected = new List<byte[]>();
        for (int i = 0; i < 12; i++) { buffers[i] = Buffer(); contents[i] = []; }
        Shared(buffers[0], buffers[1]);
        for (int step = 0; step < 1800; step++)
        {
            int n = random.Next(12), op = random.Next(7);
            if (op == 0) { buffers[n].Dispose(); buffers[n] = Buffer(48 * random.Next(1, 3000)); contents[n] = []; }
            else if (op is 1 or 2 or 3)
            {
                bool append = op == 1 && contents[n].Length + 48 <= buffers[n].SizeInBytes;
                byte[] data = new byte[48]; random.NextBytes(data);
                _device.Write(buffers[n], append ? contents[n].Length : 0, data, append ? GfxWrite.Append : GfxWrite.Discard);
                contents[n] = append ? contents[n].Concat(data).ToArray() : data;
            }
            else if (op == 4 && contents[n].Length != 0) { Draw(buffers[n]); expected.Add((byte[])contents[n].Clone()); }
            else if (op == 5) _device.Submit();
        }
        _device.Submit(); _gpu.Finish();
        Assert.Equal(expected.Count, _gpu.Draws.Count);
        for (int i = 0; i < expected.Count; i++) Assert.Equal(expected[i], _gpu.Draws[i].Vertices[..expected[i].Length]);
    }

    [Fact]
    public void EmptyBlocksRelease_ExceptOneSpare()
    {
        long baseline = _gpu.BufferBytes;
        var buffers = Enumerable.Range(0, 130).Select(_ => Buffer()).ToArray();
        Shared(buffers[0], buffers[1]);
        foreach (var b in buffers) b.Dispose();
        _device.Submit(); _gpu.Finish();
        Assert.Equal(baseline + (1 << 20), _gpu.BufferBytes);
        Assert.Equal((0L, 1L << 20, 1), _device.BufferMemory);
        var spare = Buffer();
        Assert.Equal(buffers[0].Handle, spare.Handle);
    }

    [Fact]
    public void FailedBlock_ThrowsForANewBuffer_AndRefusesADiscard()
    {
        var a = Buffer(); var b = Buffer(); Shared(a, b);
        for (int i = 2; i < 42; i++) Buffer();
        _gpu.NoBufferFor = size => size == 1 << 20;
        Assert.Contains("fake reason", Assert.Throws<InvalidOperationException>(() => Buffer()).Message);
        Assert.Equal((a.Handle, 0u), Draw(a));
        Assert.False(_device.Write(a, 0, new byte[48], GfxWrite.Discard));
        Assert.Contains("fake reason", _device.WriteError);
        Assert.Equal((a.Handle, 0u), Draw(a));
        _gpu.NoBufferFor = _ => false;
        Assert.True(_device.Write(a, 0, new byte[48], GfxWrite.Discard));
        Assert.Null(_device.WriteError);
        Assert.NotEqual((b.Handle, 0u), Draw(a));
    }

    [Fact]
    public void SkippedFramesFreeWhatWasReleased_ButNotUnderRecordedDraws()
    {
        var buffers = Enumerable.Range(0, 1129).Select(_ => Buffer()).ToArray();
        _device.Submit();
        Draw(buffers[0]);
        foreach (var b in buffers) b.Dispose();
        _device.FreeWithoutPresent();
        Assert.Equal(27, _device.BufferMemory.BlockCount);
        _device.Submit();
        Assert.Equal(1, _device.BufferMemory.BlockCount);

        buffers = Enumerable.Range(0, 1129).Select(_ => Buffer()).ToArray();
        foreach (var b in buffers) b.Dispose();
        _device.FreeWithoutPresent();
        Assert.Equal(1, _device.BufferMemory.BlockCount);
        Assert.Empty(_gpu.Errors);
    }

    [Fact]
    public void ALostDeviceStillReportsItsBlocks()
    {
        Buffer();
        long held = _device.MemoryHeld();
        _device.NoteLoss("test");
        Assert.Equal(held, _device.MemoryHeld());
        var next = new SdlGpuGfxDevice(new FakeSdlGpu(), 2, 64, 32);
        next.MakeAllOf(_device); _device.Take(next);
        Assert.Equal(held, _device.MemoryHeld());
    }

    [Fact]
    public void DrawWithoutWriteProtectsSlot_AndSubmitAllowsDiscardToKeepIt()
    {
        var a = Buffer(); var b = Buffer(); Shared(a, b);
        var before = Draw(a);
        _device.Write(a, 0, new byte[48], GfxWrite.Discard);
        Assert.NotEqual(before, Draw(a));
        _device.Submit();
        var after = Draw(a);
        _device.Submit();
        _device.Write(a, 0, new byte[48], GfxWrite.Discard);
        Assert.Equal(after, Draw(a));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EndCommandsAndMinimisedPresentFreeRetiredSlots(bool minimised)
    {
        var gpu = new FakeSdlGpu();
        gpu.ClaimWindow(1, 5);
        using var device = new SdlGpuGfxDevice(new SdlGpuCalls(gpu), 1, 64, 32, 5);
        var a = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, Size, true);
        var b = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, Size, true);
        Assert.Equal(a.Handle, b.Handle);
        for (int i = 0; i < 100; i++)
        {
            device.Write(a, 0, new byte[48], GfxWrite.Discard);
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(Microsoft.Xna.Framework.Vector4.Zero));
            if (minimised) { gpu.Minimised = true; device.Present(out _); }
            else device.EndCommands();
        }
        Assert.Equal(1 << 20, gpu.BufferBytes - 32);
        Assert.Contains("submit:uploads", gpu.Calls);
        Assert.Empty(gpu.Errors);
    }

    [Fact]
    public void DiscardsWithoutPresentStayBounded_And1129MeshesFitUnder32MiB()
    {
        long baseline = _gpu.BufferBytes;
        var a = Buffer(); var b = Buffer(); Shared(a, b);
        byte[] data = new byte[48];
        for (int i = 0; i < 10000; i++) _device.Write(a, 0, data, GfxWrite.Discard);
        Assert.True(_gpu.BufferBytes - baseline <= 2 << 20);
        a.Dispose(); b.Dispose(); _device.Submit(); _gpu.Finish();
        var meshes = Enumerable.Range(0, 1129).Select(_ => Buffer()).ToArray();
        Assert.Equal(Size, meshes[0].SizeInBytes);
        Assert.Equal(27L << 20, _gpu.BufferBytes - baseline);
        Assert.Equal((1129L * Size, 27L << 20, 27), _device.BufferMemory);
    }

    [Fact]
    public void LossForgetsBlocks_AndRecreatesSharedSlots()
    {
        var a = Buffer(); var b = Buffer(); Shared(a, b);
        _device.Write(a, 0, new byte[48], GfxWrite.Discard); Draw(a); a.Dispose();
        _device.NoteLoss("test");
        var c = Buffer();
        var gpu = new FakeSdlGpu();
        var next = new SdlGpuGfxDevice(gpu, 2, 64, 32);
        next.MakeAllOf(_device); _device.Take(next);
        Shared(b, c);
        Assert.False(b.HasContent || c.HasContent);
        _device.Write(b, 0, new byte[48], GfxWrite.Discard);
        _device.Submit(); _device.Dispose();
        Assert.Empty(gpu.Errors); Assert.Equal(0, gpu.Alive);
    }

    [Fact]
    public void WarmSharedDiscardsAndDrawsAllocateNothing()
    {
        Shared(Buffer(), Buffer());
        using var device = new SdlGpuGfxDevice(new SilentSdlGpu(), 1, 64, 32);
        var b = (SdlGpuBuffer)device.CreateBuffer(GfxBufferKind.QuadVertices, Size, true);
        var t = (SdlGpuTarget)device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
        byte[] data = new byte[96];
        AllocationAssert.Zero(() =>
        {
            device.SetPass(t, new SDL_GPUColorTargetInfo { texture = t.Handle }, default);
            device.Pass();
            for (int i = 0; i < 100; i++)
            {
                device.Write(b, 0, data.AsSpan(0, 48), GfxWrite.Discard);
                device.Write(b, 48, data.AsSpan(48), GfxWrite.Append);
                device.BindVertices(0, b);
            }
            device.Submit();
        }, operationsPerBatch: 20);
    }

    public void Dispose()
    {
        _device.Dispose();
        Assert.Empty(_gpu.Errors);
    }
}
