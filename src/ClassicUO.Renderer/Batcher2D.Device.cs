// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    // How the batcher's state reaches the graphics interface. A flush sets the pipeline each time (the device skips what it has)
    // and the uniforms and the clip when they changed. After the device forgot its state (the GPU renderer ran, or a reset) the
    // next draw sets all of it; a new batch or the replay of a recording is no reason to.
    public sealed unsafe partial class UltimaBatcher2D
    {
        /// <summary>What the batcher draws with.</summary>
        public GfxDevice Gfx { get; }

        // the program of quads, meshes and direct draws; instances always use HueInstanced
        private GfxProgram _program;
        private GfxUniforms _uniforms;
        private bool _uniformsDirty = true;

        // the scissor test, and its rectangle while it is on
        private bool _clipOn, _clipDirty;
        private Rectangle _clipRect;

        // the next draw sets all of the state: something here changed that a flush does not look at, or the device forgot it
        private bool _stateLost = true;
        private int _forgets;

        private bool StateLost => _stateLost || _forgets != Gfx.Forgets;

        private GfxTexture _hueTable, _lightTable, _landSurface;

        private int _appliedViewportW = -1, _appliedViewportH = -1;
        private Matrix _appliedTransform;
        private bool _appliedWorldIdentity;
        private float _brightlight = float.NaN, _circleRadius = float.NaN;

        /// <summary>The hue and the light table, bound to slots 1 and 2 for every batch. The caller owns them.</summary>
        public void SetHueTables(GfxTexture hues, GfxTexture lights)
        {
            _hueTable = hues;
            _lightTable = lights;
            _stateLost = true;
        }

        public GfxTexture HueTable => _hueTable;
        public GfxTexture LightTable => _lightTable;

        private void RestoreState()
        {
            if (_losses != Gfx.Losses)
            {
                WriteIndices();
            }

            Gfx.Bind(1, Live(_hueTable), GfxSampler.PointClamp);
            Gfx.Bind(2, Live(_lightTable), GfxSampler.PointClamp);

            if (_landSurface != null)
            {
                Gfx.Bind(3, Live(_landSurface), GfxSampler.PointClamp);
            }

            _uniformsDirty = _clipDirty = true;
            _stateLost = false;
            _forgets = Gfx.Forgets;
        }

        // A texture can be disposed between its sprite's call and the draw (an atlas page that was freed): it draws as no texture.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static GfxTexture Live(GfxTexture texture) => texture is { IsDisposed: false } ? texture : null;

        /// <summary>Everything a draw needs but its texture.</summary>
        private void ApplyStates(GfxProgram program)
        {
            if (StateLost)
            {
                RestoreState();
            }

            Gfx.SetPipeline(program, _blendState, _stencil, _stencilRef);
            Rectangle viewport = Viewport;

            if (viewport.Width != _appliedViewportW || viewport.Height != _appliedViewportH || _transformMatrix != _appliedTransform)
            {
                _appliedViewportW = viewport.Width;
                _appliedViewportH = viewport.Height;
                _appliedTransform = _transformMatrix;

                Matrix.CreateOrthographicOffCenter
                (
                    0f,
                    viewport.Width,
                    viewport.Height,
                    0,
                    short.MinValue,
                    short.MaxValue,
                    out Matrix matrix
                );
                Matrix.Multiply(ref _transformMatrix, ref matrix, out _uniforms.MatrixTransform);
                _uniforms.ViewportSize = new Vector2(viewport.Width, viewport.Height);
                _uniformsDirty = true;
            }

            if (!_worldOffsetActive && !_appliedWorldIdentity)
            {
                SetWorld(Matrix.Identity, true);
            }

            SendUniforms();

            if (_clipDirty)
            {
                Gfx.SetScissor(_clipOn ? GfxClip.Rect : GfxClip.None, _clipRect);
                _clipDirty = false;
            }
        }

        private void SetWorld(in Matrix world, bool identity)
        {
            _uniforms.WorldMatrix = world;
            _appliedWorldIdentity = identity;
            _uniformsDirty = true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SendUniforms()
        {
            if (_uniformsDirty)
            {
                Gfx.SetUniforms(in _uniforms);
                _uniformsDirty = false;
            }
        }

        private void SetClip(bool on, in Rectangle rect)
        {
            _clipOn = on;
            _clipRect = rect;
            _clipDirty = true;
        }

        private void SetViewport(in Rectangle viewport)
        {
            if (Gfx.Viewport != viewport)
            {
                Gfx.SetViewport(viewport);
                _clipDirty = true; // a change of viewport drops the clip
            }
        }

        private void SetLandSurface(GfxTexture surface)
        {
            // at once, also null: the surface is a target again after the world's End
            _landSurface = surface;
            Gfx.Bind(3, Live(surface), GfxSampler.PointClamp);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BindTexture(GfxTexture texture)
        {
            UsePage(texture);
            Gfx.Bind(0, Live(texture), _sampler);
        }
    }
}
