using System;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests
{
    public class RendererSelectionTests
    {
        private static readonly DeviceProbe ProbeOk = new(true, null);
        private static readonly DeviceProbe ProbeFail = new(false, "no vulkan");

        private static Func<DeviceProbe> Probe(DeviceProbe result, Action called = null) => () =>
        {
            called?.Invoke();

            return result;
        };

        private static string D3D11() => "D3D11";

        [Theory]
        [InlineData(null, null, "Auto", "default")]
        [InlineData("", null, "Auto", "default")]
        [InlineData("auto", null, "Auto", "settings.json")]
        [InlineData("gpu", null, "Gpu", "settings.json")]
        [InlineData("Legacy", null, "Legacy", "settings.json")]
        [InlineData("legacy", "gpu", "Gpu", "-worldrenderer")]
        [InlineData("gpu", "legacy", "Legacy", "-worldrenderer")]
        [InlineData("gpu", "AUTO", "Auto", "-worldrenderer")]
        [InlineData("legacy", " ", "Legacy", "settings.json")]
        [InlineData("compatibility", null, "Legacy", "settings.json")]
        [InlineData("auto", "Compatibility", "Legacy", "-worldrenderer")]
        public void ParseMode_CommandLineOverridesSetting(string setting, string arg, string expected, string source)
        {
            RendererSelection.ParseMode(setting, arg, out string actualSource, out string warning).ToString().Should().Be(expected);
            actualSource.Should().Be(source);
            warning.Should().BeNull();
        }

        [Theory]
        [InlineData(null, null, "Fna", false)]
        [InlineData(" ", " ", "Fna", false)]
        [InlineData("FNA", null, "Fna", false)]
        [InlineData("Gles", "", "Gles", false)]
        [InlineData("gles", "fna", "Fna", false)]
        [InlineData("fna", "gles", "Gles", false)]
        [InlineData("SdlGpu", null, "SdlGpu", false)]
        [InlineData("fna", "sdlgpu", "SdlGpu", false)]
        [InlineData(" auto ", null, "Auto", false)]
        [InlineData("vulkan", null, "Fna", true)]
        public void GraphicsBackend_IsFna_UnlessAnotherIsAskedFor(string setting, string over, string expected, bool warns)
        {
            RendererSelection.ParseBackend(setting, over, out string warning).ToString().Should().Be(expected);
            (warning != null).Should().Be(warns);
        }

        [Fact]
        public void Gles_NeedsCompatibilityAndOurWindow()
        {
            RendererSelection.ChooseBackend(GraphicsBackend.Gles, WorldRendererMode.Legacy, true, false).Should().Be(new BackendDecision(GraphicsBackend.Gles, null));
            Refused(WorldRendererMode.Legacy, ownWindow: false, macOS: false).Should().Contain("own_window");
            Refused(WorldRendererMode.Legacy, ownWindow: true, macOS: true).Should().Contain("macOS");
        }

        [Fact]
        public void SdlGpu_NeedsOurWindow()
        {
            foreach (GraphicsBackend backend in new[] { GraphicsBackend.SdlGpu, GraphicsBackend.Auto })
            {
                foreach (bool macOS in new[] { false, true })
                {
                    RendererSelection.ChooseBackend(backend, WorldRendererMode.Legacy, true, macOS).Should().Be(new BackendDecision(backend, null));
                    Refused(WorldRendererMode.Legacy, false, macOS, backend).Should().Contain("own_window");
                }
            }
        }

        [Theory]
        [InlineData("Auto")]
        [InlineData("Gpu")]
        public void GpuRendererWithGles_IsRefusedClearly(string mode) =>
            Refused(System.Enum.Parse<WorldRendererMode>(mode), true, false).Should().Contain("\"world_renderer\" to \"compatibility\"");

        [Theory]
        [InlineData("Auto")]
        [InlineData("Gpu")]
        public void TheGpuRenderer_DrawsOnOurSdlGpu(string mode)
        {
            WorldRendererMode world = System.Enum.Parse<WorldRendererMode>(mode);

            foreach (GraphicsBackend backend in new[] { GraphicsBackend.SdlGpu, GraphicsBackend.Auto })
            {
                RendererSelection.ChooseBackend(backend, world, true, false).Should().Be(new BackendDecision(backend, null));
                Refused(world, false, false, backend).Should().Contain("own_window");
            }
        }

        // auto stays Compatibility there until the GPU renderer has been seen on a Mac
        [Theory]
        [InlineData("Legacy", "Legacy")]
        [InlineData("Auto", "Legacy")]
        [InlineData("Gpu", "Gpu")]
        public void MacOs_PicksMetal_ForBothRenderers(string mode, string renderer)
        {
            WorldRendererMode world = System.Enum.Parse<WorldRendererMode>(mode);

            foreach (GraphicsBackend backend in new[] { GraphicsBackend.SdlGpu, GraphicsBackend.Auto })
            {
                RendererSelection.ChooseBackend(backend, world, true, true).Should().Be(new BackendDecision(backend, null));
                Steps(backend.ToString(), 0, "macOS", world != WorldRendererMode.Legacy).Should().Be("Metal");
                Refused(world, false, true, backend).Should().Contain("own_window");
            }

            bool made = false;
            PostDeviceDecision post = RendererSelection.AfterDevice(BeforeDeviceOnMacOs(world), "metal", () => { made = true; return null; }, ownDevice: true, adapter: "Apple M1");
            post.Outcome.ToString().Should().Be(renderer);
            made.Should().Be(renderer == "Gpu");
            if (world == WorldRendererMode.Auto) post.Reason.Should().Contain("Metal").And.Contain("world_renderer");
        }

        [Fact]
        public void MacOs_NeverAsksForVulkanOrOpenGl()
        {
            foreach (WorldRendererMode world in System.Enum.GetValues<WorldRendererMode>())
            {
                foreach (GraphicsBackend backend in new[] { GraphicsBackend.SdlGpu, GraphicsBackend.Auto })
                {
                    foreach (byte forced in new byte[] { 0, 1, 2 })
                    {
                        BackendDecision decision = RendererSelection.ChooseBackend(backend, world, true, true);
                        BackendStep[] steps = RendererSelection.Steps(decision.Backend, forced, false, true, world != WorldRendererMode.Legacy);
                        steps.Should().Equal(new BackendStep(GraphicsBackend.SdlGpu, "metal"));
                        RendererSelection.OtherDriver(steps, steps[0]).Should().BeNull("a new device after a loss is Metal's too");
                    }
                }

                BeforeDeviceOnMacOs(world).Fna3dDriver.Should().BeNull();
                Refused(world, true, true, GraphicsBackend.Gles).Should().Contain("macOS");
            }
        }

        private static PreDeviceDecision BeforeDeviceOnMacOs(WorldRendererMode mode) => RendererSelection.BeforeDevice(mode, null,
            () => throw new InvalidOperationException("probed"), () => throw new InvalidOperationException("legacy driver"), macOS: true);

        [Theory]
        [InlineData("Microsoft Basic Render Driver", true)] // WARP
        [InlineData("Google Inc. (Microsoft) ANGLE (Microsoft, Microsoft Basic Render Driver Direct3D11 vs_5_0 ps_5_0)", true)]
        [InlineData("Mesa llvmpipe (LLVM 19.1.7, 256 bits)", true)] // Mesa's for Vulkan (lavapipe) has this name too
        [InlineData("Mesa softpipe", true)]
        [InlineData("SwiftShader Device (Subzero)", true)]
        [InlineData("NVIDIA GeForce RTX 3090 Ti", false)]
        [InlineData("Intel(R) UHD Graphics 770", false)]
        [InlineData("Apple M1", false)]
        [InlineData("Apple Paravirtual device", false)] // in a virtual Mac: the chip of the real one
        [InlineData(null, false)]
        public void SoftwareAdapter_IsKnownByItsName(string adapter, bool software) => RendererSelection.IsSoftwareAdapter(adapter).Should().Be(software);

        [Fact]
        public void SoftwareAdapter_StartsCompatibility_NotTheGpuRenderer()
        {
            const string Warp = "Microsoft Basic Render Driver";
            var auto = new PreDeviceDecision(WorldRendererMode.Auto, true, null, null, true);
            PostDeviceDecision post = RendererSelection.AfterDevice(auto, "direct3d12", () => throw new InvalidOperationException("world"), ownDevice: true, adapter: Warp);
            post.Outcome.Should().Be(RendererOutcome.Legacy);
            post.Reason.Should().Contain("software");

            // who asks for the GPU renderer gets it, and with FNA nothing changes
            RendererSelection.AfterDevice(auto with { Mode = WorldRendererMode.Gpu }, "direct3d12", () => null, ownDevice: true, adapter: Warp).Outcome.Should().Be(RendererOutcome.Gpu);
            RendererSelection.AfterDevice(auto, "vulkan", () => null, adapter: Warp).Outcome.Should().Be(RendererOutcome.Gpu);
        }

        [Theory]
        [InlineData("SdlGpu", 0, "windows", "Vulkan, Direct3D 12")]
        [InlineData("Auto", 0, "windows", "Vulkan, Direct3D 12")]
        [InlineData("Auto", 1, "windows", "Vulkan, Direct3D 12")] // OpenGL never draws it
        [InlineData("SdlGpu", 2, "windows", "Vulkan")]
        [InlineData("Auto", 0, "linux", "Vulkan")]
        [InlineData("Fna", 0, "windows", "")]
        public void ForTheGpuRenderer_VulkanIsFirst_AndOpenGlEsNever(string backend, byte forced, string system, string expected) =>
            Steps(backend, forced, system, true).Should().Be(expected);

        // what was found out about FNA3D's driver is of no concern to a device of ours
        [Theory]
        [InlineData("Auto", "vulkan")]
        [InlineData("Gpu", "direct3d12")]
        public void OnOurDevice_TheGpuRendererNeedsNoVulkanOfFna3D(string mode, string driver)
        {
            var pre = new PreDeviceDecision(System.Enum.Parse<WorldRendererMode>(mode), false, null, "no Vulkan with FNA3D", true);
            RendererSelection.AfterDevice(pre, driver, () => null, ownDevice: true).Should().Be(new PostDeviceDecision(RendererOutcome.Gpu, null));
            RendererSelection.AfterDevice(pre, driver, () => "no pack", ownDevice: true).Reason.Should().Be("no pack");
            RendererSelection.AfterDevice(pre with { Mode = WorldRendererMode.Legacy }, driver, () => throw new InvalidOperationException(), ownDevice: true)
                .Outcome.Should().Be(RendererOutcome.Legacy);
        }

        [Theory]
        [InlineData("Fna", "windows", "")]
        [InlineData("Gles", "windows", "OpenGL ES")]
        [InlineData("SdlGpu", "windows", "Direct3D 12, Vulkan")]
        [InlineData("SdlGpu", "linux", "Vulkan")]
        [InlineData("SdlGpu", "macOS", "Metal")]
        [InlineData("Auto", "windows", "OpenGL ES, Direct3D 12, Vulkan")]
        [InlineData("Auto", "linux", "OpenGL ES, Vulkan")]
        [InlineData("Auto", "macOS", "Metal")]
        public void Steps_AreInThePlansOrder(string backend, string system, string expected) => Steps(backend, 0, system).Should().Be(expected);

        [Theory]
        [InlineData("Auto", 1, "windows", "OpenGL ES")]
        [InlineData("Auto", 1, "linux", "OpenGL ES")]
        [InlineData("Auto", 2, "windows", "Vulkan")]
        [InlineData("Auto", 2, "linux", "Vulkan")]
        [InlineData("SdlGpu", 2, "windows", "Vulkan")]
        [InlineData("SdlGpu", 1, "windows", "Direct3D 12, Vulkan")] // the newer setting is the clearer one
        [InlineData("Gles", 2, "windows", "OpenGL ES")]
        [InlineData("Auto", 1, "macOS", "Metal")] // which has neither
        [InlineData("Auto", 2, "macOS", "Metal")]
        [InlineData("Fna", 2, "windows", "")]
        [InlineData("Auto", 7, "linux", "OpenGL ES, Vulkan")]
        public void ForceDriver_MapsToTheNewBackends(string backend, byte forced, string system, string expected) => Steps(backend, forced, system).Should().Be(expected);

        private static string Steps(string backend, byte forced, string system, bool gpuWorld = false) => string.Join(", ", System.Array.ConvertAll(
            RendererSelection.Steps(System.Enum.Parse<GraphicsBackend>(backend), forced, system == "windows", system == "macOS", gpuWorld), s => s.Name));

        [Fact]
        public void OurSdlGpu_IsNotTakenForFna3Ds()
        {
            RendererSelection.LibraryText("SDL_GPU vulkan").Should().Be("SDL_GPU vulkan");
            RendererSelection.LibraryText("SDLGPU").Should().Be("FNA3D SDLGPU");
            RendererSelection.DeviceText(null, "Card", "SDL_GPU metal", true).Should().Be("SDL_GPU metal, Card");
        }

        private static string Refused(WorldRendererMode mode, bool ownWindow, bool macOS, GraphicsBackend backend = GraphicsBackend.Gles)
        {
            BackendDecision decision = RendererSelection.ChooseBackend(backend, mode, ownWindow, macOS);
            decision.Backend.Should().Be(GraphicsBackend.Fna);

            return decision.Refusal;
        }

        [Fact]
        public void Fna_IsTheDefault_AndNeverRefused()
        {
            new ClassicUO.Configuration.Settings().GraphicsBackend.Should().Be("fna");

            foreach (WorldRendererMode mode in System.Enum.GetValues<WorldRendererMode>())
            {
                RendererSelection.ChooseBackend(GraphicsBackend.Fna, mode, false, true).Should().Be(new BackendDecision(GraphicsBackend.Fna, null));
            }
        }

        [Theory]
        [InlineData("legacy", "Legacy")]
        [InlineData("Compatibility", "Legacy")]
        [InlineData("auto", "Auto")]
        [InlineData("gpu", "Gpu")]
        public void ParseMode_AcceptsEachSettingValue(string setting, string expected)
        {
            RendererSelection.ParseMode(setting, null, out _, out string warning).ToString().Should().Be(expected);
            warning.Should().BeNull();
        }

        [Theory]
        [InlineData("Auto")]
        [InlineData("Gpu")]
        [InlineData("Legacy")]
        public void SettingValue_RoundTripsThroughParseMode(string modeName)
        {
            var mode = System.Enum.Parse<WorldRendererMode>(modeName);
            RendererSelection.ParseMode(RendererSelection.SettingValue(mode), null, out _, out _).Should().Be(mode);
        }

        [Fact]
        public void ParseMode_UnknownValue_IsAutoWithWarning()
        {
            RendererSelection.ParseMode("vulkan", null, out _, out string warning).Should().Be(WorldRendererMode.Auto);
            warning.Should().Contain("vulkan");
        }

        [Fact]
        public void ForcedLegacy_NeverProbes_AndKeepsTheDefaultDevice()
        {
            bool probed = false;
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Legacy, null, Probe(ProbeOk, () => probed = true), D3D11);

            probed.Should().BeFalse();
            pre.GpuCandidate.Should().BeFalse();
            pre.Fna3dDriver.Should().BeNull();
            RendererSelection.AfterDevice(pre, "vulkan", () => throw new InvalidOperationException()).Outcome.Should().Be(RendererOutcome.Legacy);
        }

        [Fact]
        public void Auto_ProbeOk_WorldOk_IsGpu()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeOk), D3D11);

            pre.GpuCandidate.Should().BeTrue();
            pre.Fna3dDriver.Should().BeNull();
            RendererSelection.AfterDevice(pre, "vulkan", () => null).Should().Be(new PostDeviceDecision(RendererOutcome.Gpu, null));
        }

        [Fact]
        public void Auto_DeviceProbeFails_IsLegacyOnTheLegacyDriver()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeFail), D3D11);

            pre.GpuCandidate.Should().BeFalse();
            pre.Fna3dDriver.Should().Be("D3D11");
            pre.Reason.Should().Be("no vulkan");

            var post = RendererSelection.AfterDevice(pre, null, () => throw new InvalidOperationException());
            post.Should().Be(new PostDeviceDecision(RendererOutcome.Legacy, "no vulkan"));
        }

        [Fact]
        public void Auto_WorldProbeFails_IsLegacyOnTheSdlGpuDevice()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, "vulkan", () => "pack missing").Should().Be(new PostDeviceDecision(RendererOutcome.Legacy, "pack missing"));
        }

        [Fact]
        public void Auto_Fna3dLandsOffSdlGpu_IsLegacy()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeOk), D3D11);
            bool worldCalled = false;

            var post = RendererSelection.AfterDevice(pre, null, () => { worldCalled = true; return null; });

            post.Outcome.Should().Be(RendererOutcome.Legacy);
            worldCalled.Should().BeFalse();
        }

        [Fact]
        public void SdlGpuOnAnotherBackend_IsNotGpu()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, "direct3d12", () => null).Outcome.Should().Be(RendererOutcome.Legacy);
        }

        [Theory]
        [InlineData("OpenGL")]
        [InlineData("D3D11")]
        public void Auto_UserForcedNonSdlGpuDriver_IsLegacyWithoutProbe(string driver)
        {
            bool probed = false;
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, driver, Probe(ProbeOk, () => probed = true), D3D11);

            probed.Should().BeFalse();
            pre.Fna3dDriver.Should().BeNull("the user's driver stays");
            pre.Reason.Should().Contain(driver);
            RendererSelection.AfterDevice(pre, null, () => null).Outcome.Should().Be(RendererOutcome.Legacy);
        }

        [Fact]
        public void Auto_UserForcedVulkan_ProbeFails_KeepsTheUsersDriver()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, "Vulkan", Probe(ProbeFail), D3D11);

            pre.Fna3dDriver.Should().BeNull();
            pre.GpuCandidate.Should().BeFalse();
        }

        [Fact]
        public void Auto_UserForcedVulkan_ProbeOk_IsGpu()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, "Vulkan", Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, "vulkan", () => null).Outcome.Should().Be(RendererOutcome.Gpu);
        }

        [Fact]
        public void ForcedGpu_ProbeOk_WorldOk_IsGpu()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, null, Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, "vulkan", () => null).Outcome.Should().Be(RendererOutcome.Gpu);
        }

        [Fact]
        public void ForcedGpu_DeviceProbeFails_FailsAfterTheDevice_WithoutForcingALegacyDriver()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, null, Probe(ProbeFail), D3D11);

            pre.Fna3dDriver.Should().BeNull();
            // even if FNA3D then gets an SDL_GPU device (a simulated failure), the probe's answer stands
            RendererSelection.AfterDevice(pre, "vulkan", () => null).Should().Be(new PostDeviceDecision(RendererOutcome.Fail, "no vulkan"));
        }

        [Fact]
        public void ForcedGpu_WorldFails_OrNoSdlGpu_Fails()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, null, Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, "vulkan", () => "boom").Should().Be(new PostDeviceDecision(RendererOutcome.Fail, "boom"));
            RendererSelection.AfterDevice(pre, null, () => null).Outcome.Should().Be(RendererOutcome.Fail);
        }

        [Fact]
        public void Auto_NoSpirvShaders_IsLegacyOnTheLegacyDriver_WithoutProbe()
        {
            bool probed = false;
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, null, Probe(ProbeOk, () => probed = true), D3D11, spirvShaders: false);

            probed.Should().BeFalse();
            pre.GpuCandidate.Should().BeFalse();
            pre.Fna3dDriver.Should().Be("D3D11");
            pre.Reason.Should().Contain("SPIR-V");

            var post = RendererSelection.AfterDevice(pre, "vulkan", () => throw new InvalidOperationException());
            post.Outcome.Should().Be(RendererOutcome.Legacy);
            post.Reason.Should().Contain("SPIR-V");
        }

        [Fact]
        public void Auto_NoSpirvShaders_UserForcedVulkan_KeepsTheUsersDriver_IsLegacy()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, "Vulkan", Probe(ProbeOk), D3D11, spirvShaders: false);

            pre.Fna3dDriver.Should().BeNull();
            RendererSelection.AfterDevice(pre, "vulkan", () => null).Outcome.Should().Be(RendererOutcome.Legacy);
        }

        [Fact]
        public void ForcedGpu_NoSpirvShaders_FailsWithTheReason()
        {
            bool probed = false;
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, null, Probe(ProbeOk, () => probed = true), D3D11, spirvShaders: false);

            probed.Should().BeFalse();
            pre.Fna3dDriver.Should().BeNull();

            var post = RendererSelection.AfterDevice(pre, "vulkan", () => null);
            post.Outcome.Should().Be(RendererOutcome.Fail);
            post.Reason.Should().Contain("SPIR-V");
        }

        [Fact]
        public void ForcedLegacy_NoSpirvShaders_IsLegacy()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Legacy, null, Probe(ProbeOk), D3D11, spirvShaders: false);

            pre.Fna3dDriver.Should().BeNull();
            RendererSelection.AfterDevice(pre, "vulkan", () => null).Should().Be(new PostDeviceDecision(RendererOutcome.Legacy, "forced"));
        }

        [Fact]
        public void ForcedGpu_WithForcedOpenGL_Fails()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, "OpenGL", Probe(ProbeOk), D3D11);

            RendererSelection.AfterDevice(pre, null, () => null).Outcome.Should().Be(RendererOutcome.Fail);
        }

        // macOS: the client is not switched to Uo.Render's Metal shaders and FNA3D's SDL_GPU driver takes only MSL there, so nothing is probed (the
        // Vulkan probe could start MoltenVK) and FNA3D keeps its own driver order: SDL_GPU on Metal, then OpenGL
        [Theory]
        [InlineData(null)]
        [InlineData("OpenGL")]
        [InlineData("Vulkan")]
        [InlineData("Metal")]
        public void MacOS_Auto_IsLegacy_WithoutAProbeOrAForcedDriver(string userDriver)
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Auto, userDriver, () => throw new InvalidOperationException("probed"),
                () => throw new InvalidOperationException("legacy driver"), macOS: true);

            pre.GpuCandidate.Should().BeFalse();
            pre.Probed.Should().BeFalse();
            pre.Fna3dDriver.Should().BeNull();

            var post = RendererSelection.AfterDevice(pre, null, () => throw new InvalidOperationException("world"));
            post.Outcome.Should().Be(RendererOutcome.Legacy);
            post.Reason.Should().Contain("Metal");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("vulkan")]
        [InlineData("metal")]
        public void MacOS_ForcedGpu_FailsWithTheMetalReason(string sdlGpuDriver)
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Gpu, null, () => throw new InvalidOperationException("probed"), D3D11, macOS: true);
            var post = RendererSelection.AfterDevice(pre, sdlGpuDriver, () => throw new InvalidOperationException("world"));

            post.Outcome.Should().Be(RendererOutcome.Fail);
            post.Reason.Should().Contain("Metal");
        }

        [Fact]
        public void MacOS_ForcedLegacy_IsLegacy()
        {
            var pre = RendererSelection.BeforeDevice(WorldRendererMode.Legacy, null, () => throw new InvalidOperationException("probed"), D3D11, macOS: true);

            pre.Fna3dDriver.Should().BeNull();
            RendererSelection.AfterDevice(pre, null, () => null).Should().Be(new PostDeviceDecision(RendererOutcome.Legacy, "forced"));
        }

        [Theory]
        [InlineData("vulkan", "GeForce", "SDLGPU", false, "SDL_GPU vulkan, GeForce")]
        [InlineData("vulkan", null, "SDLGPU", false, "SDL_GPU vulkan, unknown adapter")]
        [InlineData(null, null, "D3D11", false, "FNA3D D3D11")]
        [InlineData(null, null, "SDLGPU", false, "FNA3D SDLGPU")]
        [InlineData(null, null, "SDLGPU", true, "FNA3D SDLGPU (Metal)")]
        [InlineData(null, null, "OpenGL", true, "FNA3D OpenGL")]
        [InlineData("metal", "Apple M1", "SDLGPU", true, "SDL_GPU metal, Apple M1")]
        public void DeviceText_NamesTheDriverInUse(string sdlGpuDriver, string adapter, string fna3d, bool macOS, string expected)
        {
            RendererSelection.DeviceText(sdlGpuDriver, adapter, fna3d, macOS).Should().Be(expected);
        }

        [Theory]
        [InlineData("Vulkan", true)]
        [InlineData("sdlgpu", true)]
        [InlineData("D3D12", true)]
        [InlineData("D3D11", false)]
        [InlineData("OpenGL", false)]
        [InlineData(null, false)]
        public void IsSdlGpuDriver(string driver, bool expected)
        {
            RendererSelection.IsSdlGpuDriver(driver).Should().Be(expected);
        }
    }
}
