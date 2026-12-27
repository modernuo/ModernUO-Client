// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    // The passes, the state and the draws. The calls that set something only write it down; the next draw sends what differs from
    // what the open pass has.
    public sealed unsafe partial class SdlGpuGfxDevice
    {
        [Flags]
        private enum Changes
        {
            Pipeline = 1, Viewport = 2, Clip = 4, Textures = 8, Uniforms = 16,

            /// <summary>What a new pass has not.</summary>
            Pass = Pipeline | Viewport | Clip | Textures,
            All = Pass | Uniforms
        }

        private struct Slot
        {
            public IntPtr Texture; // zero: none, and then the dummy is bound
            public GfxSampler Sampler;
        }

        private SdlGpuPipelines _pipelines;
        private readonly IntPtr[] _samplers = new IntPtr[2]; // in the order of GfxSampler
        private SdlGpuTexture _dummy;
        private SdlGpuBuffer _corners;

        // ---- the pass ----
        private SdlGpuTarget _target;                  // null: the back buffer
        private SDL_GPUColorTargetInfo _colour;        // how the pass begins, or begins again
        private SDL_GPUDepthStencilTargetInfo _depth;  // without a texture: none
        private IntPtr _pass;                          // zero: not open

        // ---- what the next draw wants ----
        private Changes _changes = Changes.All; // may differ from what is set
        private int _state, _targetKey;
        private GfxProgram _program;
        private bool _usesStencil;
        private byte _stencil;
        private Rectangle _viewport, _clip;
        private readonly Slot[] _slots = new Slot[TextureSlots];
        private GfxUniforms _uniforms;
        private bool _newForVertices = true, _newForPixels = true; // of the uniforms: that stage has other ones, or none

        // ---- what the open pass has ----
        private readonly Bound[] _vertices = new Bound[3];
        private Bound _indices;
        private int _setPipeline, _setStencil; // -1: none
        private Rectangle _setViewport, _setClip;
        private readonly Slot[] _setSlots = new Slot[TextureSlots]; // without a texture: nothing

        // in the constructor, after the uploads are there
        private void CreateDrawing()
        {
            // a window whose format has no pipelines gets the copy
            SDL_GPUTextureFormat window = _alwaysCopies ? default : _api.WindowFormat(_device, _window);
            _pipelines = new SdlGpuPipelines(_api, _device, _depthFormat, _depthStencilFormat, window) { FailedToBuild = _uploads.Failed };

            for (int i = 0; i < _samplers.Length; i++)
            {
                SDL_GPUFilter filter = i == (int)GfxSampler.LinearClamp ? SDL_GPUFilter.SDL_GPU_FILTER_LINEAR : SDL_GPUFilter.SDL_GPU_FILTER_NEAREST;
                const SDL_GPUSamplerAddressMode Clamp = SDL_GPUSamplerAddressMode.SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE;
                _samplers[i] = _api.CreateSampler(_device, new SDL_GPUSamplerCreateInfo { min_filter = filter, mag_filter = filter, address_mode_u = Clamp, address_mode_v = Clamp, address_mode_w = Clamp });

                if (_samplers[i] == IntPtr.Zero)
                {
                    throw new InvalidOperationException($"No sampler: {_api.Error}");
                }
            }

            _dummy = (SdlGpuTexture)CreateTextureCore(1, 1, GfxFormat.Rgba8);
            UpdateCore(_dummy, new Rectangle(0, 0, 1, 1), stackalloc byte[4]);
            ReadOnlySpan<byte> corners = MemoryMarshal.AsBytes(SdlGpuPipelines.Corners);
            // its kind has no name in the interface, and nobody outside sees it
            _corners = (SdlGpuBuffer)CreateBufferCore(GfxBufferKind.QuadVertices, corners.Length, false);
            WriteCore(_corners, 0, corners, GfxWrite.Discard);

            // at once: a frame that is lost later must not take them with it
            if (!_uploads.Submit())
            {
                throw new InvalidOperationException($"The first upload failed: {SubmitError}");
            }

            _uploadedBefore = _uploads.Bytes;
            SetTarget(null, GfxLoad.Discard, GfxLoad.Discard, default);
        }

        private void DisposeDrawing()
        {
            _pipelines?.Dispose();
            _corners?.Dispose();
            _dummy?.Dispose();

            foreach (IntPtr sampler in _samplers)
            {
                if (sampler != IntPtr.Zero)
                {
                    _api.ReleaseSampler(_device, sampler);
                }
            }
        }

#if CUO_DEVTOOLS
        /// <summary>Gets each pipeline that is built during play, once.</summary>
        internal Action<string> Log { get => _pipelines.Log; set => _pipelines.Log = value; }
#endif

        public override Rectangle Viewport => _viewport;

        protected override string PrepareLandClipCore() => _pipelines.BuildLandClip();

        // ---- passes ----

        private static SDL_GPULoadOp Load(GfxLoad load) => load switch
        {
            GfxLoad.Keep => SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD,
            GfxLoad.Clear => SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
            _ => SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE
        };

        private static SDL_FColor Colour(in Vector4 colour) => new() { r = colour.X, g = colour.Y, b = colour.Z, a = colour.W };

        protected override void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current) =>
            SetTarget((SdlGpuTarget)target, colour, depthStencil, clear);

        // All is stored, also depth and stencil on a target that does not preserve: the pass may have to begin again.
        private void SetTarget(SdlGpuTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear)
        {
            SdlGpuTarget drawn = target ?? _backBuffer;
            var colourInfo = new SDL_GPUColorTargetInfo { texture = drawn.Handle, load_op = Load(colour), store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, clear_color = Colour(clear.Colour) };
            var depthInfo = new SDL_GPUDepthStencilTargetInfo
            {
                texture = drawn.DepthHandle, clear_depth = clear.Depth, clear_stencil = (byte)clear.Stencil, load_op = Load(depthStencil), stencil_load_op = Load(depthStencil),
                store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE, stencil_store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
            };
            SetPass(target, colourInfo, depthInfo);
        }

        /// <summary>Makes the target (null: the back buffer) current. The pass opens at the first <see cref="Pass"/>, with these
        /// load operations; if something ends it before the next call here, it opens again and loads what was there, so the
        /// store operations must keep it.</summary>
        internal void SetPass(SdlGpuTarget target, in SDL_GPUColorTargetInfo colour, in SDL_GPUDepthStencilTargetInfo depth)
        {
            if (_target == null && _pass == IntPtr.Zero)
            {
                LeaveBackBuffer();
            }

            EndPass();
            _target = target;
            _colour = colour;
            _depth = depth;
            SdlGpuTarget drawn = target ?? _backBuffer;
            _targetKey = SdlGpuPipelines.Target(drawn.Format, drawn.DepthBuffer);
            _viewport = _clip = drawn.Bounds;
        }

        // Nothing was drawn in this pass on the back buffer. A clear of its colour counts all the same (GfxDevice.BeginPass), but
        // it must not wait for the window here: the client says "the back buffer" to leave a target.
        private void LeaveBackBuffer()
        {
            if (_colour.load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR)
            {
                if (_alwaysCopies || _reads || _way is Way.Window or Way.Copy)
                {
                    return; // no wait: the end of the pass does it
                }

                _stale = _gone = true; // what a present or a read would find is the picture before it
            }

            ForgetClears();
        }

        // The colour of the back buffer, or of the window's texture in its place, has contents that were drawn or cleared; or it
        // has none any more. Every pass on it and its first draw say so here.
        private void Picture(bool there)
        {
            _stale = !there || _way == Way.Window;
            _gone = !there;
            _written = there && _way == Way.Window;
        }

        private void ForgetClears() => _colour.load_op = _depth.load_op = _depth.stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE;

        // The back buffer is another one: the pass on it goes on there, where nothing is to load.
        private void MovePass()
        {
            CloseRender();
            _colour.texture = _backBuffer.Handle;
            _depth.texture = _backBuffer.DepthHandle;
            _colour.load_op = Fresh(_colour.load_op);
            _depth.load_op = Fresh(_depth.load_op);
            _depth.stencil_load_op = Fresh(_depth.stencil_load_op);
            _viewport = _clip = _backBuffer.Bounds;
            _changes |= Changes.Viewport | Changes.Clip;

            static SDL_GPULoadOp Fresh(SDL_GPULoadOp load) => load == SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD ? SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE : load;
        }

        // Before the first draw of the pass the clear is added to how it begins. After it SDL has no clear, so the pass ends and
        // begins again, loading the other parts.
        protected override void ClearCore(GfxClearParts parts, in GfxClear clear)
        {
            GfxDepthBuffer has = (_target ?? _backBuffer).DepthBuffer;

            if (has != GfxDepthBuffer.DepthStencil)
            {
                parts &= has == GfxDepthBuffer.None ? GfxClearParts.Colour : ~GfxClearParts.Stencil;
            }

            if (parts == 0)
            {
                return;
            }

            CloseRender();

            if ((parts & GfxClearParts.Colour) != 0)
            {
                _colour.load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR;
                _colour.clear_color = Colour(clear.Colour);
            }

            if ((parts & GfxClearParts.Depth) != 0)
            {
                _depth.load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR;
                _depth.clear_depth = clear.Depth;
            }

            if ((parts & GfxClearParts.Stencil) != 0)
            {
                _depth.stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR;
                _depth.clear_stencil = (byte)clear.Stencil;
            }
        }

        /// <summary>The open render pass; zero when SDL gives no command buffer.</summary>
        internal IntPtr Pass()
        {
            if (_pass == IntPtr.Zero)
            {
                OpenPass();
            }

            return _pass;
        }

        private void OpenPass()
        {
            IntPtr commands = Commands();

            if (commands == IntPtr.Zero)
            {
                return;
            }

            if (_target == null)
            {
                if (_way == Way.Unknown)
                {
                    ChooseWay();
                }

                if (_way == Way.Dropped)
                {
                    ForgetClears(); // or the submit would ask for the window again
                    Picture(false);

                    return;
                }

                _colour.texture = _way == Way.Window ? _windowTexture : _backBuffer.Handle;
                _targetKey = _way == Way.Window ? _pipelines.WindowTarget : SdlGpuPipelines.Target(GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil);
            }

            if (_clearValues && _colour.load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR && _colour.texture != _windowTexture)
            {
                LearnClear(_target ?? _backBuffer);
            }

            fixed (SDL_GPUColorTargetInfo* colour = &_colour)
            fixed (SDL_GPUDepthStencilTargetInfo* depth = &_depth)
            {
                _pass = _api.BeginRender(commands, colour, depth->texture == IntPtr.Zero ? null : depth);
            }

            if (_target == null && _colour.load_op != SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD)
            {
                Picture(_colour.load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR && _pass != IntPtr.Zero); // else not before a draw
            }

            // a new pass has nothing bound; the viewport and the clip are the whole target (SDL_BeginGPURenderPass)
            Array.Clear(_vertices);
            Array.Clear(_setSlots);
            _indices = default;
            _setPipeline = _setStencil = -1;
            _setViewport = _setClip = (_target ?? _backBuffer).Bounds;
            _changes |= Changes.Pass;

            _colour.load_op = _depth.load_op = _depth.stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
            _colour.cycle = _depth.cycle = false;
        }

        // A target that was cleared to the same other colour some frames in a row is made again for that one: the light target has
        // the colour of the hour. The clear replaces all of the old texture's contents.
        private void LearnClear(SdlGpuTarget target)
        {
            const int Frames = 8;
            SDL_FColor clear = _colour.clear_color;

            if (Same(clear, target.ClearColour))
            {
                target.OtherClears = 0;

                return;
            }

            target.OtherClears = Same(clear, target.LastClear) ? target.OtherClears + 1 : 1;
            target.LastClear = clear;

            if (target.OtherClears != Frames) // more: there was no memory
            {
                return;
            }

            IntPtr texture = NewTexture(target.Width, target.Height, Format(target.Format), ColourTarget, clear);

            if (texture == IntPtr.Zero)
            {
                _api.ClearError(); // the old one does it as well

                return;
            }

            IntPtr old = target.Handle;
            target.Handle = _colour.texture = texture;
            target.ClearColour = clear;

            for (int i = 0; i < TextureSlots; i++)
            {
                if (_slots[i].Texture == old)
                {
                    _slots[i].Texture = texture;
                }
            }

            _uploads.BeforeRelease(old);
            ReleaseTexture(old);

            static bool Same(in SDL_FColor a, in SDL_FColor b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        /// <summary>SDL allows no copy, no foreign pass and no submit while one is open. It forgets all state with it. A clear that
        /// no draw came after is done here.</summary>
        internal void EndPass()
        {
            const SDL_GPULoadOp Clear = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR;

            if (_pass == IntPtr.Zero && (_colour.load_op == Clear || _depth.texture != IntPtr.Zero && (_depth.load_op == Clear || _depth.stencil_load_op == Clear)))
            {
                OpenPass();
            }

            CloseRender();
        }

        private void CloseRender()
        {
            if (_pass != IntPtr.Zero)
            {
                _api.EndRender(_pass);
                _pass = IntPtr.Zero;
                _changes |= Changes.Pass;
            }
        }

        // ---- state ----

        protected override void SetViewportCore(in Rectangle rect)
        {
            _viewport = rect;
            _changes |= Changes.Viewport;
        }

        protected override void SetScissorCore(GfxClip clip, in Rectangle rect)
        {
            Rectangle bounds = TargetBounds;

            if (clip == GfxClip.Rect)
            {
                // cut to the target: Vulkan and Metal refuse one that reaches over it
                int x = Math.Min(rect.X, bounds.Width), y = Math.Min(rect.Y, bounds.Height);
                bounds = new Rectangle(x, y, Math.Min(rect.Width, bounds.Width - x), Math.Min(rect.Height, bounds.Height - y));
            }

            _clip = bounds;
            _changes |= Changes.Clip;
        }

        /// <exception cref="NotSupportedException">The program is HueGeo, which is not ported.</exception>
        protected override void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known)
        {
            if (program == GfxProgram.HueGeo)
            {
                throw new NotSupportedException($"The SDL_GPU backend has no program {program}");
            }

            _program = program;
            _state = SdlGpuPipelines.State(program, blend, depth);
            _usesStencil = SdlGpuPipelines.UsesStencil(depth);
            _stencil = (byte)stencilRef;
            _changes |= Changes.Pipeline;
        }

        // Which stage reads what: SdlGpuUniforms and HueSprite.hlsl. By bytes: a NaN equals itself.
        protected override void SetUniformsCore(in GfxUniforms uniforms, bool known)
        {
            const int Viewport = 128, Pixels = 144, LandCameraQ = 148; // offsets in GfxUniforms
            ReadOnlySpan<byte> old = MemoryMarshal.AsBytes(new ReadOnlySpan<GfxUniforms>(in _uniforms)), wanted = MemoryMarshal.AsBytes(new ReadOnlySpan<GfxUniforms>(in uniforms));

            if (wanted.SequenceEqual(old))
            {
                return;
            }

            _newForVertices |= !wanted.Slice(0, Viewport + 8).SequenceEqual(old.Slice(0, Viewport + 8)) || !wanted.Slice(LandCameraQ).SequenceEqual(old.Slice(LandCameraQ));
            _newForPixels |= !wanted.Slice(Viewport, Pixels - Viewport).SequenceEqual(old.Slice(Viewport, Pixels - Viewport));
            _uniforms = uniforms;
            _changes |= Changes.Uniforms;
        }

        protected override void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known)
        {
            if (!sameTexture || _slots[slot].Sampler != sampler)
            {
                _slots[slot] = new Slot { Texture = texture == null ? IntPtr.Zero : Handle(texture), Sampler = sampler };
                _changes |= Changes.Textures;
            }
        }

        // For a buffer that goes. SDL keeps the memory for the commands, but not the object behind the handle, and its Direct3D 12
        // driver reads that again at the next draw if any slot was bound since (SDL_gpu_d3d12.c, vertexBufferViews). It forgets
        // the slots with the pass. Textures are bound by their descriptors, which stay.
        private void EndPassWith(SdlGpuBuffer buffer)
        {
            if (_pass != IntPtr.Zero && (_indices.Buffer == buffer || _vertices[0].Buffer == buffer || _vertices[1].Buffer == buffer || _vertices[2].Buffer == buffer))
            {
                CloseRender();
            }
        }

        // SDL may give the handle to the next texture, which must not count as bound then
        private void Unbind(IntPtr texture)
        {
            for (int i = 0; i < TextureSlots; i++)
            {
                if (_slots[i].Texture == texture)
                {
                    _slots[i].Texture = IntPtr.Zero;
                }

                if (_setSlots[i].Texture == texture)
                {
                    _setSlots[i].Texture = IntPtr.Zero;
                    _changes |= Changes.Textures;
                }
            }
        }

        // ---- draws ----

        /// <returns>False: there is no pass or no pipeline, and nothing may be drawn.</returns>
        private bool Apply()
        {
            IntPtr pass = Pass();

            if (pass == IntPtr.Zero)
            {
                return false;
            }

            Changes changes = _changes;

            if ((changes & Changes.Pipeline) != 0)
            {
                int key = _state | _targetKey;

                if (_setPipeline != key)
                {
                    IntPtr pipeline = _pipelines.Get(key);

                    if (pipeline == IntPtr.Zero)
                    {
                        return false;
                    }

                    _api.BindPipeline(pass, pipeline);

                    if (_setPipeline < 0 || ((_setPipeline ^ key) & SdlGpuPipelines.ProgramMask) != 0)
                    {
                        GfxCounters.Programs++;
                        changes |= Changes.Textures; // it may read more slots
                    }

                    _setPipeline = key;
                }

                if (_usesStencil && _setStencil != _stencil)
                {
                    _api.SetStencilReference(pass, _stencil);
                    _setStencil = _stencil;
                }
            }

            if ((changes & Changes.Viewport) != 0 && _setViewport != _viewport)
            {
                _api.SetViewport(pass, new SDL_GPUViewport { x = _viewport.X, y = _viewport.Y, w = _viewport.Width, h = _viewport.Height, max_depth = 1f });
                _setViewport = _viewport;
            }

            if ((changes & Changes.Clip) != 0 && _setClip != _clip)
            {
                _api.SetScissor(pass, new SDL_Rect { x = _clip.X, y = _clip.Y, w = _clip.Width, h = _clip.Height });
                _setClip = _clip;
            }

            if ((changes & Changes.Uniforms) != 0)
            {
                PushUniforms();
            }

            if ((changes & Changes.Textures) != 0)
            {
                BindTextures(pass);
            }

            if (_target == null && (changes & Changes.Pipeline) != 0) // which a new pass always has
            {
                Picture(true);
            }

            _changes = 0;

            return true;
        }

        private void PushUniforms()
        {
            var uniforms = new SdlGpuUniforms(_uniforms);

            if (_newForVertices)
            {
                _api.PushVertexUniforms(_commands, &uniforms, (uint)sizeof(SdlGpuUniforms));
            }

            if (_newForPixels)
            {
                _api.PushPixelUniforms(_commands, &uniforms, (uint)sizeof(SdlGpuUniforms));
            }

            _newForVertices = _newForPixels = false;
            GfxCounters.Applies++;
        }

        // the slots from the first to the last that differs, in one call
        private void BindTextures(IntPtr pass)
        {
            int count = SdlGpuPipelines.Samplers(_program), first = count, last = -1;
            SDL_GPUTextureSamplerBinding* bindings = stackalloc SDL_GPUTextureSamplerBinding[TextureSlots];

            for (int i = 0; i < count; i++)
            {
                Slot wanted = _slots[i];

                if (wanted.Texture == IntPtr.Zero)
                {
                    wanted.Texture = _dummy.Handle;
                }

                bindings[i] = new SDL_GPUTextureSamplerBinding { texture = wanted.Texture, sampler = _samplers[(int)wanted.Sampler] };
                ref Slot set = ref _setSlots[i];

                if (set.Texture != wanted.Texture || set.Sampler != wanted.Sampler)
                {
                    set = wanted;
                    first = Math.Min(first, i);
                    last = i;
                }
            }

            if (last >= 0)
            {
                _api.BindPixelTextures(pass, (uint)first, bindings + first, (uint)(last - first + 1));
            }
        }

        /// <summary>For the open pass, before a draw. Again after a <see cref="GfxWrite.Discard"/>: the pass keeps the memory
        /// that the buffer had when it was bound.</summary>
        internal void BindVertices(int slot, SdlGpuBuffer buffer)
        {
            ref Bound bound = ref _vertices[slot];

            if (_pass != IntPtr.Zero && (bound.Buffer != buffer || bound.Cycles != buffer.Cycles))
            {
                (bound.Buffer, bound.Cycles) = (buffer, buffer.Cycles);
                var binding = new SDL_GPUBufferBinding { buffer = buffer.Handle };
                _api.BindVertexBuffers(_pass, (uint)slot, &binding, 1);
                GfxCounters.VertexBuffers++;
            }
        }

        internal void BindIndices(SdlGpuBuffer buffer)
        {
            if (_pass != IntPtr.Zero && (_indices.Buffer != buffer || _indices.Cycles != buffer.Cycles))
            {
                (_indices.Buffer, _indices.Cycles) = (buffer, buffer.Cycles);
                _api.BindIndexBuffer(_pass, new SDL_GPUBufferBinding { buffer = buffer.Handle });
            }
        }

        // The first instances of a pass. SDL's Vulkan driver binds from slot 0 up to the last, so none of them may be empty.
        private void BindInstances(SdlGpuBuffer buffer)
        {
            SDL_GPUBufferBinding* bindings = stackalloc SDL_GPUBufferBinding[3];

            // a quad buffer that was bound and discarded since gets its new memory here, and once more at its next draw, where
            // SDL finds it unchanged
            bindings[SdlGpuPipelines.QuadSlot].buffer = _vertices[SdlGpuPipelines.QuadSlot].Buffer is { IsDisposed: false } quads ? quads.Handle : _corners.Handle;
            bindings[SdlGpuPipelines.InstanceSlot].buffer = buffer.Handle;
            bindings[SdlGpuPipelines.CornerSlot].buffer = _corners.Handle;
            _api.BindVertexBuffers(_pass, 0, bindings, 3);
            _vertices[SdlGpuPipelines.InstanceSlot] = new Bound { Buffer = buffer, Cycles = buffer.Cycles };
            _vertices[SdlGpuPipelines.CornerSlot] = new Bound { Buffer = _corners };
            GfxCounters.VertexBuffers++;
        }

        protected override void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            if (_changes != 0 && !Apply())
            {
                return;
            }

            BindVertices(SdlGpuPipelines.QuadSlot, (SdlGpuBuffer)vertices);
            BindIndices((SdlGpuBuffer)indices);
            _api.DrawIndexed(_pass, (uint)indexCount, (uint)firstIndex);
        }

        protected override void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count)
        {
            if (_changes != 0 && !Apply())
            {
                return;
            }

            if (_vertices[SdlGpuPipelines.CornerSlot].Buffer == null)
            {
                BindInstances((SdlGpuBuffer)instances);
            }
            else
            {
                BindVertices(SdlGpuPipelines.InstanceSlot, (SdlGpuBuffer)instances);
            }

            _api.Draw(_pass, 4, (uint)count, (uint)firstInstance);
        }

        // Whoever recorded into the command buffer ended the pass before, so a clear that waits here is of a pass begun since.
        protected override void ForgetStateCore()
        {
            EndPass();
            Array.Clear(_slots); // the base forgets them too
            ForgetUniforms();
        }

        // SDL keeps them for one command buffer
        private void ForgetUniforms()
        {
            _newForVertices = _newForPixels = true;
            _changes |= Changes.Uniforms;
        }
    }
}
