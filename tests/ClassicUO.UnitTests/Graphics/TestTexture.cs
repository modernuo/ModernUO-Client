// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>A texture of the recording device for tests that need one to queue, compare or measure, and no device.</summary>
    internal static class TestTexture
    {
        public static GfxTexture New(int width = 64, int height = 64) => new RecordingGfxDevice.Texture(width, height, GfxFormat.Rgba8);
    }
}
