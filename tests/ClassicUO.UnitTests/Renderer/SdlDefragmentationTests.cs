extern alias sdl3core;

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;
using static sdl3core::SDL3.SDL;

namespace ClassicUO.UnitTests.Renderer
{
    // Our SDL fork never defragments video memory: the copies were followed by driver resets when the window was enlarged.
    // This takes a real Vulkan device (no window) through the steps that made SDL move images, on the SDL3.dll we ship.
    [Collection(nameof(SdlVideoCollection))]
    public sealed class SdlDefragmentationTests
    {
        private const uint Side = 1600; // 10 MiB as RGBA8: six fit in one of SDL's 64 MiB blocks

        [VulkanDeviceFact]
        public void No_image_moves_when_a_new_one_fits_in_no_hole()
        {
            Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
            VulkanDeviceFactAttribute.ForceVulkan();
            IntPtr device = IntPtr.Zero;

            try
            {
                device = SDL_CreateGPUDevice(SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, false, "vulkan");
                Assert.True(device != IntPtr.Zero, SDL_GetError());

                IntPtr[] textures = Enumerable.Range(0, 6).Select(_ => CreateTarget(device, Side, Side)).ToArray();
                IntPtr[] blocks = textures.Select(Block).ToArray();
                int blockCount = blocks.Distinct().Count();

                Assert.True(blockCount == 1, $"Not testable here: the six images are in {blockCount} blocks of video memory, not one, so nothing would be moved.");

                IntPtr commands = SDL_AcquireGPUCommandBuffer(device);

                foreach (IntPtr texture in textures)
                {
                    Clear(commands, texture, cycle: false);
                }

                Submit(device, commands);

                // two holes of 10 MiB that are not neighbours
                SDL_ReleaseGPUTexture(device, textures[1]);
                SDL_ReleaseGPUTexture(device, textures[3]);
                SubmitEmpty(device, 3);

                IntPtr[] kept = [textures[0], textures[2], textures[4], textures[5]];
                IntPtr[] before = kept.Select(ActiveImage).ToArray();

                // 16 MiB: needs a new block, which is what made SDL mark the first one; the next submit moved its images
                IntPtr larger = CreateTarget(device, 2560, 1600);
                Assert.True(Block(larger) != blocks[0], "Not testable here: the larger image fitted in the first block, so nothing would be moved.");
                SubmitEmpty(device, 5);

                Assert.Equal(before, kept.Select(ActiveImage));

                // The control: cycling a target in use gives it another image. If this fails, SDL's struct has changed and
                // ActiveImage reads something else, so the comparison above proves nothing.
                commands = SDL_AcquireGPUCommandBuffer(device);
                Clear(commands, kept[0], cycle: false);
                Clear(commands, kept[0], cycle: true);
                Assert.NotEqual(before[0], ActiveImage(kept[0]));
                Submit(device, commands);

                foreach (IntPtr texture in kept.Append(larger))
                {
                    SDL_ReleaseGPUTexture(device, texture);
                }
            }
            finally
            {
                if (device != IntPtr.Zero)
                {
                    SDL_DestroyGPUDevice(device);
                }

                SDL_ResetHint(SDL_HINT_GPU_DRIVER);
                SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            }
        }

        // The block of video memory an image is in. SDL's VulkanTexture is the container (the handle), an index and the used
        // region; VulkanMemoryUsedRegion starts with its allocation.
        private static IntPtr Block(IntPtr texture)
        {
            IntPtr image = ActiveImage(texture);
            Assert.True(Marshal.ReadIntPtr(image) == texture, "SDL's texture struct has changed.");

            return Marshal.ReadIntPtr(Marshal.ReadIntPtr(image, 2 * IntPtr.Size));
        }

        // SDL has no call that tells which image is behind a texture. A handle is SDL's VulkanTextureContainer
        // (SDL_gpu_vulkan.c): the create info, then the pointer to the active image, which a move replaces.
        private static IntPtr ActiveImage(IntPtr texture)
        {
            int pointer = (Unsafe.SizeOf<SDL_GPUTextureCreateInfo>() + IntPtr.Size - 1) / IntPtr.Size * IntPtr.Size;

            return Marshal.ReadIntPtr(texture, pointer);
        }

        private static IntPtr CreateTarget(IntPtr device, uint width, uint height)
        {
            var info = new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D,
                format = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM,
                usage = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET,
                width = width,
                height = height,
                layer_count_or_depth = 1,
                num_levels = 1
            };

            IntPtr texture = SDL_CreateGPUTexture(device, in info);
            Assert.True(texture != IntPtr.Zero, SDL_GetError());

            return texture;
        }

        private static void Clear(IntPtr commands, IntPtr texture, bool cycle)
        {
            var target = new SDL_GPUColorTargetInfo
            {
                texture = texture,
                load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR,
                store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE,
                cycle = cycle
            };

            SDL_EndGPURenderPass(SDL_BeginGPURenderPass(commands, new Span<SDL_GPUColorTargetInfo>(ref target), 1,
                in Unsafe.NullRef<SDL_GPUDepthStencilTargetInfo>()));
        }

        private static void Submit(IntPtr device, IntPtr commands)
        {
            IntPtr fence = SDL_SubmitGPUCommandBufferAndAcquireFence(commands);
            Assert.True(fence != IntPtr.Zero, SDL_GetError());
            SDL_WaitForGPUFences(device, true, new Span<IntPtr>(ref fence), 1);
            SDL_ReleaseGPUFence(device, fence);
        }

        // SDL destroys released images, and moved images, in the submits
        private static void SubmitEmpty(IntPtr device, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Submit(device, SDL_AcquireGPUCommandBuffer(device));
            }
        }
    }

    /// <summary>SDL's video subsystem is one per process.</summary>
    [CollectionDefinition(nameof(SdlVideoCollection), DisableParallelization = true)]
    public sealed class SdlVideoCollection
    {
    }

    /// <summary>A fact that is reported as skipped where the SDL fork's build is not used or SDL finds no Vulkan device.</summary>
    public sealed class VulkanDeviceFactAttribute : FactAttribute
    {
        private static readonly Lazy<string> _missing = new(Missing);

        // SDL_GPU_DRIVER in the environment would override the "vulkan" asked for by name; undone by SDL_ResetHint
        internal static void ForceVulkan() => SDL_SetHintWithPriority(SDL_HINT_GPU_DRIVER, "vulkan", SDL_HintPriority.SDL_HINT_OVERRIDE);

        public VulkanDeviceFactAttribute()
        {
            Skip = _missing.Value;
        }

        private static string Missing()
        {
            if (!OperatingSystem.IsWindows())
            {
                return "the Linux and macOS SDL are upstream builds without our fork's patches";
            }

            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
            {
                return $"no SDL video: {SDL_GetError()}";
            }

            ForceVulkan();

            try
            {
                return SDL_GPUSupportsShaderFormats(SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, "vulkan") ? null : $"no Vulkan device: {SDL_GetError()}";
            }
            finally
            {
                SDL_ResetHint(SDL_HINT_GPU_DRIVER);
                SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
            }
        }
    }
}
