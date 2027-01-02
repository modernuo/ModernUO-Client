using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;
using Vector4 = Microsoft.Xna.Framework.Vector4;

namespace MUOC.Graphics.Gles
{
    /// <summary>
    /// The interface on OpenGL ES 3.0, with nothing that WebGL2 lacks. The setters only note what is wanted; the next draw
    /// compares it with what the context has (the _gl fields) and sends the difference. The context belongs to this object: whoever
    /// calls it besides must call <see cref="GfxDevice.ForgetState"/> afterwards.
    /// </summary>
    /// <remarks>
    /// <para>OpenGL's rows run upwards. Texture data is given as it is, so the first row of a texture is ours, the top one, and
    /// its v runs down as in Direct3D. A target must come out the same way, so the vertex shader turns it upside down; the back
    /// buffer is drawn as OpenGL has it, and there rectangles and read-backs are mirrored instead.</para>
    /// <para>Three choices are for the driver of NVIDIA, where the others cost 5 us a draw or more, and only show in the time
    /// until the GPU is done: a Discard gives the buffer new storage (not one of several buffers in turn), vertices are written
    /// through ARRAY_BUFFER (not COPY_WRITE_BUFFER), and one vertex array object serves all buffers (not one each).</para>
    /// </remarks>
    internal sealed unsafe class GlesGfxDevice : GfxDevice
    {
        private const int Samplers = 3;            // the slots the programs sample; slot 3 is for a program this backend lacks
        private const int UploadUnit = Samplers;   // a texture unit of its own: an upload disturbs no slot
        private const int Registers = 11, SharedBytes = 152; // see Shaders/HueSprite.hlsl
        private const int InstanceSize = 44, VertexSize = 48;
        private const uint Unknown = uint.MaxValue;
        private const int ConvertedWords = 128 * 1024; // 256 KiB: the piece of a Bgra5551 upload
        private const long LossCheckMilliseconds = 1000, ErrorCheckMilliseconds = 5000; // between two checks at the end of a frame

        private struct Program
        {
            public uint Id;
            public int Uniforms;  // the location
            public int Version;   // that of the uniforms it has; 0: none
            public float Flip;
        }

        private GlApi _gl;
        private int _width, _height; // of the back buffer
        private uint[] _samplerObjects = new uint[2];
        private uint _corners, _cornerIndices, _vertexArray;
        private Program _quad, _instanced;
        private ushort[] _converted; // made at the first Bgra5551 upload, of which a client has one: the world map
        private bool _disposed;
        private bool _lost; // the context is gone: from here on no function of _gl is called

        // ---- wanted ----
        private GlesTarget _target;
        private bool _discardColour, _discardDepth; // of the pass that began and has not drawn or cleared yet
        private Rectangle _viewport, _scissor;
        private bool _clip;
        private GfxProgram _program;
        private GfxBlend _blend;
        private GfxDepth _depth;
        private int _stencilRef;
        private GfxUniforms _uniforms;
        private int _version = 1; // of the uniforms
        private readonly uint[] _textures = new uint[Samplers];
        private readonly GfxSampler[] _samplers = new GfxSampler[Samplers];
        private bool _dirty = true; // something above may differ from what is below

        // ---- what the context has; Unknown, -1 or null: not known ----
        private uint _glDrawFramebuffer, _glReadFramebuffer;
        private Rectangle _glViewport, _glScissor; // in OpenGL's coordinates
        private int _glClip, _glBlending, _glColourMask, _glDepthTest, _glDepthMask, _glStencilTest;
        private long _glStencilMask;
        private uint _glFrontFace, _glEquation, _glUnit, _glProgram, _glArrayBuffer, _glElementBuffer;
        private int _glBlend, _glStencil; // the blend whose factors are set; the depth and reference whose stencil function is set
        private int _glAlignment;
        private Vector4 _glClearColour;
        private float _glClearDepth;
        private long _glClearStencil;
        private readonly uint[] _glTextures = new uint[Samplers + 1], _glSamplers = new uint[Samplers];
        private int _glLayout;           // whether the attributes are laid out for instances
        private GlesBuffer _glVertices;  // the buffer they point into (not its name, which a new one can get), from this instance on
        private int _glFirstInstance;

        /// <param name="width">Of the back buffer.</param>
        /// <param name="log">See <see cref="LogError"/>.</param>
        /// <exception cref="InvalidOperationException">The driver refuses a shader, has no memory, or the context is lost
        /// already. Nothing is left behind.</exception>
        internal GlesGfxDevice(GlApi gl, GlesShaders shaders, int width, int height, Action<string> log = null) : base(true)
        {
            _gl = gl;
            _width = width;
            _height = height;
            LogError = log;
            TakeErrors("before the device was made"); // not ours, so no refusal
            _errors.Clear(); // the first of ours is told too
            RefuseIfLost();
            _viewport = new Rectangle(0, 0, width, height);
            _maxTextureSize = Math.Min(GetInteger(Gl.MAX_TEXTURE_SIZE), GetInteger(Gl.MAX_RENDERBUFFER_SIZE));

            try
            {
                uint id;
                gl.GenVertexArrays(1, &id);
                _vertexArray = id;
                ForgetStateCore();

                for (uint i = 0; i < 4; i++)
                {
                    gl.EnableVertexAttribArray(i); // both layouts use these; the fifth is for instances
                }

                MakeSamplers();
                MakeCorners();

                bool noMemory = TakeErrors("when the device was made");
                RefuseIfLost();

                if (noMemory)
                {
                    throw new InvalidOperationException("OpenGL ES: out of memory for the device's buffers");
                }

                uint pixel = 0;

                try
                {
                    pixel = Compile(Gl.FRAGMENT_SHADER, "HuePixel", shaders.HuePixel);
                    Link(ref _quad, "QuadVertex", shaders.QuadVertex, pixel);
                    Link(ref _instanced, "InstanceVertex", shaders.InstanceVertex, pixel);
                }
                finally
                {
                    gl.DeleteShader(pixel); // 0 is ignored; the programs keep it
                }

                TakeErrors("when the device's shaders were made");
                RefuseIfLost();
            }
            catch
            {
                CheckLost();
                Dispose();

                throw;
            }
        }

