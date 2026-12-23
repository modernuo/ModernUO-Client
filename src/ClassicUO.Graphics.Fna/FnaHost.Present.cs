// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.Fna
{
    public sealed partial class FnaHost
    {
        internal const string MailboxHint = "FNA3D_VULKAN_FORCE_MAILBOX_VSYNC";

        /// <summary>What was asked for.</summary>
        public bool VSync => _device.WantedVSync;

        /// <summary>What the device was made or last reset with.</summary>
        public bool VSyncInForce => _device.VSyncInForce;

        /// <summary>The mode in force.</summary>
        public PresentModeKind PresentMode { get; private set; }

        /// <summary>Resets the device when it changes.</summary>
        public void SetVSync(bool on)
        {
            if (_device.WantedVSync != on)
            {
                _device.WantedVSync = on;
                _device.ApplyChanges();
            }
        }

        /// <summary>vsync_mailbox: vsync presents in mailbox mode where that is supported.</summary>
        /// <param name="reset">Apply it now, which resets the device if vsync is on; otherwise it applies at the next reset.</param>
        public void SetMailbox(bool on, bool reset)
        {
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
