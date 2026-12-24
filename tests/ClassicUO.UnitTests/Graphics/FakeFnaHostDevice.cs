// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>FNA's device without FNA: writes the calls down, and a reset takes over the wanted
    /// settings and raises the event as FNA's does. A change that changes nothing resets nothing.</summary>
    internal sealed class FakeFnaHostDevice : IFnaHostDevice
    {
        public List<string> Calls = new();
        public readonly RecordingGfxDevice Recording = new();
        public int Type = FnaHost.SdlGpuDriver;
        public IntPtr GpuDevice = 7;
        public bool MailboxSupported = true, ImmediateSupported = true, InstancingThrows;
        public bool OutlivesHost; // as the device of FNA's game
        public string[] Displays = { "one", "two" };
        public int Display;
        public ulong WindowFlags = 2;

        private int _width = 800, _height = 480;
        private bool _vsync = true, _changed;
        private Action _reset;

        public bool Exists { get; set; }
        public int WantedWidth => _width;
        public int WantedHeight => _height;
        public void WantSize(int width, int height) => (_width, _height, _changed) = (width, height, true);
        public bool WantedVSync { get => _vsync; set { _vsync = value; _changed = true; } }
        public int BackBufferWidth { get; private set; }
        public int BackBufferHeight { get; private set; }
        public bool VSyncInForce { get; private set; }
        public bool MailboxHint { get; set; }

        public string[] Take()
        {
            string[] calls = Calls.ToArray();
            Calls.Clear();

            return calls;
        }

        public ulong PrepareWindow()
        {
            Calls.Add("prepare");

            return WindowFlags;
        }

        public void Create(IntPtr window, int width, int height)
        {
            Calls.Add($"create {window} {width}x{height}");
            Exists = true;
            _changed = false;
            TakeOver();
        }

        public void Present() => Calls.Add("present");
        public void Dispose()
        {
            Calls.Add("dispose");
            Exists = OutlivesHost;
        }

        public void ApplyChanges()
        {
            if (!_changed)
            {
                return;
            }

            Calls.Add("apply");
            _changed = false;
            TakeOver();
            _reset?.Invoke();
        }

        private void TakeOver() => (BackBufferWidth, BackBufferHeight, VSyncInForce) = (_width, _height, _vsync);

        public void ResetDevice()
        {
            Calls.Add("reset");
            _reset?.Invoke();
        }

        public int DisplayCount => Displays.Length;
        public string DisplayName(int index) => Displays[index];
        public bool IsOnDisplay(int index) => Display == index;

        public void ResetOnDisplay(int index)
        {
            Calls.Add($"reset on {index}");
            Display = index;
            _reset?.Invoke();
        }

        public int Driver(out IntPtr sdlGpuDevice)
        {
            sdlGpuDevice = GpuDevice;

            return Type;
        }

        public bool SupportsInstancing() => InstancingThrows ? throw new EntryPointNotFoundException() : true;
        public bool SupportsPresentMode(IntPtr sdlGpuDevice, PresentModeKind mode) => mode == PresentModeKind.Mailbox ? MailboxSupported : ImmediateSupported;

        public GfxDevice CreateGfx(byte[] effect, bool instancing)
        {
            Calls.Add($"gfx {effect.Length} {instancing}");

            return Recording;
        }

        public void ListenForReset(Action reset)
        {
            Calls.Add(reset == null ? "listen off" : "listen");
            _reset = reset;
        }
    }
}