        private void RefuseIfLost()
        {
            CheckLost();

            if (_lost)
            {
                throw new InvalidOperationException($"the OpenGL ES context was lost at the start: {_lostReason}");
            }
        }

        internal GlesTarget Target => _target;

        /// <summary>The window has another size. Outside a pass on the back buffer; the next one sets viewport and clip.</summary>
        internal void ResizeBackBuffer(int width, int height)
        {
            (_width, _height) = (width, height);

            if (_target == null)
            {
                _viewport = BackBufferBounds;
                _dirty = true; // OpenGL counts viewport and clip from the lower edge
            }
        }

        // ---- a lost context ----

        public override bool IsLost => _lost;
        public override string LostReason => _lostReason;
        private string _lostReason;

        public override void NoteLoss(string reason)
        {
            if (!_disposed)
            {
                Lose(reason);
            }
        }

        internal void Lose(string reason)
        {
            _lostReason ??= reason;
            _lost = true;
        }

        /// <summary>Asks the context whether it is lost: one call, if it was made to tell. For where a result shows that something
        /// is wrong; not for every frame, see <see cref="CheckErrorsWhenDue"/>.</summary>
        internal void CheckLost()
        {
            if (_lost || _disposed || _gl.GetGraphicsResetStatus == null)
            {
                return;
            }

            uint status = _gl.GetGraphicsResetStatus();

            if (status != 0)
            {
                Lose(status switch
                {
                    0x8253 => "GL_GUILTY_CONTEXT_RESET: the driver blames what this client drew",
                    0x8254 => "GL_INNOCENT_CONTEXT_RESET: another program's drawing or the system was the cause",
                    0x8255 => "GL_UNKNOWN_CONTEXT_RESET",
                    _ => $"reset status 0x{status:X4}"
                });
            }
        }

        /// <summary>Asks for both signs of a loss: a context that was not made to tell has only the error.</summary>
        internal void CheckNow()
        {
            CheckLost();
            CheckErrors();
        }

        private long _nextLossCheck;

        /// <summary><see cref="CheckLost"/>, once a second: to be called by the host after each present, and in updates without one.</summary>
        internal void CheckLostWhenDue()
        {
            long now = Milliseconds();

            if (now >= _nextLossCheck)
            {
                _nextLossCheck = now + LossCheckMilliseconds;
                CheckLost();
            }
        }

#if MUOC_DEVTOOLS
        public override bool SimulateLoss()
        {
            Lose("simulated");

            return true;
        }
#endif

        private int _maxTextureSize;
        public override int MaxTextureSize => _maxTextureSize;
        protected override bool SupportsCore(GfxFormat format, bool target) => GlesStates.Supports(format, target);

        public override Rectangle TargetBounds => _target == null ? BackBufferBounds : new Rectangle(0, 0, _target.Width, _target.Height);
        public override Rectangle Viewport => _viewport;
        protected override Rectangle BackBufferBounds => new Rectangle(0, 0, _width, _height);
        protected override GfxFormat BackBufferFormat => GfxFormat.Rgba8;
        protected override bool IsCurrent(GfxTarget target) => _target == target;

        // ---- a new context after a loss ----

        private readonly HashSet<GfxTexture> _live = new();
        private readonly HashSet<GfxBuffer> _liveBuffers = new();

        public override IReadOnlyCollection<GfxTexture> LiveTextures => _live;
        public override IReadOnlyCollection<GfxBuffer> LiveBuffers => _liveBuffers;

        private T Live<T>(T texture) where T : GfxTexture
        {
            _live.Add(texture);

            return texture;
        }

        private GlesBuffer Live(GlesBuffer buffer)
        {
            _liveBuffers.Add(buffer);

            return buffer;
        }

        // for each live object of the lost device, in the order of its lists, the one whose names it is to take
        private GfxTexture[] _nextTextures;
        private GlesBuffer[] _nextBuffers;

        /// <summary>Before <paramref name="lost"/> takes the context of this object (<see cref="Take"/>): makes all that is alive
        /// there. Nothing changes there.</summary>
        /// <exception cref="InvalidOperationException">There is no memory, a texture is too large, or this context is lost.</exception>
        internal void MakeAllOf(GlesGfxDevice lost)
        {
            _nextTextures = new GfxTexture[lost._live.Count];
            _nextBuffers = new GlesBuffer[lost._liveBuffers.Count];
            int i = 0;

            foreach (GfxTexture texture in lost._live)
            {
                (int width, int height) = (texture.Width, texture.Height);

                if (Math.Max(width, height) > MaxTextureSize)
                {
                    throw new InvalidOperationException($"It has no textures of {width}x{height}, which are in use");
                }

                _nextTextures[i++] = texture is not GlesTarget target ? CreateTextureCore(width, height, texture.Format)
                    : CreateTargetCore(width, height, target.Format, target.DepthBuffer, target.Preserves) ?? throw new InvalidOperationException(TargetError);
            }

            i = 0;

            foreach (GfxBuffer buffer in lost._liveBuffers)
            {
                _nextBuffers[i++] = (GlesBuffer)CreateBufferCore(buffer.Kind, buffer.SizeInBytes, buffer.Dynamic);
            }

            RefuseIfLost();
        }

