#if CUO_DEVTOOLS
// SPDX-License-Identifier: BSD-2-Clause
//
// Writes the GfxDevice calls and uploads of some frames to a file, which GfxPlayer plays on any backend: a speed or picture
// test without the client.
// Controls: CUO_GFX_RECORD=<file>, CUO_GFX_RECORD_FRAMES=<skip>+<count> (default 600+60).
// Lifetime: LONG-LIVED (a tool, no comparison with an old path).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    /// <summary>What a recording holds, each with its arguments behind it: see the methods of <see cref="GfxRecorder"/>.</summary>
    internal enum GfxOp : byte
    {
        Texture, Target, Buffer, Dispose, Update, Write, Contents, // resources
        Frames, // the resources that existed before are complete; the frames follow
        Pass, Clear, Viewport, Scissor, Pipeline, Uniforms, Bind, DrawIndexed, DrawInstanced, Forget,
        EndFrame, End
    }

    /// <summary>
    /// It keeps a copy of every texture and buffer from the start on, because the interface cannot read them back: as much
    /// memory again as they take. The file begins with what exists before the first recorded frame, then has the calls.
    /// Not recorded: read-backs, the depth and stencil that a target keeps from before the first frame, targets of floats, and
    /// what draws without GfxDevice (the GPU world renderer).
    /// </summary>
    public sealed class GfxRecorder
    {
        public const uint Magic = 0x52584647; // GFXR
        public const int Version = 1;

        private sealed class Resource
        {
            public int Id;
            public byte[] Data; // the copy; null for a target
            public Action<BinaryWriter> Make;
        }

        private readonly GfxDevice _device;
        private readonly string _path;
        private readonly Dictionary<IDisposable, Resource> _resources = new(ReferenceEqualityComparer.Instance);
        private readonly List<IDisposable> _gone = new();
        private readonly int _width, _height;
        private int _skip, _count, _nextId = 1;
        private BinaryWriter _file; // only while frames are recorded

        /// <param name="skip">Frames that end before the first one that is recorded.</param>
        public GfxRecorder(GfxDevice device, int width, int height, string path, int skip, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(skip);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
            (_device, _width, _height, _path, _skip, _count) = (device, width, height, path, skip, count);
            device.Recorder = this;

            if (skip == 0)
            {
                Start();
            }
        }

        // ---- for the client ----

        /// <summary>To be called before the device makes its first texture.</summary>
        [Conditional("CUO_DEVTOOLS")]
        public static void Attach(GfxDevice device, int width, int height)
        {
            string path = Environment.GetEnvironmentVariable("CUO_GFX_RECORD");

            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string[] frames = (Environment.GetEnvironmentVariable("CUO_GFX_RECORD_FRAMES") ?? "600+60").Split('+');
            _ = new GfxRecorder(device, width, height, path, int.Parse(frames[0], CultureInfo.InvariantCulture), int.Parse(frames[1], CultureInfo.InvariantCulture));
        }

        /// <summary>To be called after the last draw of a frame, before it is presented.</summary>
        [Conditional("CUO_DEVTOOLS")]
        public static void EndFrame(GfxDevice device) => device?.Recorder?.EndOfFrame();

        // ---- frames ----

        private void Start()
        {
            Prune();
            _file = new BinaryWriter(new GZipStream(File.Create(_path), CompressionLevel.Fastest));
            _file.Write(Magic);
            _file.Write(Version);
            _file.Write(_width);
            _file.Write(_height);
            _file.Write(_count);

            foreach ((IDisposable key, Resource resource) in _resources)
            {
                resource.Make(_file);

                if (key is GfxTarget target)
                {
                    if (target is { Format: not GfxFormat.R32F, SampleCount: 0 })
                    {
                        var pixels = new byte[target.Width * target.Height * 4];
                        _device.ReadPixels(target, target.Bounds, pixels);
                        Op(GfxOp.Contents, resource.Id);
                        Data(pixels);
                    }
                }
                else if (key is GfxTexture texture)
                {
                    WriteUpdate(resource, texture.Bounds, resource.Data);
                }
                else if (((GfxBuffer)key).Written || ((GfxBuffer)key).Dynamic)
                {
                    WriteWrite(resource, 0, resource.Data, GfxWrite.Discard);
                }
            }

            _file.Write((byte)GfxOp.Frames);
            _device.ForgetState(); // so that the frame sets all that it uses
        }

        private void EndOfFrame()
        {
            Prune();

            if (_file == null)
            {
                if (--_skip == 0)
                {
                    Start();
                }

                return;
            }

            _file.Write((byte)GfxOp.EndFrame);

            if (--_count == 0)
            {
                _file.Write((byte)GfxOp.End);
                _file.Dispose();
                _file = null;
                _device.Recorder = null;
            }
        }

        // resources do not tell when they are disposed; nothing can use them after that, so once a frame is early enough
        private void Prune()
        {
            foreach (IDisposable key in _resources.Keys)
            {
                if (key is GfxTexture { IsDisposed: true } or GfxBuffer { IsDisposed: true })
                {
                    _gone.Add(key);
                }
            }

            foreach (IDisposable key in _gone)
            {
                _resources.Remove(key, out Resource resource);

                if (_file != null)
                {
                    Op(GfxOp.Dispose, resource.Id);
                }
            }

            _gone.Clear();
        }

        // ---- the hooks of GfxDevice, each after the call succeeded ----

        internal void Texture(GfxTexture texture) =>
            Add(texture, new byte[texture.Width * texture.Height * GfxDevice.PixelSize(texture.Format)], (file, id) =>
            {
                file.Write((byte)GfxOp.Texture);
                file.Write(id);
                file.Write(texture.Width);
                file.Write(texture.Height);
                file.Write((byte)texture.Format);
            });

        internal void Target(GfxTarget target, GfxFormat format)
        {
            if (target != null)
            {
                Add(target, null, (file, id) =>
                {
                    file.Write((byte)GfxOp.Target);
                    file.Write(id);
                    file.Write(target.Width);
                    file.Write(target.Height);
                    file.Write((byte)format); // as asked for: BackBuffer is another one on another backend
                    file.Write((byte)target.DepthBuffer);
                    file.Write(target.Preserves);
                });
            }
        }

        internal void Buffer(GfxBuffer buffer) =>
            Add(buffer, new byte[buffer.SizeInBytes], (file, id) =>
            {
                file.Write((byte)GfxOp.Buffer);
                file.Write(id);
                file.Write((byte)buffer.Kind);
                file.Write(buffer.SizeInBytes);
                file.Write(buffer.Dynamic);
            });

        private void Add(IDisposable key, byte[] data, Action<BinaryWriter, int> make)
        {
            int id = _nextId++;
            var resource = new Resource { Id = id, Data = data, Make = file => make(file, id) };
            _resources.Add(key, resource);

            if (_file != null)
            {
                resource.Make(_file);
            }
        }

        internal void Update(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            if (!_resources.TryGetValue(texture, out Resource resource))
            {
                return;
            }

            int pixel = GfxDevice.PixelSize(texture.Format), row = rect.Width * pixel;

            for (int y = 0; y < rect.Height && resource.Data != null; y++)
            {
                data.Slice(y * row, row).CopyTo(resource.Data.AsSpan(((rect.Y + y) * texture.Width + rect.X) * pixel));
            }

            if (_file != null)
            {
                WriteUpdate(resource, rect, data);
            }
        }

        internal void Write(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            if (!_resources.TryGetValue(buffer, out Resource resource))
            {
                return;
            }

            data.CopyTo(resource.Data.AsSpan(offset));

            if (_file != null)
            {
                WriteWrite(resource, offset, data, mode);
            }
        }

        internal void Pass(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear)
        {
            if (_file != null)
            {
                Op(GfxOp.Pass, Id(target));
                _file.Write((byte)colour);
                _file.Write((byte)depthStencil);
                Values(clear);
            }
        }

        internal void Clear(GfxClearParts parts, in GfxClear clear)
        {
            if (_file != null)
            {
                Op(GfxOp.Clear, (int)parts);
                Values(clear);
            }
        }

        internal void Viewport(in Rectangle rect)
        {
            if (_file != null)
            {
                _file.Write((byte)GfxOp.Viewport);
                Values(rect);
            }
        }

        internal void Scissor(GfxClip clip, in Rectangle rect)
        {
            if (_file != null)
            {
                Op(GfxOp.Scissor, (int)clip);
                Values(rect);
            }
        }

        internal void Pipeline(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef)
        {
            if (_file != null)
            {
                Op(GfxOp.Pipeline, (int)program | (int)blend << 8 | (int)depth << 16 | stencilRef << 24);
            }
        }

        internal void Uniforms(in GfxUniforms uniforms)
        {
            if (_file != null)
            {
                _file.Write((byte)GfxOp.Uniforms);
                Values(uniforms);
            }
        }

        internal void Bind(int slot, GfxTexture texture, GfxSampler sampler)
        {
            if (_file != null)
            {
                Op(GfxOp.Bind, Id(texture));
                _file.Write((byte)slot);
                _file.Write((byte)sampler);
            }
        }

        internal void DrawIndexed(GfxBuffer vertices, GfxBuffer indices, int first, int count)
        {
            if (_file != null)
            {
                Op(GfxOp.DrawIndexed, Id(vertices));
                _file.Write(Id(indices));
                _file.Write(first);
                _file.Write(count);
            }
        }

        internal void DrawInstanced(GfxBuffer instances, int first, int count)
        {
            if (_file != null)
            {
                Op(GfxOp.DrawInstanced, Id(instances));
                _file.Write(first);
                _file.Write(count);
            }
        }

        internal void Forget() => _file?.Write((byte)GfxOp.Forget);

        // ---- the file ----

        private int Id(IDisposable resource) =>
            resource == null ? 0 : _resources.TryGetValue(resource, out Resource r) ? r.Id : throw new InvalidOperationException("The recorder was attached after this resource was made");

        private void Op(GfxOp op, int value)
        {
            _file.Write((byte)op);
            _file.Write(value);
        }

        private void WriteUpdate(Resource resource, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            Op(GfxOp.Update, resource.Id);
            Values(rect);
            Data(data);
        }

        private void WriteWrite(Resource resource, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            Op(GfxOp.Write, resource.Id);
            _file.Write(offset);
            _file.Write((byte)mode);
            Data(data);
        }

        private void Data(ReadOnlySpan<byte> data)
        {
            _file.Write(data.Length);
            _file.Write(data);
        }

        private void Values<T>(in T value) where T : unmanaged => _file.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)));
    }
}
#endif
