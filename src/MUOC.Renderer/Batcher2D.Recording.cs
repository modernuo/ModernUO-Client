using MUOC.Graphics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MUOC.Renderer
{
    /// <summary>What <see cref="UltimaBatcher2D.StopRecording"/> found.</summary>
    public enum RecordingResult
    {
        /// <summary>Byte-identical to the pass's last submitted recording: the target still holds these pixels.</summary>
        Same,
        /// <summary>Different (or no valid previous recording): clear the target and <see cref="UltimaBatcher2D.SubmitRecording"/>.</summary>
        Changed,
        /// <summary>Something that can't be recorded ran (a custom effect, a mesh or direct draw): what was recorded was cleared
        /// and drawn, the rest of the pass drew directly. The pass is invalid; nothing to submit.</summary>
        Aborted
    }

    /// <summary>
    /// The last submitted recording of one pass (B8, the UI render cache): sprites, textures and the states of each flush.
    /// Owned by the caller, one per target that keeps its pixels between frames.
    /// </summary>
    public sealed class RecordedPass
    {
        internal UltimaBatcher2D.PositionNormalTextureColor4[] Vertices = new UltimaBatcher2D.PositionNormalTextureColor4[UltimaBatcher2D.MAX_SPRITES];
        internal GfxTexture[] Textures = new GfxTexture[UltimaBatcher2D.MAX_SPRITES];
        internal List<RecordedSegment> Segments = new();
        internal int SpriteCount;
        internal bool Valid;

        public bool IsValid => Valid;
        public int SpriteCountSubmitted => SpriteCount;
        public int SegmentCount => Segments.Count;

        /// <summary>The next recording compares as changed (the target was recreated, a texture changed, ...).</summary>
        public void Invalidate() => Valid = false;

        /// <summary>
        /// ui_border_bake: the target pixels the sprites of segments <paramref name="fromSegment"/>.. cover (empty when they
        /// draw nothing). False when the pass is invalid or a segment is transformed or drawn through a viewport not at the
        /// target's origin, whose vertices are not target pixels.
        /// </summary>
        public bool TryGetBounds(int fromSegment, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;

            if (!Valid)
            {
                return false;
            }

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;

            for (int s = fromSegment; s < Segments.Count; s++)
            {
                RecordedSegment seg = Segments[s];

                if (seg.Transform != Matrix.Identity || seg.Viewport.X != 0 || seg.Viewport.Y != 0)
                {
                    return false;
                }

                for (int i = seg.Start, end = seg.Start + seg.Count; i < end; i++)
                {
                    ref UltimaBatcher2D.PositionNormalTextureColor4 v = ref Vertices[i];
                    Grow(v.Position0, ref minX, ref minY, ref maxX, ref maxY);
                    Grow(v.Position1, ref minX, ref minY, ref maxX, ref maxY);
                    Grow(v.Position2, ref minX, ref minY, ref maxX, ref maxY);
                    Grow(v.Position3, ref minX, ref minY, ref maxX, ref maxY);
                }
            }

            if (minX > maxX || minY > maxY)
            {
                return true;
            }

            if (!float.IsFinite(minX) || !float.IsFinite(minY) || !float.IsFinite(maxX) || !float.IsFinite(maxY))
            {
                return false;
            }

            int x0 = (int)MathF.Floor(minX), y0 = (int)MathF.Floor(minY);
            bounds = new Rectangle(x0, y0, (int)MathF.Ceiling(maxX) - x0, (int)MathF.Ceiling(maxY) - y0);

            return true;
        }

        private static void Grow(in Vector3 p, ref float minX, ref float minY, ref float maxX, ref float maxY)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }

        /// <summary>
        /// True when two recordings draw the same: the same segments (ranges and states), the same texture references and
        /// byte-identical vertices. Bytes, not floats: -0 and 0 differ (a needless redraw), NaN equals itself.
        /// </summary>
        public static bool RecordingsEqual<T>(
            List<RecordedSegment> segmentsA,
            List<RecordedSegment> segmentsB,
            ReadOnlySpan<UltimaBatcher2D.PositionNormalTextureColor4> verticesA,
            ReadOnlySpan<UltimaBatcher2D.PositionNormalTextureColor4> verticesB,
            ReadOnlySpan<T> texturesA,
            ReadOnlySpan<T> texturesB
        ) where T : class
        {
            if (segmentsA.Count != segmentsB.Count || verticesA.Length != verticesB.Length || texturesA.Length != texturesB.Length ||
                texturesA.Length != verticesA.Length)
            {
                return false;
            }

            for (int i = 0; i < segmentsA.Count; i++)
            {
                if (!segmentsA[i].SameAs(segmentsB[i]))
                {
                    return false;
                }
            }

            for (int i = 0; i < texturesA.Length; i++)
            {
                if (!ReferenceEquals(texturesA[i], texturesB[i]))
                {
                    return false;
                }
            }

            return MemoryMarshal.AsBytes(verticesA).SequenceEqual(MemoryMarshal.AsBytes(verticesB));
        }
    }

    /// <summary>One flush of a recorded pass: its sprite range and every state its draws depend on.</summary>
    public struct RecordedSegment
    {
        public int Start, Count;
        public GfxBlend Blend;
        public GfxDepth Stencil;
        public int StencilRef;
        public GfxSampler Sampler;
        public bool ScissorEnabled;
        /// <summary>Empty when the scissor test is off.</summary>
        public Rectangle Scissor;
        public Matrix Transform;
        /// <summary>The device viewport at the flush: applied again before the replayed draw.</summary>
        public Rectangle Viewport;
        public float Brightlight, CircleRadius;
        public Vector2 CircleCentre;
        /// <summary>A Begin() ran since the previous flush: the original applied the effect again there.</summary>
        public bool AfterBegin;

        public readonly bool SameAs(in RecordedSegment o) =>
            Start == o.Start && Count == o.Count && Blend == o.Blend && Stencil == o.Stencil && StencilRef == o.StencilRef && Sampler == o.Sampler &&
            ScissorEnabled == o.ScissorEnabled && Scissor == o.Scissor && Transform == o.Transform && Viewport == o.Viewport &&
            Brightlight.Equals(o.Brightlight) && CircleRadius.Equals(o.CircleRadius) && CircleCentre == o.CircleCentre && AfterBegin == o.AfterBegin;
    }

    public sealed unsafe partial class UltimaBatcher2D
    {
        // ---- B8: recorded passes ----
        //
        // While recording, Flush() doesn't draw: it closes a segment (the queued sprites plus the states the draw would use)
        // and keeps the sprites. StopRecording() compares everything with the pass's previous submission. Same: the target
        // (which keeps its contents) already holds exactly these pixels, so nothing is drawn. Changed: the caller clears the
        // target and SubmitRecording() replays the segments in order with their states, the same calls Flush() makes.
        //
        // What a segment can't see, the caller checks: the target's identity and size, the textures bound outside the batcher
        // (hue samplers) and texture contents changed in place (TextureUploads.Epoch).

        private RecordedPass _recordPass;
        private readonly List<RecordedSegment> _recSegments = new();
        private int _recSegmentStart;
        private bool _recBegun, _recAborted;
        private Color _recClearColor;
        private bool _deferWorld, _deferredUnsupported;

        // the viewport of the pass that a deferred recording will be replayed in
        private Rectangle _deferViewport;

        /// <summary>What the draws are projected for: the device's viewport, or in a deferred recording that of the pass to
        /// come.</summary>
        public Rectangle Viewport => _deferWorld ? _deferViewport : Gfx.Viewport;

        /// <summary>Records world overlays before admission. Unsupported direct draws reject the recording without touching a target.</summary>
        /// <param name="viewport">That of the pass in which it will be submitted. No pass need have begun yet;
        /// but a clip in the recording is also cut to the target that is current while it is made.</param>
        public void BeginDeferredWorld(RecordedPass pass, in Rectangle viewport)
        {
            BeginRecording(pass, Color.Black);
            _deferViewport = viewport;
            _deferWorld = true;
            _deferredUnsupported = false;
        }

        public bool IsRecording => _recordPass != null;

        /// <summary>Start recording into <paramref name="pass"/>. The target it will be compared for must already be bound;
        /// <paramref name="clearColor"/> is what the caller clears it to before a submission.</summary>
        public void BeginRecording(RecordedPass pass, Color clearColor)
        {
            if (_recordPass != null)
            {
                throw new InvalidOperationException("already recording");
            }

            // anything queued belongs to an earlier pass
            Flush();

            _recordPass = pass ?? throw new ArgumentNullException(nameof(pass));
            _recSegments.Clear();
            _recSegmentStart = 0;
            _recBegun = _started;
            _recAborted = false;
            _recClearColor = clearColor;
        }

        public RecordingResult StopRecording()
        {
            RecordedPass pass = _recordPass;

            if (pass == null)
            {
                if (_recAborted)
                {
                    _recAborted = false;

                    return RecordingResult.Aborted;
                }

                throw new InvalidOperationException("not recording");
            }

            RecordSegment();
            _recordPass = null;

            if (_deferWorld)
            {
                _deferWorld = false;
                return _deferredUnsupported ? RecordingResult.Aborted : RecordingResult.Changed;
            }

            return Matches(pass) ? RecordingResult.Same : RecordingResult.Changed;
        }

        public bool HasRecordedSprites => _numSprites != 0;

        /// <summary>After <see cref="RecordingResult.Same"/>: drop the recording (the target is left untouched).</summary>
        public void DropRecording(RecordedPass pass)
        {
            _recSegments.Clear();
            _numSprites = 0;
        }

        /// <summary>After <see cref="RecordingResult.Changed"/>, with the target bound and cleared: draw the recording and keep
        /// it as the pass's previous one.</summary>
        public void SubmitRecording(RecordedPass pass)
        {
            Replay(_recSegments, _vertexInfo, _textureInfo, 0);

            (pass.Vertices, _vertexInfo) = (_vertexInfo, pass.Vertices);
            (pass.Textures, _textureInfo) = (_textureInfo, pass.Textures);
            pass.Segments.Clear();
            pass.Segments.AddRange(_recSegments);
            pass.SpriteCount = _numSprites;
            pass.Valid = true;

            _recSegments.Clear();
            _numSprites = 0;
        }

        /// <summary>Draw the pass's previous submission again (from segment <paramref name="fromSegment"/>) into the bound
        /// target: the UI cache check's reference image.</summary>
        public void ReplayPass(RecordedPass pass, int fromSegment = 0)
        {
            if (pass.Valid)
            {
                Replay(pass.Segments, pass.Vertices, pass.Textures, fromSegment);
            }
        }

        private bool Matches(RecordedPass pass)
        {
            int n = _numSprites;

            return pass.Valid && pass.SpriteCount == n && RecordedPass.RecordingsEqual<GfxTexture>(
                _recSegments, pass.Segments,
                _vertexInfo.AsSpan(0, n), pass.Vertices.AsSpan(0, n),
                _textureInfo.AsSpan(0, n), pass.Textures.AsSpan(0, n)
            );
        }

        // Flush() while recording: close the open segment with the states its draw would have used.
        private void RecordSegment()
        {
            int count = _numSprites - _recSegmentStart;

            if (count <= 0)
            {
                return;
            }

            _recSegments.Add(new RecordedSegment
            {
                Start = _recSegmentStart,
                Count = count,
                Blend = _blendState,
                Stencil = _stencil,
                StencilRef = _stencilRef,
                Sampler = _sampler,
                ScissorEnabled = _clipOn,
                Scissor = _clipOn ? _clipRect : default,
                Transform = _transformMatrix,
                Viewport = Viewport,
                Brightlight = _brightlight,
                CircleRadius = _circleRadius,
                CircleCentre = _circleCentre,
                AfterBegin = _recBegun
            });

            _recBegun = false;
            _recSegmentStart = _numSprites;
        }

        private void Replay(List<RecordedSegment> segments, PositionNormalTextureColor4[] vertices, GfxTexture[] textures, int fromSegment)
        {
            if (fromSegment >= segments.Count)
            {
                return;
            }

            ReplayStates before = SaveStates();
            _clipDirty = true; // the pass this is drawn into has dropped it

            for (int i = fromSegment; i < segments.Count; i++)
            {
                RecordedSegment seg = segments[i];
                SetStates(seg);
                DrawRange(vertices, textures, seg.Start, seg.Count);
            }

            RestoreStates(before);
        }

        // the states a replay changes and puts back
        private struct ReplayStates
        {
            public RecordedSegment Segment;
            public Rectangle ClipRect;
        }

        private ReplayStates SaveStates() => new()
        {
            Segment = new RecordedSegment
            {
                Blend = _blendState,
                Stencil = _stencil,
                StencilRef = _stencilRef,
                Sampler = _sampler,
                Transform = _transformMatrix,
                ScissorEnabled = _clipOn,
                Viewport = Viewport,
                Brightlight = _brightlight,
                CircleRadius = _circleRadius,
                CircleCentre = _circleCentre
            },
            ClipRect = _clipRect
        };

        private void RestoreStates(in ReplayStates states)
        {
            SetStates(states.Segment);
            SetClip(states.Segment.ScissorEnabled, states.ClipRect);
        }

        private void SetStates(in RecordedSegment seg)
        {
            _blendState = seg.Blend;
            _stencil = seg.Stencil;
            _stencilRef = seg.StencilRef;
            _sampler = seg.Sampler;
            _transformMatrix = seg.Transform;
            SetViewport(seg.Viewport);

            if (_clipOn != seg.ScissorEnabled || _clipRect != seg.Scissor)
            {
                SetClip(seg.ScissorEnabled, seg.Scissor);
            }

            if (!float.IsNaN(seg.Brightlight))
            {
                SetBrightlight(seg.Brightlight);
            }

            if (!float.IsNaN(seg.CircleRadius))
            {
                SetCircleOfTransparencyRadius(seg.CircleRadius, seg.CircleCentre);
            }
        }

        private void AbortRecordingIfActive()
        {
            if (_recordPass != null)
            {
                AbortRecording();
            }
        }

        // Something that draws immediately runs while recording: clear the target and draw the closed segments now, keep the
        // open (still queued) sprites queued, and continue without recording, as the original order requires.
        private void AbortRecording()
        {
            if (_deferWorld) { _deferredUnsupported = true; return; }
            RecordedPass pass = _recordPass;
            _recordPass = null;
            _recAborted = true;
            pass.Valid = false;

            // all parts, as FNA's Clear(Color)
            Gfx.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, new GfxClear(_recClearColor.ToVector4()));
            Replay(_recSegments, _vertexInfo, _textureInfo, 0);

            int open = _numSprites - _recSegmentStart;

            if (open > 0 && _recSegmentStart > 0)
            {
                Array.Copy(_vertexInfo, _recSegmentStart, _vertexInfo, 0, open);
                Array.Copy(_textureInfo, _recSegmentStart, _textureInfo, 0, open);
            }

            _numSprites = Math.Max(0, open);
            _recSegments.Clear();
            _recSegmentStart = 0;
        }
    }
}