        /// <summary>From here on this object, which is lost, has the context of <paramref name="next"/>, which is current, with all that was
        /// made there. It cannot fail. <paramref name="next"/> is not used any more, nor disposed.</summary>
        internal void Take(GlesGfxDevice next)
        {
            (_gl, _samplerObjects, _corners, _cornerIndices, _vertexArray) = (next._gl, next._samplerObjects, next._corners, next._cornerIndices, next._vertexArray);
            (_quad, _instanced, _maxTextureSize) = (next._quad, next._instanced, next._maxTextureSize);
            (_width, _height) = (next._width, next._height);
            int i = 0;

            foreach (GfxTexture texture in _live)
            {
                GfxTexture made = next._nextTextures[i++];

                if (texture is GlesTarget target)
                {
                    var from = (GlesTarget)made;
                    (target.Id, target.Framebuffer, target.Renderbuffer) = (from.Id, from.Framebuffer, from.Renderbuffer);
                }
                else
                {
                    ((GlesTexture)texture).Id = ((GlesTexture)made).Id;
                }

                Empty(texture);
            }

            i = 0;

            foreach (GfxBuffer buffer in _liveBuffers)
            {
                ((GlesBuffer)buffer).Id = next._nextBuffers[i++].Id;
                Empty(buffer);
            }

            // the rest of an unfinished frame goes here
            _target = null;
            _viewport = BackBufferBounds;
            _clip = _discardColour = _discardDepth = false;
            _errors.Clear();
            _nextErrorCheck = _nextLossCheck = 0;
            _lost = false;
            _lostReason = null;
            ForgetState();
            Losses++;
            Resets++;
        }

        // ---- made once ----

        private int GetInteger(uint name)
        {
            int value = 0;
            _gl.GetIntegerv(name, &value);

            return value;
        }

        private void MakeSamplers()
        {
            fixed (uint* ids = _samplerObjects)
            {
                _gl.GenSamplers(_samplerObjects.Length, ids);
            }

            for (int i = 0; i < _samplerObjects.Length; i++)
            {
                int filter = (int)GlesStates.Filter((GfxSampler)i);
                _gl.SamplerParameteri(_samplerObjects[i], Gl.TEXTURE_MIN_FILTER, filter);
                _gl.SamplerParameteri(_samplerObjects[i], Gl.TEXTURE_MAG_FILTER, filter);
                _gl.SamplerParameteri(_samplerObjects[i], Gl.TEXTURE_WRAP_S, (int)Gl.CLAMP_TO_EDGE);
                _gl.SamplerParameteri(_samplerObjects[i], Gl.TEXTURE_WRAP_T, (int)Gl.CLAMP_TO_EDGE);
            }
        }

        // the quad every sprite instance is drawn as
        private void MakeCorners()
        {
            float* corners = stackalloc float[] { 0, 0, 1, 0, 0, 1, 1, 1 };
            ushort* indices = stackalloc ushort[] { 0, 1, 2, 1, 3, 2 };
            uint id;
            _gl.GenBuffers(1, &id);
            _corners = id;
            BindBuffer(Gl.ARRAY_BUFFER, id);
            _gl.BufferData(Gl.ARRAY_BUFFER, 8 * sizeof(float), corners, Gl.STATIC_DRAW);
            _gl.GenBuffers(1, &id);
            _cornerIndices = id;
            BindBuffer(Gl.ELEMENT_ARRAY_BUFFER, id);
            _gl.BufferData(Gl.ELEMENT_ARRAY_BUFFER, 6 * sizeof(ushort), indices, Gl.STATIC_DRAW);
        }

        private uint Compile(uint kind, string name, string text)
        {
            uint shader = _gl.CreateShader(kind);
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            int length = bytes.Length, compiled = 0;

            fixed (byte* p = bytes)
            {
                byte* source = p;
                _gl.ShaderSource(shader, 1, &source, &length);
            }

            _gl.CompileShader(shader);
            _gl.GetShaderiv(shader, Gl.COMPILE_STATUS, &compiled);

            if (compiled == 0)
            {
                byte* log = stackalloc byte[2048];
                int written = 0;
                _gl.GetShaderInfoLog(shader, 2048, &written, log);
                _gl.DeleteShader(shader);

                throw new InvalidOperationException($"The OpenGL ES driver refuses the shader {name}: {Encoding.UTF8.GetString(log, written)}");
            }

            return shader;
        }

        private void Link(ref Program program, string name, string vertexText, uint pixel)
        {
            uint vertex = Compile(Gl.VERTEX_SHADER, name, vertexText);
            uint id = program.Id = _gl.CreateProgram();
            _gl.AttachShader(id, vertex);
            _gl.AttachShader(id, pixel);
            _gl.LinkProgram(id);
            _gl.DeleteShader(vertex);
            int linked = 0;
            _gl.GetProgramiv(id, Gl.LINK_STATUS, &linked);

            if (linked == 0)
            {
                byte* log = stackalloc byte[2048];
                int written = 0;
                _gl.GetProgramInfoLog(id, 2048, &written, log);

                throw new InvalidOperationException($"The OpenGL ES driver cannot link {name}: {Encoding.UTF8.GetString(log, written)}");
            }

            _gl.UseProgram(id);
            _glProgram = id;
            _gl.Uniform1i(Location(id, "Art"u8), 0);
            _gl.Uniform1i(Location(id, "Hues"u8), 1);
            _gl.Uniform1i(Location(id, "Lights"u8), 2);
            program.Uniforms = Location(id, "type_Uniforms"u8);
        }

        // a u8 literal ends with a zero
        private int Location(uint program, ReadOnlySpan<byte> name)
        {
            fixed (byte* p = name)
            {
                int location = _gl.GetUniformLocation(program, p);

                // OpenGL ignores values for -1, so the picture would only be wrong
                return location >= 0 ? location : throw new InvalidOperationException($"The OpenGL ES program has no uniform {Encoding.ASCII.GetString(name)}");
            }
        }

        // ---- resources ----

        private void UseUnit(uint unit)
        {
            if (_glUnit != unit)
            {
                _gl.ActiveTexture(Gl.TEXTURE0 + unit);
                _glUnit = unit;
            }
        }

        private void BindTexture(uint unit, uint id)
        {
            if (_glTextures[unit] != id)
            {
                UseUnit(unit);
                _gl.BindTexture(Gl.TEXTURE_2D, id);
                _glTextures[unit] = id;
            }
        }

        // for the calls that change the texture and not only its binding
        private void BindForUpload(uint id)
        {
            BindTexture(UploadUnit, id);
            UseUnit(UploadUnit);
        }

