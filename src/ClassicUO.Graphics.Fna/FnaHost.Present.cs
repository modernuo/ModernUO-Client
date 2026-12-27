// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.Fna
{
    public sealed partial class FnaHost
    {
        internal const string MailboxHint = "FNA3D_VULKAN_FORCE_MAILBOX_VSYNC";

        public override bool VSync => _device.WantedVSync;

        public override bool VSyncInForce => _device.VSyncInForce;

        public override void SetVSync(bool on)
        {
            CheckThread();

            if (_device.WantedVSync != on)
            {
                _device.WantedVSync = on;
                _device.ApplyChanges();
            }
        }

        public override void SetMailbox(bool on, bool reset)
        {
            CheckThread();
            _device.MailboxHint = on;

            if (reset && _device.WantedVSync)
            {
                _device.ResetDevice();
            }
        }

        // SDL has no getter for a swapchain's mode, so this repeats FNA3D's choice on the inputs FNA3D read at the creation or
        // the reset of the device
        private void RefreshPresentMode()
        {
            bool vsync = _device.VSyncInForce;
            IntPtr device = SdlGpuDevice;
            bool sdlGpu = device != IntPtr.Zero;
            bool hint = sdlGpu && vsync && _device.MailboxHint;
            PresentMode = ChoosePresentMode(vsync, sdlGpu, hint,
                hint && _device.SupportsPresentMode(device, PresentModeKind.Mailbox),
                sdlGpu && !vsync && _device.SupportsPresentMode(device, PresentModeKind.Immediate));
        }

        /// <summary>
        /// FNA3D's choice (FNA3D_Driver_SDL.c XNAToSDL_PresentMode) on the same inputs: FNA3D reads <see cref="MailboxHint"/>
        /// and SDL_WindowSupportsGPUPresentMode at device creation and at every backbuffer reset (ApplyChanges, a vsync
        /// toggle). The hint applies to every SDL_GPU backend despite its name. FNA3D's D3D11 and OpenGL drivers have no
        /// mailbox.
        /// </summary>
        /// <param name="vsync">The presentation interval is One (SynchronizeWithVerticalRetrace).</param>
        /// <param name="sdlGpu">FNA3D runs on its SDL_GPU driver.</param>
        /// <param name="mailboxHint">The hint FNA3D reads (set from vsync_mailbox; an environment variable of the same name wins).</param>
        /// <param name="mailboxSupported">SDL_WindowSupportsGPUPresentMode(MAILBOX) for the window.</param>
        /// <param name="immediateSupported">SDL_WindowSupportsGPUPresentMode(IMMEDIATE) for the window.</param>
        internal static PresentModeKind ChoosePresentMode(bool vsync, bool sdlGpu, bool mailboxHint, bool mailboxSupported, bool immediateSupported)
        {
            if (!sdlGpu)
            {
                return vsync ? PresentModeKind.Vsync : PresentModeKind.Immediate;
            }

            if (vsync)
            {
                return mailboxHint && mailboxSupported ? PresentModeKind.Mailbox : PresentModeKind.Vsync;
            }

            return immediateSupported ? PresentModeKind.Immediate : PresentModeKind.Vsync;
        }
    }
}
