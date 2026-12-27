// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics;

namespace ClassicUO.Host
{
    /// <summary>The backends of ours to try, in their order, and FNA after them. Each refusal is told to
    /// <see cref="RendererStartup"/>.</summary>
    internal sealed class BackendStart
    {
        /// <summary>Asks the driver and makes the host; null when it refuses.</summary>
        /// <param name="driver">What is known of it, or "".</param>
        public delegate GfxHost MakeHost(BackendStep step, out string driver, out string reason);

        private readonly BackendStep[] _steps;
        private readonly MakeHost _make;
        private readonly Func<GfxHost> _fna;
#if CUO_DEVTOOLS
        private readonly bool _debugDevices;
#endif
        private int _next;

        /// <param name="debugDevices">SDL_GPU's devices are made in debug mode.</param>
        public BackendStart(BackendStep[] steps, MakeHost make, Func<GfxHost> fna, bool debugDevices = false)
        {
            (_steps, _make, _fna) = (steps, make, fna);
#if CUO_DEVTOOLS
            _debugDevices = debugDevices;
#endif
        }

        /// <summary>The next host whose driver does not refuse. The window can still refuse it: <see cref="Again"/>.</summary>
        public GfxHost Next()
        {
            while (_next < _steps.Length)
            {
                BackendStep step = _steps[_next++];
                GfxHost host = _make(step, out string driver, out string reason);

                if (host != null)
                {
                    return host;
                }

                Refuse(step, driver, reason);
            }

            return _fna();
        }

        /// <summary>After the window refused the last host; that host and the window are gone.</summary>
        /// <param name="driver">"" when no device was asked for.</param>
        public GfxHost Again(string driver, string reason)
        {
            BackendStep step = _steps[_next - 1];

#if CUO_DEVTOOLS
            // After a Direct3D 12 device in debug mode NVIDIA's driver ends the process when a Vulkan device is destroyed, and
            // FNA3D may take Vulkan too. Without debug mode it does not (SdlGpuDriverTests).
            if (_debugDevices && step.Driver == BackendStep.Direct3D12 && driver != "")
            {
                throw new WindowRefusedException($"{step.Name}: {reason} ({driver}). After a device in debug mode nothing else can be tried; start without CUO_SDLGPU_DEBUG.");
            }
#endif

            Refuse(step, driver, reason);

            return Next();
        }

        private void Refuse(BackendStep step, string driver, string reason) =>
            RendererStartup.RefuseStep(step, driver, reason, _next < _steps.Length ? _steps[_next] : null);
    }
}