        private void BindBuffer(uint target, uint id)
        {
            ref uint bound = ref target == Gl.ARRAY_BUFFER ? ref _glArrayBuffer : ref _glElementBuffer;

            if (bound != id)
            {
                _gl.BindBuffer(target, id);
                bound = id;
            }
        }

        private void BindDrawFramebuffer(uint id)
        {
            if (_glDrawFramebuffer != id)
            {
                _gl.BindFramebuffer(Gl.DRAW_FRAMEBUFFER, id);
                _glDrawFramebuffer = id;
            }
        }

        private static uint Id(GfxTexture texture) => texture is GlesTexture t ? t.Id : texture == null ? 0 : ((GlesTarget)texture).Id;

        private uint NewTexture(int width, int height, uint format)
        {
            uint id;
            _gl.GenTextures(1, &id);
            BindForUpload(id);
            _gl.TexStorage2D(Gl.TEXTURE_2D, 1, format, width, height);

            return id;
        }

        // a driver that lost the context can say that it has no memory
        private bool LostInstead()
        {
            CheckLost();

            return _lost;
        }

        /// <exception cref="InvalidOperationException">The driver has no memory for it, as FNA says it.</exception>
        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            TakeErrors("before a texture was made", width, height); // what is left from before is not its failure

            if (_lost)
            {
                return Live(new GlesTexture(this, 0, width, height, format));
            }

            var texture = new GlesTexture(this, NewTexture(width, height, GlesStates.Format(format).Internal), width, height, format);

            if (TakeErrors("when a texture was made", width, height) && !LostInstead())
            {
                texture.Dispose();

                throw new InvalidOperationException($"OpenGL ES: out of memory for a texture of {width}x{height} {format}");
            }

            return Live(texture);
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data)
        {
            if (_lost)
            {
                return;
            }

            GlesStates.FormatValues format = GlesStates.Format(texture.Format);
            BindForUpload(Id(texture));

            if (_glAlignment != format.Alignment)
            {
                _gl.PixelStorei(Gl.UNPACK_ALIGNMENT, format.Alignment);
                _glAlignment = format.Alignment;
            }

            if (texture.Format == GfxFormat.Bgra5551)
            {
                UploadBgra5551(rect, MemoryMarshal.Cast<byte, ushort>(data), format);

                return;
            }

            fixed (byte* p = data)
            {
                _gl.TexSubImage2D(Gl.TEXTURE_2D, 0, rect.X, rect.Y, rect.Width, rect.Height, format.Format, format.Type, p);
            }
        }

        // whole rows at a time, so that a facet of the world map (59 MB) is not copied whole
        private void UploadBgra5551(in Rectangle rect, ReadOnlySpan<ushort> words, in GlesStates.FormatValues format)
        {
            _converted ??= GC.AllocateUninitializedArray<ushort>(ConvertedWords);
            int rows = ConvertedWords / rect.Width; // a row has at most MaxTextureSize words, which is less

            fixed (ushort* p = _converted)
            {
                for (int y = 0; y < rect.Height; y += rows)
                {
                    int height = Math.Min(rows, rect.Height - y);
                    ToRgb5A1(words.Slice(y * rect.Width, height * rect.Width), _converted);
                    _gl.TexSubImage2D(Gl.TEXTURE_2D, 0, rect.X, rect.Y + y, rect.Width, height, format.Format, format.Type, p);
                }
            }
        }

