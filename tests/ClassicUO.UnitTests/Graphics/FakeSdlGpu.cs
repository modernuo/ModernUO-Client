// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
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
            public SDL_GPUTextureFormat Format;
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
            public readonly Store[] Vertices = new Store[3];
            public readonly uint[] VertexOffsets = new uint[3];
            public readonly Resource[] Textures = new Resource[4];
            public Store Indices;
            public Resource Colour, Depth;
            public Pipeline Pipeline;
            public bool VertexUniforms, PixelUniforms;
            public bool Done, Cleaned, AskedForWindow, Acquired, Straight;
        }

        internal sealed record Drawn(byte[] Vertices, byte[] Indices, byte[] Texture);

        internal sealed record Shader(string Entry, SDL_GPUShaderStage Stage, SDL_GPUShaderFormat Format, int Samplers);

        internal sealed record Pipeline(string Name, Shader Vertex, Shader Pixel, SDL_GPUPrimitiveType Primitive, SDL_GPURasterizerState Rasterizer,
            SDL_GPUColorTargetDescription Colour, SDL_GPUDepthStencilState Depth, SDL_GPUTextureFormat? DepthFormat, SDL_GPUVertexAttribute[] Attributes, uint[] Pitches);

        private sealed record Sampler(SDL_GPUSamplerCreateInfo Info);

        private readonly Dictionary<IntPtr, object> _objects = new();
        private readonly Queue<CommandBuffer> _running = new();
        private readonly List<CommandBuffer> _uncleaned = new(); // submitted, and SDL has not cleaned them yet
        private string _driver;
        private int _handles = 100, _textures, _buffers, _commandBuffers;

        public FakeSdlGpu(string driver = "vulkan") => _driver = driver;

        public readonly List<string> Calls = new();
        public readonly List<string> Errors = new();

        /// <summary>What the draws read when they ran.</summary>
        public readonly List<Drawn> Draws = new();

        /// <summary>The device's own draws go to <see cref="Draws"/> too.</summary>
        public bool RecordsDraws;

        /// <summary>How many submits the GPU is behind.</summary>
        public int InFlight;

        public readonly HashSet<SDL_GPUTextureFormat> Unsupported = new();
        public Func<SDL_GPUTextureCreateInfo, bool> NoMemoryFor = _ => false;
        public Func<uint, bool> NoBufferFor = _ => false;
        public bool FailSubmits, FailAcquire, FailTransferBuffers, FailMap, FailIdle, FailWaits, FailCancel;

        /// <summary>All that were made.</summary>
        public readonly List<Pipeline> Pipelines = new();
        public Func<Pipeline, bool> NoPipelineFor = _ => false;
        public SDL_GPUShaderFormat Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
        public string AdapterName = "Card";

        /// <summary>The backend can know that the device is lost: from now on every use of it is written down, and that begins with
        /// the failure that is the loss, not only after the function that met it: one of <see cref="Work"/>, or one whose text names
        /// it.</summary>
        public bool Lost;
        public readonly List<string> AfterLoss = new();

        private void Used(string what)
        {
            if (Lost) AfterLoss.Add(what);
        }

        // SDL's text, which stays until the next failure or ClearError
        private T Failed<T>(T result)
        {
            _error = Reason;
            Lost |= SdlGpuCalls.NamesLoss(Encoding.UTF8.GetBytes(Reason));

            return result;
        }

        private string _error = "";

        /// <summary>The backend counts a failure of these as a loss, whatever the text.</summary>
        public static readonly string[] Work = ["AcquireCommands", "Cancel", "IsDone", "Map", "ReleaseWindow", "Send", "Wait", "WaitIdle"];

        /// <summary>The call with this number of those that can fail, from 1, fails.</summary>
        public int LosesAt;
        public string LostAt { get; private set; }

        private bool Fails(bool asked, [System.Runtime.CompilerServices.CallerMemberName] string call = null)
        {
            bool now = LosesAt != 0 && --LosesAt == 0;
            if (now) LostAt = call;
            Lost |= (asked || now) && Work.Contains(call);

            return asked || now;
        }

        /// <summary>The bytes of the last pushes.</summary>
        public byte[] VertexUniforms, PixelUniforms;

        /// <summary>The text of the failures to come. Direct3D 12 sets none when a present fails.</summary>
        public string Reason = "fake reason";

        public string Error => _error;
        public ReadOnlySpan<byte> ErrorBytes => Encoding.UTF8.GetBytes(_error);

        /// <summary>SDL's clock. Only <see cref="Pause"/> and the test move it.</summary>
        public long Milliseconds { get; set; }
        public readonly List<int> Pauses = new();

        public void Pause(int milliseconds)
        {
            Pauses.Add(milliseconds);
            Milliseconds += milliseconds;
        }

        // ---- the window ----

        /// <summary>The claimed windows and their present modes.</summary>
        public readonly Dictionary<IntPtr, SDL_GPUPresentMode> Windows = new();
        public readonly HashSet<SDL_GPUPresentMode> NoPresentMode = new();

        /// <summary>Of the swapchain, whatever the back buffer has.</summary>
        public (int Width, int Height) WindowPixels = (64, 32);

        /// <summary>The window shows nothing: SDL gives no texture and no error.</summary>
        public bool Minimised;

        /// <summary>The window is on the screen, and still there is no texture: its surface is lost.</summary>
        public bool NoTexture;
        public bool FailSwapchain, FailClaim, FailPresentMode, FailDevice;

        /// <summary>The window had it once: SDL's Vulkan driver finds no swapchain until the window has another one.</summary>
        public SDL_GPUPresentMode? LostMode;

        /// <summary>So many claims go well.</summary>
        public int Claims = int.MaxValue;

        /// <summary>The hint or the variable, which another driver than the one asked for would come from.</summary>
        public string GivesDriver;

        /// <summary>These drivers give no device.</summary>
        public readonly HashSet<string> NoDeviceWith = new();

        /// <summary>What lost devices still hold: whoever names one of these handles has called a lost device.</summary>
        public readonly HashSet<IntPtr> Abandoned = new();
        public readonly List<IntPtr> AbandonedWindows = new();

        // another device next to a lost one
        private void Abandon()
        {
            Abandoned.UnionWith(_objects.Keys);
            AbandonedWindows.AddRange(Windows.Keys);
            _objects.Clear();
            Windows.Clear();
            _running.Clear();
            _uncleaned.Clear();
            _swapchain = null;
            (Lost, FailSubmits) = (false, false);
        }

        /// <summary>Red, green, blue and alpha of the pixels that the window got last.</summary>
        public byte[] Shown;

        /// <summary>Command buffers that SDL still holds with all they used.</summary>
        public int Uncleaned => _uncleaned.Count;
        public int MostUncleaned;
        public SDL_GPUShaderFormat Asked;

        public bool Debug;

        private Resource _swapchain;

        public int ErrorsCleared;
        public void ClearError()
        {
            ErrorsCleared++;
            _error = "";
        }

        public bool HasDevice(string driver, SDL_GPUShaderFormat formats) => !FailDevice && (formats & Formats) != 0 || Failed(false);

        public IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug)
        {
            Calls.Add($"device {driver}");
            (_driver, Asked, Debug) = (GivesDriver ?? driver, formats, debug);

            if (Fails(FailDevice || NoDeviceWith.Contains(driver))) return Failed(IntPtr.Zero);
            if (Lost) Abandon();

            return Add(new Device());
        }

        private sealed record Device;

        public void DestroyDevice(IntPtr device)
        {
            Calls.Add("destroy device");
            Used("destroys the device");
            Check(Windows.Count == 0, "destroyed with a window");
            Remove<Device>(device);
            Check(_objects.Count == 0, $"{_objects.Count} objects are left");
        }

        public string Adapter(IntPtr device) => AdapterName;

        public bool WaitIdle(IntPtr device)
        {
            Calls.Add("idle");
            Used("waits for the GPU");
            if (Fails(FailIdle)) return Failed(false);

            Finish();
            Clean();

            return true;
        }

        public void WindowSize(IntPtr window, out int width, out int height) => (width, height) = WindowPixels;
        public bool WindowShows(IntPtr window) => !Minimised;

        public bool ClaimWindow(IntPtr device, IntPtr window)
        {
            Calls.Add($"claim {window}");
            Used("claims the window");

            return !Fails(FailClaim) && Claims-- > 0 && Windows.TryAdd(window, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC) || Failed(false);
        }

        public void ReleaseWindow(IntPtr device, IntPtr window)
        {
            Calls.Add($"release window {window}");
            Used("releases the window");
            Check(!_objects.Values.OfType<CommandBuffer>().Any(c => c.Acquired), "the window goes while a command buffer has its texture");
            Check(Windows.Remove(window), "not claimed");
            if (Fails(FailIdle)) Failed(false); // SDL waits, and does not say more

            Finish();
            Clean();
        }

        public bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode)
        {
            Used("present modes");
            Check(Windows.ContainsKey(window), "asked before the window was claimed");

            return !NoPresentMode.Contains(mode);
        }

        public bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode)
        {
            Calls.Add($"present mode {mode.ToString()["SDL_GPU_PRESENTMODE_".Length..]}");
            Used("sets the present mode");
            Check(!NoPresentMode.Contains(mode), "a present mode that the window has not");
            Windows[window] = mode; // as the Vulkan driver, also when it then fails

            return !Fails(FailPresentMode) || Failed(false);
        }

        public bool AcquireSwapchain(IntPtr handle, IntPtr window, out IntPtr texture, out uint width, out uint height)
        {
            CommandBuffer commands = Get<CommandBuffer>(handle);
            (texture, width, height) = (IntPtr.Zero, 0, 0);
            Calls.Add("swapchain");
            Check(commands.Copy == IntPtr.Zero && commands.Render == IntPtr.Zero, "acquired in a pass");
            Check(Windows.ContainsKey(window), "acquired from a window that is not claimed");
            commands.AskedForWindow = true; // also when it then fails
            if (Fails(FailSwapchain || Windows[window] == LostMode)) return Failed(false);
            if (Minimised || NoTexture) return true;

            if (_swapchain == null || (_swapchain.Width, _swapchain.Height, _swapchain.Format) != (WindowPixels.Width, WindowPixels.Height, Window))
            {
                _swapchain = new Resource { Name = "window", Width = WindowPixels.Width, Height = WindowPixels.Height, PixelSize = 4, Size = WindowPixels.Width * WindowPixels.Height * 4, Format = Window };
                NewStore(_swapchain);
            }

            commands.Acquired = true;
            (texture, width, height) = (Swapchain, (uint)WindowPixels.Width, (uint)WindowPixels.Height);

            return true;
        }

        private const int Swapchain = 7; // no object of ours: SDL refuses its release

        public SDL_GPUTextureFormat Window = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM;
        public SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window) => Windows.ContainsKey(window) ? Window : SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_INVALID;

        public void Blit(IntPtr handle, in SDL_GPUBlitInfo info)
        {
            CommandBuffer commands = Get<CommandBuffer>(handle);
            Resource from = Get<Resource>(info.source.texture), to = _swapchain;
            Check(commands.Copy == IntPtr.Zero && commands.Render == IntPtr.Zero, "a blit in a pass");
            Check(info.destination.texture == Swapchain && commands.Acquired, "a blit to something else than the window");
            Check(info.source.x + info.source.w <= from.Width && info.source.y + info.source.h <= from.Height, "a blit from outside the texture");
            Check(info.destination.x + info.destination.w <= to.Width && info.destination.y + info.destination.h <= to.Height, "a blit to outside the window");
            Check(info.source.w > 0 && info.source.h > 0 && info.destination.w > 0 && info.destination.h > 0, "an empty blit");
            Calls.Add($"blit:{from.Name} {info.source.w}x{info.source.h} to {info.destination.w}x{info.destination.h} {info.filter.ToString()["SDL_GPU_FILTER_".Length..]}");
            Store source = from.Active;
            Use(commands, source);
            SDL_GPUBlitRegion a = info.source, b = info.destination;
            commands.Work.Add(() =>
            {
                var shown = new byte[b.w * b.h * 4];

                for (uint y = 0; y < b.h; y++)
                {
                    for (uint x = 0; x < b.w; x++)
                    {
                        source.Data.AsSpan((int)((y * a.h / b.h * from.Width + x * a.w / b.w) * 4), 4).CopyTo(shown.AsSpan((int)((y * b.w + x) * 4)));
                    }
                }

                Shown = shown;
            });
        }

        public int DisplayCount => 2;
        public string DisplayName(int index) => index is 0 or 1 ? $"display {index}" : null;

        /// <summary>Textures, buffers, transfer buffers, fences and command buffers that nobody gave back.</summary>
        public int Alive => _objects.Count;

        /// <summary>The bytes of all stores, as SDL holds them.</summary>
        public long TransferBytes => _objects.Values.OfType<Resource>().Where(r => r.Name == "ring" || r.Name == "download").Sum(r => (long)r.Size * r.Stores.Count);
        public long BufferBytes => _objects.Values.OfType<Resource>().Where(r => r.Name.Contains("buffer")).Sum(r => (long)r.Size * r.Stores.Count);
        public readonly List<(IntPtr Handle, uint Offset)> VertexBindings = new();

        public List<string> Take()
        {
            List<string> calls = new(Calls);
            Calls.Clear();

            return calls;
        }

        /// <summary>Forgets the calls and counts the names again, so that those of a test do not depend on what the device made for
        /// itself. The back buffer stays texture1 and texture2.</summary>
        public void StartNames()
        {
            Take();
            foreach (Resource own in _objects.Values.OfType<Resource>().Where(r => r.Name is not ("texture1" or "texture2" or "ring"))) own.Name = "own-" + own.Name;
            _textures = 2;
            _buffers = _commandBuffers = 0;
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
            int offset = (int)commands.VertexOffsets[0];
            commands.Work.Add(() => Draws.Add(new Drawn(vertices?.Data.AsSpan(offset).ToArray(), Copy(indices), Copy(sampled))));

            static byte[] Copy(Store store) => (byte[])store?.Data.Clone();
        }

        // ---- objects ----

        private IntPtr Add(object value)
        {
            Used($"makes a {value.GetType().Name}");
            IntPtr handle = ++_handles;
            _objects.Add(handle, value);

            return handle;
        }

        private T Get<T>(IntPtr handle) where T : class
        {
            Used($"uses a {typeof(T).Name}");
            if (_objects.TryGetValue(handle, out object value) && value is T found) return found;

            if (Abandoned.Contains(handle)) AfterLoss.Add($"uses a {typeof(T).Name} of a lost device");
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
        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => Formats;

        public IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => Fails(false) ? Failed(IntPtr.Zero) : Add(new Sampler(info));
        public void ReleaseSampler(IntPtr device, IntPtr sampler) => Remove<Sampler>(sampler);

        public IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info)
        {
            if (Fails(false)) return Failed(IntPtr.Zero);

            Check(info.num_uniform_buffers == 1 && info.num_storage_buffers == 0 && info.num_storage_textures == 0 && info.code_size > 0, "a shader of another shape");

            return Add(new Shader(Marshal.PtrToStringUTF8((IntPtr)info.entrypoint), info.stage, info.format, (int)info.num_samplers));
        }

        public void ReleaseShader(IntPtr device, IntPtr shader) => Remove<Shader>(shader);

        public IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info)
        {
            Shader vertex = Get<Shader>(info.vertex_shader), pixel = Get<Shader>(info.fragment_shader);
            var pitches = new uint[16];

            foreach (SDL_GPUVertexBufferDescription buffer in new ReadOnlySpan<SDL_GPUVertexBufferDescription>(info.vertex_input_state.vertex_buffer_descriptions, (int)info.vertex_input_state.num_vertex_buffers))
            {
                pitches[buffer.slot] = buffer.pitch;
                Check(buffer.instance_step_rate == 0, "SDL refuses a step rate");
            }

            var pipeline = new Pipeline($"pipeline{Pipelines.Count}", vertex, pixel, info.primitive_type, info.rasterizer_state, info.target_info.color_target_descriptions[0],
                info.depth_stencil_state, info.target_info.has_depth_stencil_target ? info.target_info.depth_stencil_format : null,
                new ReadOnlySpan<SDL_GPUVertexAttribute>(info.vertex_input_state.vertex_attributes, (int)info.vertex_input_state.num_vertex_attributes).ToArray(), pitches);
            Check(vertex.Stage == SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX && pixel.Stage == SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, "the wrong stage");
            Check(info.target_info.num_color_targets == 1 && info.multisample_state.sample_count == SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1, "a pipeline of another shape");

            // Direct3D 12 keeps the strides of the pipeline that was bound when the buffers were, so they must be the same in all
            Check(Pipelines.Count == 0 || Pipelines[0].Pitches.AsSpan().SequenceEqual(pitches), "other strides than the first pipeline");

            if (Fails(NoPipelineFor(pipeline))) return Failed(IntPtr.Zero);

            Pipelines.Add(pipeline);
            Calls.Add($"create:{pipeline.Name}");

            return Add(pipeline);
        }

        public void ReleasePipeline(IntPtr device, IntPtr pipeline) => Remove<Pipeline>(pipeline);

        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info)
        {
            if (Fails(NoMemoryFor(info))) return Failed(IntPtr.Zero);

            int pixel = info.format is SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM or SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM ? 2 : 4;
            var texture = new Resource { Name = $"texture{++_textures}", Width = (int)info.width, Height = (int)info.height, PixelSize = pixel, Format = info.format, Size = (int)(info.width * info.height) * pixel };
            NewStore(texture);
            Calls.Add($"create:{texture.Name} {info.width}x{info.height} {info.format.ToString()["SDL_GPU_TEXTUREFORMAT_".Length..]} {(uint)info.usage}");
            Check(info.type == SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D && info.num_levels == 1 && info.layer_count_or_depth == 1 &&
                info.sample_count == SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1, "a texture of another shape");

            return Add(texture);
        }

        /// <summary>The value that each texture was made for, of those that were made with one.</summary>
        public readonly Dictionary<IntPtr, (SDL_FColor Colour, float Depth)> ClearValues = new();

        public IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth)
        {
            IntPtr texture = CreateTexture(device, info);
            if (texture != IntPtr.Zero) ClearValues[texture] = (clear, clearDepth);

            return texture;
        }

        /// <summary>Clears that Direct3D 12's debug layer would warn of.</summary>
        public int OtherClears;

        public void ReleaseTexture(IntPtr device, IntPtr texture)
        {
            Calls.Add($"release:{Get<Resource>(texture).Name}");
            Remove<Resource>(texture);
        }

        public IntPtr CreateBuffer(IntPtr device, in SDL_GPUBufferCreateInfo info)
        {
            if (Fails(NoBufferFor(info.size))) return Failed(IntPtr.Zero);

            Check(info.size >= 4, "a buffer of less than 4 bytes");
            var buffer = new Resource { Name = $"buffer{++_buffers}", Size = (int)info.size };
            NewStore(buffer);

            return Add(buffer);
        }

        public void ReleaseBuffer(IntPtr device, IntPtr buffer)
        {
            // SDL_gpu_d3d12.c: the next draw makes the views of all bound slots again, and reads the size from what is freed here
            Resource released = Get<Resource>(buffer);
            Check(!_objects.Values.OfType<CommandBuffer>().Any(c => c.Render != IntPtr.Zero && released.Stores.Any(s => c.Indices == s || c.Vertices.Contains(s))),
                $"{released.Name} released while an open pass has it bound");
            ReleaseTexture(device, buffer);
        }

        public IntPtr CreateTransferBuffer(IntPtr device, in SDL_GPUTransferBufferCreateInfo info)
        {
            if (Fails(FailTransferBuffers)) return Failed(IntPtr.Zero);

            var buffer = new Resource { Name = info.usage == SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD ? "ring" : "download", Size = (int)info.size };
            NewStore(buffer);

            return Add(buffer);
        }

        public void ReleaseTransferBuffer(IntPtr device, IntPtr buffer) => Remove<Resource>(buffer);

        public byte* Map(IntPtr device, IntPtr transferBuffer, bool cycle)
        {
            Resource buffer = Get<Resource>(transferBuffer);
            Calls.Add($"map:{buffer.Name}{(cycle ? " cycle" : "")}");
            if (Fails(FailMap)) return (byte*)Failed(IntPtr.Zero);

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
            if (Fails(FailAcquire)) return Failed(IntPtr.Zero);

            var commands = new CommandBuffer { Name = $"commands{++_commandBuffers}" };
            Calls.Add($"acquire:{commands.Name}");

            return Add(commands);
        }

        private bool Send(IntPtr handle, out CommandBuffer commands)
        {
            commands = Get<CommandBuffer>(handle);
            Check(commands.Copy == IntPtr.Zero && commands.Render == IntPtr.Zero, "submitted with an open pass");
            Remove<CommandBuffer>(handle); // SDL never lets it be used again, also when the submit failed
            Calls.Add($"{(FailSubmits ? "failed " : "")}submit:{commands.What}{(commands.Acquired ? ", present" : "")}");

            if (Fails(FailSubmits))
            {
                return Failed(false); // its stores stay in use for good, as in the Vulkan driver
            }

            _running.Enqueue(commands);
            Finish(InFlight);

            // Vulkan (SDL_gpu_vulkan.c, performCleanups): with a window only in the submit that asked for its texture
            if (_driver == "direct3d12" || Windows.Count == 0 || commands.AskedForWindow)
            {
                Clean(); // the new one is not among them yet, as in the Vulkan driver
            }

            _uncleaned.Add(commands);
            MostUncleaned = Math.Max(MostUncleaned, _uncleaned.Count);

            return true;
        }

        public bool Submit(IntPtr commands) => Send(commands, out _);

        public IntPtr SubmitWithFence(IntPtr commands) => Send(commands, out CommandBuffer sent) ? Counted(new Fence(sent)) : IntPtr.Zero;

        private IntPtr Counted(Fence fence)
        {
            Fences++;

            return Add(fence);
        }

        public int Fences { get; private set; }

        private sealed record Fence(object Commands)
        {
            public bool Done => ((CommandBuffer)Commands).Done;
        }

        public bool Cancel(IntPtr commands)
        {
            CommandBuffer cancelled = Get<CommandBuffer>(commands);
            Check(cancelled.Copy == IntPtr.Zero && cancelled.Render == IntPtr.Zero, "cancelled with an open pass");
            Check(!cancelled.Acquired, "cancelled after it got the window's texture");
            Calls.Add("cancel");
            Remove<CommandBuffer>(commands);
            if (Fails(FailCancel)) return Failed(false);

            Free(cancelled);

            return true;
        }

        /// <summary>The question about a fence fails: SDL's Vulkan driver says no, and its text says why.</summary>
        public bool FailQueries;

        public bool IsDone(IntPtr device, IntPtr fence) => Fails(FailQueries) ? Failed(false) : Get<Fence>(fence).Done;

        public bool Wait(IntPtr device, IntPtr fence)
        {
            Calls.Add("wait");
            Fence wanted = Get<Fence>(fence);
            if (Fails(FailWaits)) return Failed(false);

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
            Fences--;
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
            Resource target = colour->texture == Swapchain ? _swapchain : Get<Resource>(colour->texture);
            Store drawn = target.Active;
            Use(buffer, drawn);

            if (target == _swapchain)
            {
                Check(buffer.Acquired, "a pass on the window's texture, which this command buffer has not");
                Check(depth == null || (Get<Resource>(depth->texture).Width, Get<Resource>(depth->texture).Height) == (target.Width, target.Height), "a depth of another size");
                if (!buffer.Straight) buffer.Work.Add(() => Shown = drawn.Data); // the array that the later work writes to
                buffer.Straight = true;
            }

            if (colour->load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR)
            {
                SDL_FColor c = colour->clear_color;
                if (ClearValues.TryGetValue(colour->texture, out var made) && !made.Colour.Equals(c)) OtherClears++;
                byte[] pixel = { (byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), (byte)(c.a * 255) };
                buffer.Work.Add(() => { for (int i = 0; i < drawn.Data.Length; i++) drawn.Data[i] = pixel[i & 3]; });
            }
            else if (colour->load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE)
            {
                buffer.Work.Add(() => Array.Fill(drawn.Data, (byte)0xCD)); // a driver may do that
            }

            if (depth != null && depth->load_op == SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR && ClearValues.TryGetValue(depth->texture, out var value) && value.Depth != depth->clear_depth) OtherClears++;

            buffer.What = "drawing";
            Array.Clear(buffer.Vertices);
            Array.Clear(buffer.Textures);
            buffer.Indices = null;
            buffer.Pipeline = null;
            (buffer.Colour, buffer.Depth) = (target, depth == null ? null : Get<Resource>(depth->texture));
            Check(colour->store_op == SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE && (depth == null || depth->store_op == SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE &&
                depth->stencil_store_op == SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE), "a pass that does not store");
            Calls.Add($"pass:{target.Name} {Op(colour->load_op)}{(depth == null ? "" : $" {Get<Resource>(depth->texture).Name} {Op(depth->load_op)}/{Op(depth->stencil_load_op)}")}");

            return Begin(commands, true);

            static string Op(SDL_GPULoadOp op) => op.ToString()["SDL_GPU_LOADOP_".Length..];
        }

        public void EndRender(IntPtr pass)
        {
            InRender(pass).Render = IntPtr.Zero;
            Remove<Pass>(pass);
            Calls.Add("end");
        }

        public void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count)
        {
            CommandBuffer commands = InRender(pass);

            for (uint slot = first; slot < first + count; slot++)
            {
                SDL_GPUBufferBinding binding = bindings[slot - first];
                Resource buffer = Get<Resource>(binding.buffer);
                Check(binding.offset < buffer.Size && binding.offset % 4 == 0, "invalid vertex offset");
                commands.VertexOffsets[slot] = binding.offset;
                VertexBindings.Add((binding.buffer, binding.offset));
                Use(commands, commands.Vertices[slot] = buffer.Active);
                Calls.Add($"bind vertices{slot}:{buffer.Name}");
            }
        }

        public void BindPipeline(IntPtr pass, IntPtr pipeline)
        {
            CommandBuffer commands = InRender(pass);
            commands.Pipeline = Get<Pipeline>(pipeline);
            Calls.Add($"bind {commands.Pipeline.Name}");
        }

        public void SetViewport(IntPtr pass, in SDL_GPUViewport v)
        {
            InRender(pass);
            Check(v.min_depth == 0 && v.max_depth == 1, "another depth range");
            Calls.Add($"viewport:{v.x},{v.y} {v.w}x{v.h}");
        }

        public void SetScissor(IntPtr pass, in SDL_Rect r)
        {
            Resource target = InRender(pass).Colour;
            Check(r.x >= 0 && r.y >= 0 && r.w >= 0 && r.h >= 0 && r.x + r.w <= target.Width && r.y + r.h <= target.Height, "a scissor outside the target");
            Calls.Add($"scissor:{r.x},{r.y} {r.w}x{r.h}");
        }

        public void SetStencilReference(IntPtr pass, byte reference)
        {
            InRender(pass);
            Calls.Add($"stencil:{reference}");
        }

        public void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count)
        {
            CommandBuffer commands = InRender(pass);
            string names = "";

            for (uint i = 0; i < count; i++)
            {
                Resource texture = Get<Resource>(bindings[i].texture);
                SDL_GPUFilter filter = Get<Sampler>(bindings[i].sampler).Info.min_filter;
                Use(commands, texture.Active);
                commands.Textures[first + i] = texture;
                names += $" {texture.Name}{(filter == SDL_GPUFilter.SDL_GPU_FILTER_LINEAR ? " linear" : "")}";
            }

            Calls.Add($"textures{first}:{names}");
        }

        public void PushVertexUniforms(IntPtr commands, void* data, uint size)
        {
            Get<CommandBuffer>(commands).VertexUniforms = true;
            VertexUniforms = new ReadOnlySpan<byte>(data, (int)size).ToArray();
            Calls.Add("uniforms vertex");
        }

        public void PushPixelUniforms(IntPtr commands, void* data, uint size)
        {
            Get<CommandBuffer>(commands).PixelUniforms = true;
            PixelUniforms = new ReadOnlySpan<byte>(data, (int)size).ToArray();
            Calls.Add("uniforms pixel");
        }

        public void DrawIndexed(IntPtr pass, uint indices, uint firstIndex)
        {
            CommandBuffer commands = CheckDraw(pass);
            Check(commands.Indices != null && (firstIndex + indices) * 2 <= commands.Indices.Data.Length, "outside the indices");
            Calls.Add($"draw {indices} from {firstIndex}");

            if (RecordsDraws)
            {
                Store vertices = commands.Vertices[0], used = commands.Indices;
                int offset = (int)commands.VertexOffsets[0];
                commands.Work.Add(() => Draws.Add(new Drawn(vertices.Data.AsSpan(offset).ToArray(), (byte[])used.Data.Clone(), null)));
            }
        }

        public void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance)
        {
            CheckDraw(pass);
            Calls.Add($"draw {vertices} x {instances} from {firstInstance}");
        }

        // SDL looks at none of this in a release, and then the drivers do what they like
        private CommandBuffer CheckDraw(IntPtr pass)
        {
            CommandBuffer commands = InRender(pass);
            Pipeline pipeline = commands.Pipeline;

            if (pipeline == null)
            {
                Errors.Add("a draw without a pipeline");

                return commands;
            }

            Check(commands.VertexUniforms && commands.PixelUniforms, "a draw without uniforms");
            Check(commands.Textures.Take(pipeline.Pixel.Samplers).All(t => t != null && _objects.ContainsValue(t)), "a draw without a texture");
            Check(pipeline.Attributes.All(a => commands.Vertices[a.buffer_slot] != null), "a draw without vertices");
            int last = Array.FindLastIndex(commands.Vertices, v => v != null);
            Check(commands.Vertices.Take(last + 1).All(v => v != null), "a gap below a bound vertex buffer: the Vulkan driver binds from 0 on");
            Check(commands.Colour.Format == pipeline.Colour.format && commands.Depth?.Format == pipeline.DepthFormat, "a pipeline for another target");

            return commands;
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
        public ReadOnlySpan<byte> ErrorBytes => default;
        public long Milliseconds => 0;
        public void Pause(int milliseconds) { }
        public void ClearError() { }
        public bool HasDevice(string driver, SDL_GPUShaderFormat formats) => true;
        public IntPtr CreateDevice(string driver, SDL_GPUShaderFormat formats, bool debug) => Next();
        public void DestroyDevice(IntPtr device) { }
        public string Adapter(IntPtr device) => null;
        public bool WaitIdle(IntPtr device) => true;
        public void WindowSize(IntPtr window, out int width, out int height) => (width, height) = (64, 32);
        public bool WindowShows(IntPtr window) => true;
        public bool ClaimWindow(IntPtr device, IntPtr window) => true;
        public void ReleaseWindow(IntPtr device, IntPtr window) { }
        public bool SupportsPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => true;
        public bool SetPresentMode(IntPtr device, IntPtr window, SDL_GPUPresentMode mode) => true;

        public bool AcquireSwapchain(IntPtr commands, IntPtr window, out IntPtr texture, out uint width, out uint height)
        {
            (texture, width, height) = (1, 64, 32);

            return true;
        }

        public void Blit(IntPtr commands, in SDL_GPUBlitInfo info) { }
        public int DisplayCount => 1;
        public string DisplayName(int index) => "";
        public string Driver(IntPtr device) => "vulkan";
        public bool Supports(IntPtr device, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage) => true;
        public SDL_GPUShaderFormat ShaderFormats(IntPtr device) => SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
        public IntPtr CreateTexture(IntPtr device, in SDL_GPUTextureCreateInfo info) => Next();
        public IntPtr CreateTarget(IntPtr device, in SDL_GPUTextureCreateInfo info, in SDL_FColor clear, float clearDepth) => Next();
        public SDL_GPUTextureFormat WindowFormat(IntPtr device, IntPtr window) => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM;
        public IntPtr CreateSampler(IntPtr device, in SDL_GPUSamplerCreateInfo info) => Next();
        public void ReleaseSampler(IntPtr device, IntPtr sampler) { }
        public IntPtr CreateShader(IntPtr device, in SDL_GPUShaderCreateInfo info) => Next();
        public void ReleaseShader(IntPtr device, IntPtr shader) { }
        public IntPtr CreatePipeline(IntPtr device, in SDL_GPUGraphicsPipelineCreateInfo info) => Next();
        public void ReleasePipeline(IntPtr device, IntPtr pipeline) { }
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

        public bool Cancel(IntPtr commands) => true;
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
        public void BindPipeline(IntPtr pass, IntPtr pipeline) { }
        public void SetViewport(IntPtr pass, in SDL_GPUViewport viewport) { }
        public void SetScissor(IntPtr pass, in SDL_Rect rect) { }
        public void SetStencilReference(IntPtr pass, byte reference) { }
        public void BindVertexBuffers(IntPtr pass, uint first, SDL_GPUBufferBinding* bindings, uint count) { }
        public void BindPixelTextures(IntPtr pass, uint first, SDL_GPUTextureSamplerBinding* bindings, uint count) { }
        public void PushVertexUniforms(IntPtr commands, void* data, uint size) { }
        public void PushPixelUniforms(IntPtr commands, void* data, uint size) { }
        public void DrawIndexed(IntPtr pass, uint indices, uint firstIndex) { }
        public void Draw(IntPtr pass, uint vertices, uint instances, uint firstInstance) { }
        public void BindIndexBuffer(IntPtr pass, in SDL_GPUBufferBinding binding) { }
    }
}
