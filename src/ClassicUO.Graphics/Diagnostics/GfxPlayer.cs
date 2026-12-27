#if CUO_DEVTOOLS
// SPDX-License-Identifier: BSD-2-Clause
//
// Plays a file of GfxRecorder on any backend, as often as wanted.
// Lifetime: LONG-LIVED, with GfxRecorder.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics
{
    public sealed class GfxPlayer : IDisposable
    {
        private readonly GfxDevice _device;
        private readonly Dictionary<int, IDisposable> _resources = new();
        private readonly HashSet<int> _made = new(); // by the frames, so again each time they are played
        private readonly byte[] _frames;
        private byte[] _data; // where Take reads
        private int _at;

        // the start: the magic number and the version; the end: End, the frames, the width, the height and the magic number
        private const int Head = 8, Tail = 17;

        /// <summary>The size of the back buffer it was recorded with; the device's should be the same.</summary>
        /// <exception cref="InvalidDataException">As the constructor.</exception>
        public static (int Width, int Height) Size(string path)
        {
            Load(path, out int width, out int height, out _);

            return (width, height);
        }

        /// <summary>Makes the resources that existed before the first frame.</summary>
        /// <exception cref="InvalidDataException">Not a recording, one of another version, or one that is not complete.</exception>
        public GfxPlayer(GfxDevice device, string path)
        {
            _device = device;
            _data = Load(path, out _, out _, out int frames);
            Frames = frames;
            _at = Head;

            while ((GfxOp)_data[_at] != GfxOp.Frames)
            {
                Step(null);
            }

            _frames = _data.AsSpan(_at + 1, _data.Length - _at - Tail + 1).ToArray(); // up to End
            _data = null;
        }

        public int Frames { get; }

        public GfxTarget Target(int id) => _resources.TryGetValue(id, out IDisposable target) ? target as GfxTarget : null;

        /// <summary>The targets that exist now, by their number in the file.</summary>
        public IEnumerable<(int Id, GfxTarget Target)> Targets
        {
            get
            {
                foreach ((int id, IDisposable resource) in _resources)
                {
                    if (resource is GfxTarget target)
                    {
                        yield return (id, target);
                    }
                }
            }
        }

        /// <param name="endOfFrame">Where the client presents.</param>
        public void Play(Action endOfFrame)
        {
            foreach (int id in _made)
            {
                if (_resources.Remove(id, out IDisposable resource))
                {
                    resource.Dispose();
                }
            }

            _made.Clear();
            _data = _frames;
            _at = 0;

            while ((GfxOp)_data[_at] != GfxOp.End)
            {
                Step(endOfFrame);
            }
        }

        private static byte[] Load(string path, out int width, out int height, out int frames)
        {
            using var all = new MemoryStream();
            bool damaged = false;

            try
            {
                using var file = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
                file.CopyTo(all);
            }
            catch (InvalidDataException)
            {
                damaged = true; // not gzip, or cut off
            }

            byte[] data = all.ToArray();

            if (data.Length >= Head && (BitConverter.ToUInt32(data, 0) != GfxRecorder.Magic || BitConverter.ToInt32(data, 4) != GfxRecorder.Version))
            {
                throw new InvalidDataException($"Not a recording of this version: {path}");
            }

            if (damaged || data.Length < Head + Tail || data[^Tail] != (byte)GfxOp.End || BitConverter.ToUInt32(data, data.Length - 4) != GfxRecorder.Magic)
            {
                throw new InvalidDataException($"The recording is not complete (was the client closed before its last frame?) or is damaged: {path}");
            }

            frames = BitConverter.ToInt32(data, data.Length - 16);
            width = BitConverter.ToInt32(data, data.Length - 12);
            height = BitConverter.ToInt32(data, data.Length - 8);

            return data;
        }

        private T Take<T>() where T : unmanaged
        {
            T value = MemoryMarshal.Read<T>(_data.AsSpan(_at));
            _at += Unsafe.SizeOf<T>();

            return value;
        }

        private ReadOnlySpan<byte> TakeData()
        {
            int length = Take<int>();
            _at += length;

            return _data.AsSpan(_at - length, length);
        }

        private T Resource<T>() where T : class
        {
            int id = Take<int>();

            return id == 0 ? null : (T)_resources[id];
        }

        private void Add(int id, IDisposable resource)
        {
            _resources[id] = resource;

            if (_frames != null)
            {
                _made.Add(id);
            }
        }

        private void Step(Action endOfFrame)
        {
            var op = (GfxOp)_data[_at++];

            switch (op)
            {
                case GfxOp.Texture:
                    Add(Take<int>(), _device.CreateTexture(Take<int>(), Take<int>(), (GfxFormat)Take<byte>()));

                    break;

                case GfxOp.Target:
                    Add(Take<int>(), _device.CreateTarget(Take<int>(), Take<int>(), (GfxFormat)Take<byte>(), (GfxDepthBuffer)Take<byte>(), Take<byte>() != 0) ??
                        throw new InvalidOperationException(_device.TargetError));

                    break;

                case GfxOp.Buffer:
                    Add(Take<int>(), _device.CreateBuffer((GfxBufferKind)Take<byte>(), Take<int>(), Take<byte>() != 0));

                    break;

                case GfxOp.Dispose:
                {
                    int id = Take<int>();

                    // what was there before the first frame is needed when they are played again
                    if (_made.Remove(id) && _resources.Remove(id, out IDisposable resource))
                    {
                        resource.Dispose();
                    }

                    break;
                }

                case GfxOp.Update:
                    _device.Update(Resource<GfxTexture>(), Take<Rectangle>(), TakeData());

                    break;

                case GfxOp.Write:
                {
                    var buffer = Resource<GfxBuffer>();
                    int offset = Take<int>();
                    var mode = (GfxWrite)Take<byte>();
                    ReadOnlySpan<byte> data = TakeData();

                    if (buffer.Dynamic || !buffer.Written) // written by the first time the frames were played
                    {
                        _device.Write(buffer, offset, data, mode);
                    }

                    break;
                }

                case GfxOp.Contents:
                    Fill(Resource<GfxTarget>(), TakeData());

                    break;

                case GfxOp.Pass:
                    _device.BeginPass(Resource<GfxTarget>(), (GfxLoad)Take<byte>(), (GfxLoad)Take<byte>(), Take<GfxClear>());

                    break;

                case GfxOp.Clear:
                    _device.Clear((GfxClearParts)Take<int>(), Take<GfxClear>());

                    break;

                case GfxOp.Viewport:
                    _device.SetViewport(Take<Rectangle>());

                    break;

                case GfxOp.Scissor:
                    _device.SetScissor((GfxClip)Take<int>(), Take<Rectangle>());

                    break;

                case GfxOp.Pipeline:
                    _device.SetPipeline((GfxProgram)Take<byte>(), (GfxBlend)Take<byte>(), (GfxDepth)Take<byte>(), Take<byte>());

                    break;

                case GfxOp.Uniforms:
                    _device.SetUniforms(Take<GfxUniforms>());

                    break;

                case GfxOp.Bind:
                {
                    var texture = Resource<GfxTexture>();
                    _device.Bind(Take<byte>(), texture, (GfxSampler)Take<byte>());

                    break;
                }

                case GfxOp.DrawIndexed:
                    _device.DrawIndexed(Resource<GfxBuffer>(), Resource<GfxBuffer>(), Take<int>(), Take<int>());

                    break;

                case GfxOp.DrawInstanced:
                    _device.DrawInstanced(Resource<GfxBuffer>(), Take<int>(), Take<int>());

                    break;

                case GfxOp.Forget:
                    _device.ForgetState();

                    break;

                case GfxOp.EndFrame:
                    endOfFrame?.Invoke();

                    break;

                default:
                    throw new InvalidDataException($"Not an operation: {op}");
            }
        }

        // The interface has no upload to a target: its picture is drawn. Pixels of alpha 0 stay clear, whatever colour they had.
        private void Fill(GfxTarget target, ReadOnlySpan<byte> pixels)
        {
            using GfxTexture picture = _device.CreateTexture(target.Width, target.Height, GfxFormat.Rgba8);
            using GfxBuffer vertices = _device.CreateBuffer(GfxBufferKind.QuadVertices, 4 * 48, false);
            using GfxBuffer indices = _device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            _device.Update(picture, picture.Bounds, pixels);
            Span<float> corners = stackalloc float[4 * 12];
            corners.Clear();

            for (int i = 0; i < 4; i++)
            {
                Span<float> corner = corners.Slice(i * 12, 12);
                corner[6] = i & 1; // texture coordinates
                corner[7] = i >> 1;
                corner[0] = corner[6] * 2 - 1; // clip space
                corner[1] = 1 - corner[7] * 2;
                corner[11] = 1; // alpha, with hue mode 0
            }

            _device.Write(vertices, 0, MemoryMarshal.AsBytes(corners), GfxWrite.Discard);
            _device.Write(indices, 0, MemoryMarshal.AsBytes<ushort>([0, 1, 2, 1, 3, 2]), GfxWrite.Discard);
            _device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(default));
            _device.SetPipeline(GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
            _device.SetUniforms(new GfxUniforms { MatrixTransform = Matrix.Identity, WorldMatrix = Matrix.Identity, ViewportSize = new Vector2(target.Width, target.Height) });

            for (int slot = 0; slot < GfxDevice.TextureSlots; slot++)
            {
                _device.Bind(slot, slot < 3 ? picture : null, GfxSampler.PointClamp);
            }

            _device.DrawIndexed(vertices, indices, 0, 6);
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default); // the target can be sampled and disposed again
        }

        public void Dispose()
        {
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, default);

            foreach (IDisposable resource in _resources.Values)
            {
                resource.Dispose();
            }

            _resources.Clear();
        }
    }
}
#endif