        // from A1R5G5B5 to R5G5B5A1: alpha goes from the top bit to the lowest
        private static void ToRgb5A1(ReadOnlySpan<ushort> from, Span<ushort> to)
        {
            int i = 0;

            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= from.Length - Vector<ushort>.Count; i += Vector<ushort>.Count)
                {
                    var v = new Vector<ushort>(from.Slice(i));
                    (Vector.ShiftLeft(v, 1) | Vector.ShiftRightLogical(v, 15)).CopyTo(to.Slice(i));
                }
            }

            for (; i < from.Length; i++)
            {
                to[i] = (ushort)(from[i] << 1 | from[i] >> 15);
            }
        }

        // the format is Rgba8 or that of the back buffer, which is the same
        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            TakeErrors("before a target was made", width, height);

            if (_lost)
            {
                return Live(new GlesTarget(this, 0, 0, 0, width, height, depth, preserve)); // null would say that memory ran out
            }

            uint texture = NewTexture(width, height, Gl.RGBA8), framebuffer, renderbuffer = 0;
            _gl.GenFramebuffers(1, &framebuffer);
            BindDrawFramebuffer(framebuffer);
            _dirty = true; // the next draw binds the current target again
            _gl.FramebufferTexture2D(Gl.DRAW_FRAMEBUFFER, Gl.COLOR_ATTACHMENT0, Gl.TEXTURE_2D, texture, 0);

            if (depth != GfxDepthBuffer.None)
            {
                bool stencil = depth == GfxDepthBuffer.DepthStencil;
                _gl.GenRenderbuffers(1, &renderbuffer);
                _gl.BindRenderbuffer(Gl.RENDERBUFFER, renderbuffer);
                _gl.RenderbufferStorage(Gl.RENDERBUFFER, stencil ? Gl.DEPTH24_STENCIL8 : Gl.DEPTH_COMPONENT24, width, height);

                // each by itself, as FNA3D: there were drivers that did nothing for both in one call, and without them the
                // framebuffer counts as complete
                _gl.FramebufferRenderbuffer(Gl.DRAW_FRAMEBUFFER, Gl.DEPTH_ATTACHMENT, Gl.RENDERBUFFER, renderbuffer);

                if (stencil)
                {
                    _gl.FramebufferRenderbuffer(Gl.DRAW_FRAMEBUFFER, Gl.STENCIL_ATTACHMENT, Gl.RENDERBUFFER, renderbuffer);
                }
            }

            var target = new GlesTarget(this, texture, framebuffer, renderbuffer, width, height, depth, preserve);

            bool noMemory = TakeErrors("when a target was made", width, height);

            if (_lost)
            {
                return Live(target);
            }

            // a part without storage is not complete either
            uint status = _gl.CheckFramebufferStatus(Gl.DRAW_FRAMEBUFFER);

            if (noMemory || status != Gl.FRAMEBUFFER_COMPLETE)
            {
                CheckLost(); // a lost context gives 0

                if (_lost)
                {
                    return Live(target);
                }

                target.Dispose();
                TargetError = noMemory ? $"out of memory for a target of {width}x{height} {format} with {depth}"
                    : $"the framebuffer of {width}x{height} {format} with {depth} is not complete (0x{status:X4})";

                return null;
            }

            return Live(target);
        }

        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            TakeErrors("before a buffer was made", bytes);

            if (_lost)
            {
                return Live(new GlesBuffer(this, 0, kind, bytes, dynamic));
            }

            uint id, target = BindingOf(kind);
            _gl.GenBuffers(1, &id);
            BindBuffer(target, id);
            _gl.BufferData(target, bytes, null, dynamic ? Gl.STREAM_DRAW : Gl.STATIC_DRAW);
            var buffer = new GlesBuffer(this, id, kind, bytes, dynamic);

            if (TakeErrors("when a buffer was made", bytes) && !LostInstead())
            {
                buffer.Dispose();

                throw new InvalidOperationException($"OpenGL ES: out of memory for a buffer of {bytes} bytes");
            }

            return Live(buffer);
        }

        // WebGL2 never lets a buffer of indices be bound to anything else, nor another one to the binding of the indices
        private static uint BindingOf(GfxBufferKind kind) => kind == GfxBufferKind.Indices16 ? Gl.ELEMENT_ARRAY_BUFFER : Gl.ARRAY_BUFFER;

        protected override bool WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            if (_lost)
            {
                return true;
            }

            uint target = BindingOf(buffer.Kind);
            BindBuffer(target, ((GlesBuffer)buffer).Id);

            if (mode == GfxWrite.Discard && buffer.Dynamic)
            {
                _gl.BufferData(target, buffer.SizeInBytes, null, Gl.STREAM_DRAW);
            }

            fixed (byte* p = data)
            {
                _gl.BufferSubData(target, offset, data.Length, p);
            }

            return true;
        }

        // OpenGL unbinds what is deleted, and gives its name to the next object. Once the device is disposed or its context is
        // lost, they are all gone with it.

        internal void DeleteTexture(GfxTexture owner, uint id)
        {
            _live.Remove(owner);

            if (_disposed || _lost)
            {
                return;
            }

            for (int i = 0; i < _glTextures.Length; i++)
            {
                if (_glTextures[i] == id)
                {
                    _glTextures[i] = 0;
                }
            }

            for (int i = 0; i < Samplers; i++)
            {
                if (_textures[i] == id)
                {
                    _textures[i] = 0;
                    _dirty = true;
                }
            }

            _gl.DeleteTextures(1, &id);
        }

        internal void DeleteTarget(GlesTarget target)
        {
            _live.Remove(target);

            if (_disposed || _lost)
            {
                return;
            }

            uint framebuffer = target.Framebuffer, renderbuffer = target.Renderbuffer;

            // the target of the last pass can still be bound: the next one binds its own late
            if (_glDrawFramebuffer == framebuffer)
            {
                _glDrawFramebuffer = 0;
                _dirty = true;
            }

            if (_glReadFramebuffer == framebuffer)
            {
                _glReadFramebuffer = 0;
            }

            _gl.DeleteFramebuffers(1, &framebuffer);
            DeleteTexture(target, target.Id);

            if (renderbuffer != 0)
            {
                _gl.DeleteRenderbuffers(1, &renderbuffer);
            }
        }

        internal void DeleteBuffer(GlesBuffer buffer)
        {
            _liveBuffers.Remove(buffer);

            if (_disposed || _lost)
            {
                return;
            }

            uint id = buffer.Id;

            if (_glArrayBuffer == id)
            {
                _glArrayBuffer = 0;
            }

            if (_glElementBuffer == id)
            {
                _glElementBuffer = 0;
            }

            _gl.DeleteBuffers(1, &id);
        }

        // ---- passes ----

        protected override void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current)
        {
            _target = (GlesTarget)target;
            _viewport = TargetBounds;
            _clip = false;
            _discardColour = colour == GfxLoad.Discard;
            _discardDepth = depthStencil == GfxLoad.Discard;
            _dirty = true;

            GfxClearParts parts = (colour == GfxLoad.Clear ? GfxClearParts.Colour : 0) |
                (depthStencil == GfxLoad.Clear ? GfxClearParts.Depth | GfxClearParts.Stencil : 0);

            if (parts != 0)
            {
                ClearCore(parts, clear);
            }
        }

        // The first clear or draw of a pass: a pass that discards and in which nothing happens makes no call.
        private void StartPass()
        {
            BindDrawFramebuffer(_target?.Framebuffer ?? 0);

            if (_discardColour | _discardDepth)
            {
                // it saves a tiled GPU from loading what nobody wants
                uint* parts = stackalloc uint[3];
                int count = 0;

                if (_discardColour)
                {
                    parts[count++] = _target == null ? Gl.COLOR : Gl.COLOR_ATTACHMENT0;
                }

                if (_discardDepth)
                {
                    if (_target == null)
                    {
                        parts[count++] = Gl.DEPTH;
                        parts[count++] = Gl.STENCIL;
                    }
                    else if (_target.DepthBuffer != GfxDepthBuffer.None)
                    {
                        parts[count++] = _target.DepthBuffer == GfxDepthBuffer.DepthStencil ? Gl.DEPTH_STENCIL_ATTACHMENT : Gl.DEPTH_ATTACHMENT;
                    }
                }

                _discardColour = _discardDepth = false;

                if (count != 0)
                {
                    _gl.InvalidateFramebuffer(Gl.DRAW_FRAMEBUFFER, count, parts);
                }
            }
        }

        // The scissor and the write masks limit a clear in OpenGL; the next draw sets again what it wants of them.
        protected override void ClearCore(GfxClearParts parts, in GfxClear clear)
        {
            if (_lost)
            {
                return;
            }

            GfxDepthBuffer has = _target?.DepthBuffer ?? GfxDepthBuffer.DepthStencil;
            uint bits = 0;

            if ((parts & GfxClearParts.Colour) != 0)
            {
                bits |= Gl.COLOR_BUFFER_BIT;
                SetColourMask(true);

                if (_glClearColour != clear.Colour)
                {
                    _gl.ClearColor(clear.Colour.X, clear.Colour.Y, clear.Colour.Z, clear.Colour.W);
                    _glClearColour = clear.Colour;
                }
            }

            if ((parts & GfxClearParts.Depth) != 0 && has != GfxDepthBuffer.None)
            {
                bits |= Gl.DEPTH_BUFFER_BIT;
                SetDepthMask(true);

                if (_glClearDepth != clear.Depth)
                {
                    _gl.ClearDepthf(clear.Depth);
                    _glClearDepth = clear.Depth;
                }
            }

            if ((parts & GfxClearParts.Stencil) != 0 && has == GfxDepthBuffer.DepthStencil)
            {
                bits |= Gl.STENCIL_BUFFER_BIT;
                SetStencilMask(uint.MaxValue);

                if (_glClearStencil != clear.Stencil)
                {
                    _gl.ClearStencil(clear.Stencil);
                    _glClearStencil = clear.Stencil;
                }
            }

            if (bits != 0)
            {
                StartPass();
                Toggle(Gl.SCISSOR_TEST, ref _glClip, false);
                _gl.Clear(bits);
                _dirty = true;
            }
        }

        protected override void SetViewportCore(in Rectangle rect)
        {
            _viewport = rect;
            _dirty = true;
        }

        protected override void SetScissorCore(GfxClip clip, in Rectangle rect)
        {
            _clip = clip == GfxClip.Rect;
            _dirty = true;

            if (_clip)
            {
                // cut to the target, so that mirroring cannot overflow
                Rectangle bounds = TargetBounds;
                int x = Math.Min(rect.X, bounds.Width), y = Math.Min(rect.Y, bounds.Height);
                _scissor = new Rectangle(x, y, Math.Min(rect.Width, bounds.Width - x), Math.Min(rect.Height, bounds.Height - y));
            }
        }

        // ---- draw state ----

        /// <exception cref="NotSupportedException">The program is not one of the two this backend has: the others are behind
        /// switches that need another backend.</exception>
        protected override void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known)
        {
            if (program is not (GfxProgram.Hue or GfxProgram.HueInstanced))
            {
                throw new NotSupportedException($"The OpenGL ES backend has no program {program}");
            }

            if (_program != program || _blend != blend || _depth != depth || _stencilRef != stencilRef)
            {
                _program = program;
                _blend = blend;
                _depth = depth;
                _stencilRef = stencilRef;
                _dirty = true;
            }
        }

        protected override void SetUniformsCore(in GfxUniforms uniforms, bool known)
        {
            // by bytes: a NaN equals itself. What is behind them no program here reads.
            if (Shared(uniforms).SequenceEqual(Shared(_uniforms)))
            {
                return;
            }

            _uniforms = uniforms;
            _version++;
            _dirty = true;
        }

        private static ReadOnlySpan<byte> Shared(in GfxUniforms uniforms) =>
            MemoryMarshal.AsBytes(new ReadOnlySpan<GfxUniforms>(in uniforms)).Slice(0, SharedBytes);

        protected override void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known)
        {
            if (slot >= Samplers || sameTexture && _samplers[slot] == sampler)
            {
                return;
            }

            _textures[slot] = Id(texture);
            _samplers[slot] = sampler;
            _dirty = true;
        }

        // ---- draws ----

        private void Toggle(uint capability, ref int has, bool on)
        {
            int wanted = on ? 1 : 0;

            if (has != wanted)
            {
                if (on)
                {
                    _gl.Enable(capability);
                }
                else
                {
                    _gl.Disable(capability);
                }

                has = wanted;
            }
        }

        private void SetColourMask(bool on)
        {
            int wanted = on ? 1 : 0;

            if (_glColourMask != wanted)
            {
                byte mask = (byte)wanted;
                _gl.ColorMask(mask, mask, mask, mask);
                _glColourMask = wanted;
            }
        }

        private void SetDepthMask(bool on)
        {
            int wanted = on ? 1 : 0;

            if (_glDepthMask != wanted)
            {
                _gl.DepthMask((byte)wanted);
                _glDepthMask = wanted;
            }
        }

        private void SetStencilMask(uint mask)
        {
            if (_glStencilMask != mask)
            {
                _gl.StencilMask(mask);
                _glStencilMask = mask;
            }
        }

        private void Apply()
        {
            StartPass();
            bool upsideDown = _target != null; // and then nothing needs to be mirrored
            Rectangle viewport = _viewport;

            if (!upsideDown)
            {
                viewport.Y = _height - viewport.Y - viewport.Height;
            }

            if (_glViewport != viewport)
            {
                _gl.Viewport(viewport.X, viewport.Y, viewport.Width, viewport.Height);
                _glViewport = viewport;
            }

            Toggle(Gl.SCISSOR_TEST, ref _glClip, _clip);

            if (_clip)
            {
                Rectangle scissor = _scissor;

                if (!upsideDown)
                {
                    scissor.Y = _height - scissor.Y - scissor.Height;
                }

                if (_glScissor != scissor)
                {
                    _gl.Scissor(scissor.X, scissor.Y, scissor.Width, scissor.Height);
                    _glScissor = scissor;
                }
            }

            ApplyBlend();
            ApplyDepth();

            for (uint i = 0; i < Samplers; i++)
            {
                BindTexture(i, _textures[i]);
                uint sampler = _samplerObjects[(int)_samplers[i]];

                if (_glSamplers[i] != sampler)
                {
                    _gl.BindSampler(i, sampler);
                    _glSamplers[i] = sampler;
                }
            }

            ApplyProgram(upsideDown);

            // clockwise on the screen is drawn; what is drawn upside down turns round
            uint front = upsideDown ? Gl.CCW : Gl.CW;

            if (_glFrontFace != front)
            {
                _gl.FrontFace(front);
                _glFrontFace = front;
            }

            _dirty = false;
        }

        private void ApplyBlend()
        {
            ref readonly GlesStates.BlendValues blend = ref GlesStates.Blend(_blend);
            SetColourMask(blend.Writes);
            Toggle(Gl.BLEND, ref _glBlending, blend.Enabled);

            if (!blend.Enabled || _glBlend == (int)_blend)
            {
                return;
            }

            _gl.BlendFuncSeparate(blend.Source, blend.Destination, blend.AlphaSource, blend.AlphaDestination);
            _glBlend = (int)_blend;

            if (_glEquation != blend.Equation)
            {
                _gl.BlendEquationSeparate(blend.Equation, Gl.FUNC_ADD);
                _glEquation = blend.Equation;
            }
        }

        private void ApplyDepth()
        {
            ref readonly GlesStates.DepthValues depth = ref GlesStates.Depth(_depth);
            Toggle(Gl.DEPTH_TEST, ref _glDepthTest, depth.Test);

            if (depth.Test)
            {
                SetDepthMask(depth.Write); // without the test nothing is written
            }

            Toggle(Gl.STENCIL_TEST, ref _glStencilTest, depth.Stencil);

            if (depth.Stencil)
            {
                SetStencilMask(depth.StencilMask);
                int stencil = (int)_depth << 8 | _stencilRef;

                if (_glStencil != stencil)
                {
                    _gl.StencilFunc(depth.Function, _stencilRef, uint.MaxValue);
                    _gl.StencilOp(Gl.KEEP, Gl.KEEP, depth.Pass);
                    _glStencil = stencil;
                }
            }
        }

        private void ApplyProgram(bool upsideDown)
        {
            ref Program program = ref _program == GfxProgram.HueInstanced ? ref _instanced : ref _quad;

            if (_glProgram != program.Id)
            {
                _gl.UseProgram(program.Id);
                _glProgram = program.Id;
                GfxCounters.Programs++;
            }

            float flip = upsideDown ? -1f : 1f;

            if (program.Version != _version || program.Flip != flip)
            {
                float* registers = stackalloc float[Registers * 4];
                Shared(_uniforms).CopyTo(new Span<byte>(registers, SharedBytes));
                float radius = _uniforms.CircleOfTransparencyRadius;
                registers[SharedBytes / 4] = flip;
                registers[SharedBytes / 4 + 1] = 0; // a float2 starts no register at its last word
                registers[SharedBytes / 4 + 2] = 0.5f / _uniforms.ViewportSize.X;
                registers[SharedBytes / 4 + 3] = 0.5f / _uniforms.ViewportSize.Y;
                registers[SharedBytes / 4 + 4] = radius != 0 ? 1f / Math.Abs(radius) : 0; // not used without a circle
                registers[SharedBytes / 4 + 5] = 0;
                _gl.Uniform4fv(program.Uniforms, Registers, registers);
                program.Version = _version;
                program.Flip = flip;
                GfxCounters.Applies++;
            }
        }

        private void UseVertices(GlesBuffer buffer, bool instances, int first)
        {
            if (_glVertices == buffer && _glFirstInstance == first)
            {
                return;
            }

            _glVertices = null;

            if (_glLayout != (instances ? 1 : 0))
            {
                uint divisor = instances ? 1u : 0u;

                for (uint i = 1; i < 5; i++)
                {
                    _gl.VertexAttribDivisor(i, divisor);
                }

                if (instances)
                {
                    _gl.EnableVertexAttribArray(4);
                    BindBuffer(Gl.ARRAY_BUFFER, _corners);
                    _gl.VertexAttribPointer(0, 2, Gl.FLOAT, 0, 2 * sizeof(float), 0);
                }
                else
                {
                    _gl.DisableVertexAttribArray(4);
                }

                _glLayout = instances ? 1 : 0;
            }

            BindBuffer(Gl.ARRAY_BUFFER, buffer.Id);

            if (instances)
            {
                nint at = (nint)first * InstanceSize; // ES has no first instance
                _gl.VertexAttribPointer(1, 4, Gl.FLOAT, 0, InstanceSize, at);
                _gl.VertexAttribPointer(2, 4, Gl.FLOAT, 0, InstanceSize, at + 16);
                _gl.VertexAttribPointer(3, 2, Gl.FLOAT, 0, InstanceSize, at + 32);
                _gl.VertexAttribPointer(4, 4, Gl.UNSIGNED_BYTE, 0, InstanceSize, at + 40);
            }
            else
            {
                for (uint i = 0; i < 4; i++)
                {
                    _gl.VertexAttribPointer(i, 3, Gl.FLOAT, 0, VertexSize, (nint)i * 12);
                }
            }

            _glVertices = buffer;
            _glFirstInstance = first;
            GfxCounters.VertexBuffers++;
        }

        protected override void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount)
        {
            if (_lost)
            {
                return;
            }

            if (_dirty)
            {
                Apply();
            }

            UseVertices((GlesBuffer)vertices, false, 0);
            BindBuffer(Gl.ELEMENT_ARRAY_BUFFER, ((GlesBuffer)indices).Id);
            _gl.DrawElements(Gl.TRIANGLES, indexCount, Gl.UNSIGNED_SHORT, (nint)firstIndex * sizeof(ushort));
        }

        protected override void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count)
        {
            if (_lost)
            {
                return;
            }

            if (_dirty)
            {
                Apply();
            }

            UseVertices((GlesBuffer)instances, true, firstInstance);
            BindBuffer(Gl.ELEMENT_ARRAY_BUFFER, _cornerIndices);
            _gl.DrawElementsInstanced(Gl.TRIANGLES, 6, Gl.UNSIGNED_SHORT, 0, count);
        }

        // ---- the rest ----

        protected override void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            if (_lost)
            {
                return;
            }

            uint framebuffer = target == null ? 0 : ((GlesTarget)target).Framebuffer;

            if (_glReadFramebuffer != framebuffer)
            {
                _gl.BindFramebuffer(Gl.READ_FRAMEBUFFER, framebuffer);
                _glReadFramebuffer = framebuffer;
            }

            fixed (byte* p = into)
            {
                _gl.ReadPixels(rect.X, target == null ? _height - rect.Y - rect.Height : rect.Y, rect.Width, rect.Height, Gl.RGBA, Gl.UNSIGNED_BYTE, p);
            }

            if (target == null)
            {
                TurnOver(into, rect.Width * 4);
            }

            CheckNow(); // a lost context reads nothing, and says so only here
        }

        // in place: a 4K screenshot is 33 MB
        private static void TurnOver(Span<byte> pixels, int row)
        {
            Span<byte> part = stackalloc byte[1024];

            for (int top = 0, bottom = pixels.Length - row; top < bottom; top += row, bottom -= row)
            {
                for (int x = 0; x < row; x += part.Length)
                {
                    int length = Math.Min(part.Length, row - x);
                    Span<byte> a = pixels.Slice(top + x, length), b = pixels.Slice(bottom + x, length);
                    a.CopyTo(part);
                    b.CopyTo(a);
                    part.Slice(0, length).CopyTo(b);
                }
            }
        }

        protected override void ForgetStateCore()
        {
            _dirty = true;
            _version++;
            Array.Clear(_textures); // the base forgets them too
            _glDrawFramebuffer = _glReadFramebuffer = _glFrontFace = _glEquation = _glUnit = _glProgram = _glArrayBuffer = _glElementBuffer = Unknown;
            _glViewport = _glScissor = new Rectangle(0, 0, -1, -1);
            _glClip = _glBlending = _glColourMask = _glDepthTest = _glDepthMask = _glStencilTest = _glBlend = _glStencil = _glAlignment = _glLayout = -1;
            _glStencilMask = -1;
            _glClearColour = new Vector4(float.NaN); // equals nothing
            _glClearDepth = float.NaN;
            _glClearStencil = long.MinValue;
            _glVertices = null;
            Array.Fill(_glTextures, Unknown);
            Array.Fill(_glSamplers, Unknown);

            if (_lost)
            {
                return;
            }

            // what never changes
            _gl.BindVertexArray(_vertexArray);
            _gl.Disable(Gl.DITHER); // on in a new context
            _gl.Enable(Gl.CULL_FACE);
            _gl.CullFace(Gl.BACK);
            _gl.DepthFunc(Gl.LEQUAL);
            _gl.PixelStorei(Gl.PACK_ALIGNMENT, 4);
        }

        // ---- errors ----

        private readonly HashSet<uint> _errors = new HashSet<uint>();
        private long _nextErrorCheck;

        /// <summary>Gets each kind of OpenGL error once, with the place.</summary>
        internal Action<string> LogError { get; set; }

        /// <summary>The clock of the checks at the end of a frame.</summary>
        internal Func<long> Milliseconds { get; set; } = static () => Environment.TickCount64;

        /// <summary><see cref="CheckErrors"/>, once in a few seconds: to be called by the host at the end of each frame, before it
        /// presents, and in updates without a frame. The driver keeps one flag for a kind of error, and may keep one flag for all
        /// kinds: what is told late can stand for more errors, of other kinds too, and the place is only "since the last time".</summary>
        /// <remarks>Not in every frame, in no build: the answer has to wait for the driver's own thread. NVIDIA's driver gives that
        /// thread up for good when some 50 frames in a row make it wait, and then every call that reaches it costs the client's
        /// thread several times as much (measured: 250 us a frame instead of 45). The reset status does the same.</remarks>
        internal void CheckErrorsWhenDue()
        {
            long now = Milliseconds();

            if (now >= _nextErrorCheck)
            {
                _nextErrorCheck = now + ErrorCheckMilliseconds;
                CheckErrors();
            }
        }

        /// <summary>Asks for the errors since the last time, and logs them.</summary>
        internal void CheckErrors() => TakeErrors("in this frame or before it");

        /// <summary>Takes what glGetError has. Allocates only for a kind that is logged.</summary>
        /// <param name="place">For the log, with the size behind "a texture", "a target" or "a buffer".</param>
        /// <param name="width">Or the bytes of a buffer; 0: no size.</param>
        /// <returns>Whether GL_OUT_OF_MEMORY was among them.</returns>
        private bool TakeErrors(string place, int width = 0, int height = 0)
        {
            bool noMemory = false;

            for (int i = 0; i < 8 && !_lost && !_disposed; i++)
            {
                uint error = _gl.GetError();

                if (error == 0)
                {
                    break;
                }

                noMemory |= error == Gl.OUT_OF_MEMORY;

                if (LogError != null && _errors.Add(error))
                {
                    LogError($"OpenGL ES error 0x{error:X4} {Sized(place, width, height)}; the next ones of this kind are not logged");
                }

                if (error == Gl.CONTEXT_LOST)
                {
                    CheckLost(); // the status says why, and the first reason stays
                    Lose("GL_CONTEXT_LOST"); // it can give this for ever
                }
            }

            return noMemory;
        }

        // "when a texture was made" becomes "when a texture of 4x4 was made"
        private static string Sized(string place, int width, int height) =>
            width == 0 ? place : place.Replace(" was made", height == 0 ? $" of {width} bytes was made" : $" of {width}x{height} was made");

        protected override void DisposeCore()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_lost)
            {
                return;
            }

            _gl.BindVertexArray(0);
            _gl.UseProgram(0);
            _gl.DeleteProgram(_quad.Id); // names that are 0 are ignored
            _gl.DeleteProgram(_instanced.Id);
            uint* ids = stackalloc uint[] { _corners, _cornerIndices, _vertexArray };
            _gl.DeleteBuffers(2, ids);
            _gl.DeleteVertexArrays(1, ids + 2);

            fixed (uint* samplers = _samplerObjects)
            {
                _gl.DeleteSamplers(_samplerObjects.Length, samplers);
            }
        }
    }
}
