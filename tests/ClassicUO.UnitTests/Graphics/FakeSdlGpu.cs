// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using ClassicUO.Graphics.SdlGpu;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// SDL_GPU without a graphics driver. It writes the calls down, reports a misuse in <see cref="Errors"/>, and does the work:
    /// the commands of a submit run only when the GPU gets to them (<see cref="InFlight"/>), so memory that is overwritten too
    /// early shows in what the draws read. Resources cycle as in SDL's drivers: a handle has several stores, and a store is free
    /// when no command buffer that used it is open or running.
    /// </summary>
    internal sealed unsafe class FakeSdlGpu : ISdlGpuApi
    {
        internal sealed class Store
        {
            public byte[] Data;
            public int Uses;
        }

        private sealed class Resource
        {
            public string Name;
            public int Size, Width, Height, PixelSize;
            public readonly List<Store> Stores = new();
            public Store Active;
            public bool Mapped;
        }

        private sealed class CommandBuffer
        {
            public string Name, What = "empty";
            public readonly List<Action> Work = new();
            public readonly HashSet<Store> Used = new();
            public IntPtr Copy, Render;
            public readonly Store[] Vertices = new Store[2];
            public Store Indices;
            public bool Done, Cleaned;
        }

        internal sealed record Drawn(byte[] Vertices, byte[] Indices, byte[] Texture);

        private readonly Dictionary<IntPtr, object> _objects = new();
        private readonly Queue<CommandBuffer> _running = new();
        private readonly List<CommandBuffer> _uncleaned = new(); // submitted, and SDL has not cleaned them yet
        private readonly string _driver;
        private int _handles = 100, _textures, _buffers, _commandBuffers;

        public FakeSdlGpu(string driver = "vulkan") => _driver = driver;

        public readonly List<string> Calls = new();
        public readonly List<string> Errors = new();

        /// <summary>What the draws read when they ran.</summary>
        public readonly List<Drawn> Draws = new();

        /// <summary>How many submits the GPU is behind.</summary>
        public int InFlight;

        public readonly HashSet<SDL_GPUTextureFormat> Unsupported = new();
        public Func<SDL_GPUTextureCreateInfo, bool> NoMemoryFor = _ => false;
        public bool FailSubmits, FailAcquire, FailTransferBuffers;

        public string Reason = "fake reason";

        public string Error => Reason;

        /// <summary>Textures, buffers, transfer buffers, fences and command buffers that nobody gave back.</summary>
        public int Alive => _objects.Count;

        /// <summary>The bytes of all stores, as SDL holds them.</summary>
        public long TransferBytes => _objects.Values.OfType<Resource>().Where(r => r.Name == "ring" || r.Name == "download").Sum(r => (long)r.Size * r.Stores.Count);

        public List<string> Take()
        {
            List<string> calls = new(Calls);
            Calls.Clear();

            return calls;
        }

        // ---- the GPU ----

        public void Finish(int left = 0)
        {
            while (_running.Count > left)
            {
                CommandBuffer commands = _running.Dequeue();
                commands.Work.ForEach(work => work());
                Free(commands);
            }
        }

        // SDL does this inside a submit and a wait, for those that the GPU is done with
        private void Clean()
        {
            _uncleaned.ForEach(commands => commands.Cleaned = commands.Done);
            _uncleaned.RemoveAll(commands => commands.Cleaned);
        }

        private static void Free(CommandBuffer commands)
        {
            foreach (Store store in commands.Used) store.Uses--;
            commands.Used.Clear();
            commands.Done = true;
        }

        private static void Use(CommandBuffer commands, Store store)
        {
            if (commands.Used.Add(store)) store.Uses++;
        }

        /// <summary>A draw of the open render pass, with the buffers bound to it and one texture.</summary>
        public void Draw(IntPtr pass, IntPtr texture = default)
        {
            CommandBuffer commands = InRender(pass);
            Store vertices = commands.Vertices[0], indices = commands.Indices, sampled = null;

            if (texture != IntPtr.Zero)
            {
                sampled = Get<Resource>(texture).Active;
                Use(commands, sampled);
            }

            Calls.Add("draw");
            commands.Work.Add(() => Draws.Add(new Drawn(Copy(vertices), Copy(indices), Copy(sampled))));

            static byte[] Copy(Store store) => (byte[])store?.Data.Clone();
        }

        // ---- objects ----

        private IntPtr Add(object value)
        {
            IntPtr handle = ++_handles;
            _objects.Add(handle, value);

            return handle;
        }

        private T Get<T>(IntPtr handle) where T : class
        {
            if (_objects.TryGetValue(handle, out object value) && value is T found) return found;

            Errors.Add($"{handle} is no {typeof(T).Name}");
            Assert.Fail(Errors[^1]);

            return null;
        }

        private void Remove<T>(IntPtr handle) where T : class
        {
            Get<T>(handle);
            _objects.Remove(handle);
        }

        private void Check(bool good, string error)
        {
            if (!good) Errors.Add(error);
        }

        private static Store NewStore(Resource resource)
        {
            // what is not written must not look like zeros
            var store = new Store { Data = GC.AllocateUninitializedArray<byte>(resource.Size, true) };
            Array.Fill(store.Data, (byte)0xCD);
            resource.Stores.Add(store);

            return resource.Active = store;
        }

        private static void Cycle(Resource resource, bool cycle)
        {
            if (cycle && resource.Active.Uses > 0)
            {
                resource.Active = resource.Stores.Find(s => s.Uses == 0) ?? NewStore(resource);
            }
        }

        public string Driver(IntPtr device) => _driver;
        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) => !Unsupported.Contains(format);

        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info)
        {
            if (NoMemoryFor(info)) return IntPtr.Zero;

            int pixel = info.format is SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM ? 2 : 4;
            var texture = new Resource { Name = $"texture{++_textures}", Width = (int)info.width, Height = (int)info.height, PixelSize = pixel, Size = (int)(info.width * info.height) * pixel };
            NewStore(texture);
            Calls.Add($"create:{texture.Name} {info.width}x{info.height} {info.format.ToString()["SDL_GPU_TEXTUREFORMAT_".Length..]} {(uint)info.usage}");
            Check(info.type == SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D && info.num_levels == 1 && info.layer_count_or_depth == 1 &&
                info.sample_count == SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1, "a texture of another shape");

            return Add(texture);
        }

        public void ReleaseTexture(IntPtr device, IntPtr texture)
        {
            Calls.Add($"release:{Get<Resource>(texture).Name}");
            Remove<Resource>(texture);
        }

        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info)
        {
            Check(info.size >= 4, "a buffer of less than 4 bytes");
            var buffer = new Resource { Name = $"buffer{++_buffers}", Size = (int)info.size };
            NewStore(buffer);

            return Add(buffer);
        }

        public void ReleaseBuffer(IntPtr device, IntPtr buffer) => ReleaseTexture(device, buffer);

        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info)
        {
            if (FailTransferBuffers) return IntPtr.Zero;

            var buffer = new Resource { Name = info.usage == SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD ? "ring" : "download", Size = (int)info.size };
            NewStore(buffer);

            return Add(buffer);
        }

        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer) => Remove<Resource>(buffer);

        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle)
        {
            Resource buffer = Get<Resource>(transferBuffer);
            Calls.Add($"map:{buffer.Name}{(cycle ? " cycle" : "")}");
            Check(!buffer.Mapped, "mapped twice");
            buffer.Mapped = true;
            Cycle(buffer, cycle);

            return (byte*)Marshal.UnsafeAddrOfPinnedArrayElement(buffer.Active.Data, 0);
        }

        public void Unmap(IntPtr device, IntPtr transferBuffer)
        {
            Resource buffer = Get<Resource>(transferBuffer);
            Check(buffer.Mapped, "not mapped");
            buffer.Mapped = false;
        }

        // ---- command buffers ----

        public IntPtr AcquireCommands(IntPtr device)
        {
            if (FailAcquire) return IntPtr.Zero;

            var commands = new CommandBuffer { Name = $"commands{++_commandBuffers}" };
            Calls.Add($"acquire:{commands.Name}");

            return Add(commands);
        }

        private bool Send(IntPtr handle, out CommandBuffer commands)
        {
            commands = Get<CommandBuffer>(handle);
            Check(commands.Copy == IntPtr.Zero && commands.Render == IntPtr.Zero, "submitted with an open pass");
            Remove<CommandBuffer>(handle); // SDL never lets it be used again, also when the submit failed
            Calls.Add($"{(FailSubmits ? "failed " : "")}submit:{commands.What}");

            if (FailSubmits)
            {
                return false; // its stores stay in use for good, as in the Vulkan driver
            }

            _running.Enqueue(commands);
            Finish(InFlight);
            Clean(); // the new one is not among them yet, as in the Vulkan driver
            _uncleaned.Add(commands);

            return true;
        }

        public bool Submit(IntPtr commands) => Send(commands, out _);
        public IntPtr SubmitWithFence(IntPtr commands) => Send(commands, out CommandBuffer sent) ? Add(new Fence(sent)) : IntPtr.Zero;

        private sealed record Fence(object Commands)
        {
            public bool Done => ((CommandBuffer)Commands).Done;
        }

        public void Cancel(IntPtr commands)
        {
            CommandBuffer cancelled = Get<CommandBuffer>(commands);
            Check(cancelled.Copy == IntPtr.Zero && cancelled.Render == IntPtr.Zero, "cancelled with an open pass");
            Remove<CommandBuffer>(commands);
            Free(cancelled);
        }

        public bool IsDone(IntPtr device, IntPtr fence) => Get<Fence>(fence).Done;

        public bool Wait(IntPtr device, IntPtr fence)
        {
            Calls.Add("wait");
            Fence wanted = Get<Fence>(fence);

            while (!wanted.Done) Finish(_running.Count - 1);

            Clean();

            return true;
        }

        public void ReleaseFence(IntPtr device, IntPtr fence)
        {
            var commands = (CommandBuffer)Get<Fence>(fence).Commands;

            // SDL puts it straight back into its pool: whoever takes it next resets it
            Check(commands.Done, "a fence released before it was done");
            Check(!commands.Done || commands.Cleaned, "a fence released before SDL cleaned its command buffer");
            Remove<Fence>(fence);
        }

        // ---- passes ----

        private sealed record Pass(object Commands, bool Render);

        private IntPtr Begin(IntPtr handle, bool render)
        {
            CommandBuffer commands = Get<CommandBuffer>(handle);
            Check(commands.Copy == IntPtr.Zero && commands.Render == IntPtr.Zero, "a pass in a pass");
            IntPtr pass = Add(new Pass(commands, render));

            return render ? commands.Render = pass : commands.Copy = pass;
        }

        private CommandBuffer InCopy(IntPtr handle)
        {
            Pass pass = Get<Pass>(handle);
            Check(!pass.Render, "a copy in a render pass");

            return (CommandBuffer)pass.Commands;
        }

        private CommandBuffer InRender(IntPtr handle)
        {
            Pass pass = Get<Pass>(handle);
            Check(pass.Render, "a render call in a copy pass");

            return (CommandBuffer)pass.Commands;
        }

        public IntPtr BeginCopy(IntPtr commands) => Begin(commands, false);

        public void EndCopy(IntPtr pass)
        {
            InCopy(pass).Copy = IntPtr.Zero;
            Remove<Pass>(pass);
        }

        public void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle)
        {
            CommandBuffer commands = InCopy(pass);
            Resource from = Get<Resource>(source.transfer_buffer), to = Get<Resource>(destination.texture);
            Cycle(to, cycle);
            Store store = to.Active, ring = from.Active;
            commands.What = "uploads";
            Use(commands, ring);
            Use(commands, store);
            int x = (int)destination.x, y = (int)destination.y, w = (int)destination.w, h = (int)destination.h, offset = (int)source.offset;
            int row = w * to.PixelSize, pitch = (int)(source.pixels_per_row == 0 ? destination.w : source.pixels_per_row) * to.PixelSize;
            Calls.Add($"upload:{to.Name} {x},{y} {w}x{h}{(cycle ? " cycle" : "")}");
            Check(x + w <= to.Width && y + h <= to.Height && destination.d == 1, "outside the texture");
            Check(pitch >= row && offset + pitch * (h - 1) + row <= from.Size, "outside the ring");
            Check(offset % to.PixelSize == 0, "the offset is no multiple of a pixel");

            if (_driver == "direct3d12")
            {
                Check(offset % 512 == 0 && pitch % 256 == 0, "SDL has to copy it once more for Direct3D 12");
            }

            int width = to.Width, pixel = to.PixelSize;
            commands.Work.Add(() =>
            {
                for (int i = 0; i < h; i++)
                {
                    Buffer.BlockCopy(ring.Data, offset + i * pitch, store.Data, ((y + i) * width + x) * pixel, row);
                }
            });
        }

        public void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle)
        {
            CommandBuffer commands = InCopy(pass);
            Resource from = Get<Resource>(source.transfer_buffer), to = Get<Resource>(destination.buffer);
            Cycle(to, cycle);
            Store store = to.Active, ring = from.Active;
            commands.What = "uploads";
            Use(commands, ring);
            Use(commands, store);
            int at = (int)source.offset, offset = (int)destination.offset, size = (int)destination.size;
            Calls.Add($"upload:{to.Name} {offset}+{size}{(cycle ? " cycle" : "")}");
            Check(size > 0 && offset + size <= to.Size && at + size <= from.Size, "outside the buffer");
            commands.Work.Add(() => Buffer.BlockCopy(ring.Data, at, store.Data, offset, size));
        }

        public void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination)
        {
            CommandBuffer commands = InCopy(pass);
            Resource from = Get<Resource>(source.texture), to = Get<Resource>(destination.transfer_buffer);
            Store texture = from.Active, memory = to.Active;
            commands.What = "drawing";
            Use(commands, texture);
            Use(commands, memory);
            int x = (int)source.x, y = (int)source.y, row = (int)source.w * from.PixelSize, h = (int)source.h, width = from.Width, pixel = from.PixelSize;
            Check(destination.pixels_per_row == 0 && destination.offset == 0 && row * h <= to.Size, "a download of another shape");
            Calls.Add($"download:{from.Name}");
            commands.Work.Add(() =>
            {
                for (int i = 0; i < h; i++)
                {
                    Buffer.BlockCopy(texture.Data, ((y + i) * width + x) * pixel, memory.Data, i * row, row);
                }
            });
        }

        public IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth)
        {
            CommandBuffer buffer = Get<CommandBuffer>(commands);
            Use(buffer, Get<Resource>(colour->texture).Active);
            buffer.What = "drawing";
            Array.Clear(buffer.Vertices);
            buffer.Indices = null;
            Calls.Add($"pass:{Get<Resource>(colour->texture).Name} {Op(colour->load_op)}{(depth == null ? "" : $" {Get<Resource>(depth->texture).Name} {Op(depth->load_op)}/{Op(depth->stencil_load_op)}")}");

            return Begin(commands, true);

            static string Op(SDL_GPULoadOp op) => op.ToString()["SDL_GPU_LOADOP_".Length..];
        }

        public void EndRender(IntPtr pass)
        {
            InRender(pass).Render = IntPtr.Zero;
            Remove<Pass>(pass);
            Calls.Add("end");
        }

        public void BindVertexBuffer(IntPtr pass, uint slot, SDL_GPUBufferBinding binding)
        {
            CommandBuffer commands = InRender(pass);
            Resource buffer = Get<Resource>(binding.buffer);
            Check(binding.offset == 0, "bound from an offset");
            Use(commands, commands.Vertices[slot] = buffer.Active);
            Calls.Add($"bind vertices{slot}:{buffer.Name}");
        }

        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding)
        {
            CommandBuffer commands = InRender(pass);
            Resource buffer = Get<Resource>(binding.buffer);
            Use(commands, commands.Indices = buffer.Active);
            Calls.Add($"bind indices:{buffer.Name}");
        }
    }

    /// <summary>Does nothing and allocates nothing, for the test that counts allocations.</summary>
    internal sealed unsafe class SilentSdlGpu : ISdlGpuApi
    {
        private readonly byte[] _memory = GC.AllocateArray<byte>(SdlGpuUploads.RingSize, true);
        private int _handles;

        public int Submits;

        private IntPtr Next() => ++_handles;

        public string Error => "";
        public string Driver(IntPtr device) => "vulkan";
        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) => true;
        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => Next();
        public void ReleaseTexture(IntPtr device, IntPtr texture) { }
        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info) => Next();
        public void ReleaseBuffer(IntPtr device, IntPtr buffer) { }
        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info) => Next();
        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer) { }
        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle) => (byte*)Marshal.UnsafeAddrOfPinnedArrayElement(_memory, 0);
        public void Unmap(IntPtr device, IntPtr transferBuffer) { }
        public IntPtr AcquireCommands(IntPtr device) => Next();

        public bool Submit(IntPtr commands)
        {
            Submits++;

            return true;
        }

        public IntPtr SubmitWithFence(IntPtr commands)
        {
            Submits++;

            return Next();
        }

        public void Cancel(IntPtr commands) { }
        public bool IsDone(IntPtr device, IntPtr fence) => true;
        public bool Wait(IntPtr device, IntPtr fence) => true;
        public void ReleaseFence(IntPtr device, IntPtr fence) { }
        public IntPtr BeginCopy(IntPtr commands) => commands;
        public void EndCopy(IntPtr pass) { }
        public void UploadToTexture(IntPtr pass, in SDL_GPUTextureTransferInfo source, in SDL_GPUTextureRegion destination, bool cycle) { }
        public void UploadToBuffer(IntPtr pass, in SDL_GPUTransferBufferLocation source, in SDL_GPUBufferRegion destination, bool cycle) { }
        public void DownloadFromTexture(IntPtr pass, in SDL_GPUTextureRegion source, in SDL_GPUTextureTransferInfo destination) { }
        public IntPtr BeginRender(IntPtr commands, SDL_GPUColorTargetInfo* colour, SDL_GPUDepthStencilTargetInfo* depth) => commands;
        public void EndRender(IntPtr pass) { }
        public void BindVertexBuffer(IntPtr pass, uint slot, SDL_GPUBufferBinding binding) { }
        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding) { }
    }
}
