// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    public sealed unsafe partial class UltimaBatcher2D
    {
        /// <summary>The caller must retain the ordinary item path whenever this is false.</summary>
        public bool CanDrawResidentInstances => InstancePathOn && !_worldOffsetActive;

        // Preparation happens before the world lists request instancing; apply the same guards to that request.
        public bool CanPrepareResidentInstances => !_worldOffsetActive &&
            ChoosePath(true, SupportsInstancing, _geoOn, _recordPass != null, _suppress, Capture != null) == PathKind.Instance;

        /// <summary>Draws a slice of a chunk's persistent instances, after all earlier transient sprites.</summary>
        public void DrawResidentInstances(GfxBuffer buffer, GfxTexture texture, int first, int count, int offsetX, int offsetY)
        {
            EnsureStarted();
            if (count == 0) return;
            CheckResident(buffer, texture, first, count, offsetX, offsetY);

            try
            {
                Flush();
                BeginResident(offsetX, offsetY);
                BindTexture(texture);
#if CUO_DEVTOOLS
                LegacyFlushCheck.BeforeDraw(this, true);
#endif
                Gfx.DrawInstanced(buffer, first, count);
                if (CollectFrameStats) FrameDrawCalls++;
            }
            finally
            {
                EndResident();
            }
        }

        private void CheckResident(GfxBuffer buffer, GfxTexture texture, int first, int count, int offsetX, int offsetY)
        {
            if (!CanDrawResidentInstances) throw new InvalidOperationException("Resident sprites require the ordinary instanced world path.");
            if (buffer == null || buffer.IsDisposed || buffer.Kind != GfxBufferKind.SpriteInstances) throw new ArgumentException("Invalid resident instance buffer.", nameof(buffer));
            if (texture == null || texture.IsDisposed) throw new ArgumentException("Invalid resident texture.", nameof(texture));
            if (first < 0 || count < 0 || first > buffer.Count - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (Math.Abs((long)offsetX) > 1 << 24 || Math.Abs((long)offsetY) > 1 << 24) throw new ArgumentOutOfRangeException(nameof(offsetX));
        }

        private void BeginResident(int offsetX, int offsetY)
        {
            _worldOffsetActive = true;
            SetWorld(Matrix.CreateTranslation(-offsetX, -offsetY, 0), false);
            ApplyInstancedStates();
        }

        private void EndResident()
        {
            _worldOffsetActive = false;
            SetWorld(Matrix.Identity, true);
        }
    }
}
