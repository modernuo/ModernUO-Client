// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.Gles
{
    /// <summary>
    /// The OpenGL ES 3.0 functions the device calls, and no others: all of them are in WebGL2 too, but for
    /// <see cref="GetGraphicsResetStatus"/>, which has an event in its place there. The pointers belong to the
    /// context that was current when they were loaded; that one must be current, on this thread, at every call.
    /// </summary>
    internal sealed unsafe class GlApi
    {
        public readonly delegate* unmanaged<uint, void> ActiveTexture;
        public readonly delegate* unmanaged<uint, uint, void> AttachShader;
        public readonly delegate* unmanaged<uint, uint, void> BindBuffer;
        public readonly delegate* unmanaged<uint, uint, void> BindFramebuffer;
        public readonly delegate* unmanaged<uint, uint, void> BindRenderbuffer;
        public readonly delegate* unmanaged<uint, uint, void> BindSampler;
        public readonly delegate* unmanaged<uint, uint, void> BindTexture;
        public readonly delegate* unmanaged<uint, void> BindVertexArray;
        public readonly delegate* unmanaged<uint, uint, void> BlendEquationSeparate;
        public readonly delegate* unmanaged<uint, uint, uint, uint, void> BlendFuncSeparate;
        public readonly delegate* unmanaged<uint, nint, void*, uint, void> BufferData;
        public readonly delegate* unmanaged<uint, nint, nint, void*, void> BufferSubData;
        public readonly delegate* unmanaged<uint, uint> CheckFramebufferStatus;
        public readonly delegate* unmanaged<uint, void> Clear;
        public readonly delegate* unmanaged<float, float, float, float, void> ClearColor;
        public readonly delegate* unmanaged<float, void> ClearDepthf;
        public readonly delegate* unmanaged<int, void> ClearStencil;
        public readonly delegate* unmanaged<byte, byte, byte, byte, void> ColorMask;
        public readonly delegate* unmanaged<uint, void> CompileShader;
        public readonly delegate* unmanaged<uint> CreateProgram;
        public readonly delegate* unmanaged<uint, uint> CreateShader;
        public readonly delegate* unmanaged<uint, void> CullFace;
        public readonly delegate* unmanaged<int, uint*, void> DeleteBuffers;
        public readonly delegate* unmanaged<int, uint*, void> DeleteFramebuffers;
        public readonly delegate* unmanaged<uint, void> DeleteProgram;
        public readonly delegate* unmanaged<int, uint*, void> DeleteRenderbuffers;
        public readonly delegate* unmanaged<int, uint*, void> DeleteSamplers;
        public readonly delegate* unmanaged<uint, void> DeleteShader;
        public readonly delegate* unmanaged<int, uint*, void> DeleteTextures;
        public readonly delegate* unmanaged<int, uint*, void> DeleteVertexArrays;
        public readonly delegate* unmanaged<uint, void> DepthFunc;
        public readonly delegate* unmanaged<byte, void> DepthMask;
        public readonly delegate* unmanaged<uint, void> Disable;
        public readonly delegate* unmanaged<uint, void> DisableVertexAttribArray;
        public readonly delegate* unmanaged<uint, int, uint, nint, void> DrawElements;
        public readonly delegate* unmanaged<uint, int, uint, nint, int, void> DrawElementsInstanced;
        public readonly delegate* unmanaged<uint, void> Enable;
        public readonly delegate* unmanaged<uint, void> EnableVertexAttribArray;
        public readonly delegate* unmanaged<uint, uint, uint, uint, void> FramebufferRenderbuffer;
        public readonly delegate* unmanaged<uint, uint, uint, uint, int, void> FramebufferTexture2D;
        public readonly delegate* unmanaged<uint, void> FrontFace;
        public readonly delegate* unmanaged<int, uint*, void> GenBuffers;
        public readonly delegate* unmanaged<int, uint*, void> GenFramebuffers;
        public readonly delegate* unmanaged<int, uint*, void> GenRenderbuffers;
        public readonly delegate* unmanaged<int, uint*, void> GenSamplers;
        public readonly delegate* unmanaged<int, uint*, void> GenTextures;
        public readonly delegate* unmanaged<int, uint*, void> GenVertexArrays;
#if CUO_DEVTOOLS
        // a driver may have to wait for its own thread to answer: not in a release build
        public readonly delegate* unmanaged<uint> GetError;
#endif
        /// <summary>Null when the context tells of no loss.</summary>
        public readonly delegate* unmanaged<uint> GetGraphicsResetStatus;
        public readonly delegate* unmanaged<uint, int*, void> GetIntegerv;
        public readonly delegate* unmanaged<uint, int, int*, byte*, void> GetProgramInfoLog;
        public readonly delegate* unmanaged<uint, uint, int*, void> GetProgramiv;
        public readonly delegate* unmanaged<uint, int, int*, byte*, void> GetShaderInfoLog;
        public readonly delegate* unmanaged<uint, uint, int*, void> GetShaderiv;
        public readonly delegate* unmanaged<uint, byte*, int> GetUniformLocation;
        public readonly delegate* unmanaged<uint, int, uint*, void> InvalidateFramebuffer;
        public readonly delegate* unmanaged<uint, void> LinkProgram;
        public readonly delegate* unmanaged<uint, int, void> PixelStorei;
        public readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> ReadPixels;
        public readonly delegate* unmanaged<uint, uint, int, int, void> RenderbufferStorage;
        public readonly delegate* unmanaged<uint, uint, int, void> SamplerParameteri;
        public readonly delegate* unmanaged<int, int, int, int, void> Scissor;
        public readonly delegate* unmanaged<uint, int, byte**, int*, void> ShaderSource;
        public readonly delegate* unmanaged<uint, int, uint, void> StencilFunc;
        public readonly delegate* unmanaged<uint, void> StencilMask;
        public readonly delegate* unmanaged<uint, uint, uint, void> StencilOp;
        public readonly delegate* unmanaged<uint, int, uint, int, int, void> TexStorage2D;
        public readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexSubImage2D;
        public readonly delegate* unmanaged<int, int, void> Uniform1i;
        public readonly delegate* unmanaged<int, int, float*, void> Uniform4fv;
        public readonly delegate* unmanaged<uint, void> UseProgram;
        public readonly delegate* unmanaged<uint, uint, void> VertexAttribDivisor;
        public readonly delegate* unmanaged<uint, int, uint, byte, int, nint, void> VertexAttribPointer;
        public readonly delegate* unmanaged<int, int, int, int, void> Viewport;

        /// <param name="getProc">The address of a function by its full name, as SDL_GL_GetProcAddress gives it; zero if there is
        /// none.</param>
        /// <param name="resetStatus">That of the driver's robustness extension, or zero.</param>
        /// <exception cref="NotSupportedException">The context has not all of them; the message names the first missing one.</exception>
        public static GlApi Load(Func<string, IntPtr> getProc, IntPtr resetStatus = 0) => new GlApi(getProc, resetStatus);

        private GlApi(Func<string, IntPtr> getProc, IntPtr resetStatus)
        {
            GetGraphicsResetStatus = (delegate* unmanaged<uint>)resetStatus;

            void* Get(string name)
            {
                IntPtr address = getProc(name);

                return address != IntPtr.Zero ? (void*)address : throw new NotSupportedException($"The OpenGL ES context has no {name}");
            }

            ActiveTexture = (delegate* unmanaged<uint, void>)Get("glActiveTexture");
            AttachShader = (delegate* unmanaged<uint, uint, void>)Get("glAttachShader");
            BindBuffer = (delegate* unmanaged<uint, uint, void>)Get("glBindBuffer");
            BindFramebuffer = (delegate* unmanaged<uint, uint, void>)Get("glBindFramebuffer");
            BindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Get("glBindRenderbuffer");
            BindSampler = (delegate* unmanaged<uint, uint, void>)Get("glBindSampler");
            BindTexture = (delegate* unmanaged<uint, uint, void>)Get("glBindTexture");
            BindVertexArray = (delegate* unmanaged<uint, void>)Get("glBindVertexArray");
            BlendEquationSeparate = (delegate* unmanaged<uint, uint, void>)Get("glBlendEquationSeparate");
            BlendFuncSeparate = (delegate* unmanaged<uint, uint, uint, uint, void>)Get("glBlendFuncSeparate");
            BufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)Get("glBufferData");
            BufferSubData = (delegate* unmanaged<uint, nint, nint, void*, void>)Get("glBufferSubData");
            CheckFramebufferStatus = (delegate* unmanaged<uint, uint>)Get("glCheckFramebufferStatus");
            Clear = (delegate* unmanaged<uint, void>)Get("glClear");
            ClearColor = (delegate* unmanaged<float, float, float, float, void>)Get("glClearColor");
            ClearDepthf = (delegate* unmanaged<float, void>)Get("glClearDepthf");
            ClearStencil = (delegate* unmanaged<int, void>)Get("glClearStencil");
            ColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)Get("glColorMask");
            CompileShader = (delegate* unmanaged<uint, void>)Get("glCompileShader");
            CreateProgram = (delegate* unmanaged<uint>)Get("glCreateProgram");
            CreateShader = (delegate* unmanaged<uint, uint>)Get("glCreateShader");
            CullFace = (delegate* unmanaged<uint, void>)Get("glCullFace");
            DeleteBuffers = (delegate* unmanaged<int, uint*, void>)Get("glDeleteBuffers");
            DeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Get("glDeleteFramebuffers");
            DeleteProgram = (delegate* unmanaged<uint, void>)Get("glDeleteProgram");
            DeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Get("glDeleteRenderbuffers");
            DeleteSamplers = (delegate* unmanaged<int, uint*, void>)Get("glDeleteSamplers");
            DeleteShader = (delegate* unmanaged<uint, void>)Get("glDeleteShader");
            DeleteTextures = (delegate* unmanaged<int, uint*, void>)Get("glDeleteTextures");
            DeleteVertexArrays = (delegate* unmanaged<int, uint*, void>)Get("glDeleteVertexArrays");
            DepthFunc = (delegate* unmanaged<uint, void>)Get("glDepthFunc");
            DepthMask = (delegate* unmanaged<byte, void>)Get("glDepthMask");
            Disable = (delegate* unmanaged<uint, void>)Get("glDisable");
            DisableVertexAttribArray = (delegate* unmanaged<uint, void>)Get("glDisableVertexAttribArray");
            DrawElements = (delegate* unmanaged<uint, int, uint, nint, void>)Get("glDrawElements");
            DrawElementsInstanced = (delegate* unmanaged<uint, int, uint, nint, int, void>)Get("glDrawElementsInstanced");
            Enable = (delegate* unmanaged<uint, void>)Get("glEnable");
            EnableVertexAttribArray = (delegate* unmanaged<uint, void>)Get("glEnableVertexAttribArray");
            FramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)Get("glFramebufferRenderbuffer");
            FramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Get("glFramebufferTexture2D");
            FrontFace = (delegate* unmanaged<uint, void>)Get("glFrontFace");
            GenBuffers = (delegate* unmanaged<int, uint*, void>)Get("glGenBuffers");
            GenFramebuffers = (delegate* unmanaged<int, uint*, void>)Get("glGenFramebuffers");
            GenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Get("glGenRenderbuffers");
            GenSamplers = (delegate* unmanaged<int, uint*, void>)Get("glGenSamplers");
            GenTextures = (delegate* unmanaged<int, uint*, void>)Get("glGenTextures");
            GenVertexArrays = (delegate* unmanaged<int, uint*, void>)Get("glGenVertexArrays");
#if CUO_DEVTOOLS
            GetError = (delegate* unmanaged<uint>)Get("glGetError");
#endif
            GetIntegerv = (delegate* unmanaged<uint, int*, void>)Get("glGetIntegerv");
            GetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Get("glGetProgramInfoLog");
            GetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)Get("glGetProgramiv");
            GetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Get("glGetShaderInfoLog");
            GetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)Get("glGetShaderiv");
            GetUniformLocation = (delegate* unmanaged<uint, byte*, int>)Get("glGetUniformLocation");
            InvalidateFramebuffer = (delegate* unmanaged<uint, int, uint*, void>)Get("glInvalidateFramebuffer");
            LinkProgram = (delegate* unmanaged<uint, void>)Get("glLinkProgram");
            PixelStorei = (delegate* unmanaged<uint, int, void>)Get("glPixelStorei");
            ReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Get("glReadPixels");
            RenderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)Get("glRenderbufferStorage");
            SamplerParameteri = (delegate* unmanaged<uint, uint, int, void>)Get("glSamplerParameteri");
            Scissor = (delegate* unmanaged<int, int, int, int, void>)Get("glScissor");
            ShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Get("glShaderSource");
            StencilFunc = (delegate* unmanaged<uint, int, uint, void>)Get("glStencilFunc");
            StencilMask = (delegate* unmanaged<uint, void>)Get("glStencilMask");
            StencilOp = (delegate* unmanaged<uint, uint, uint, void>)Get("glStencilOp");
            TexStorage2D = (delegate* unmanaged<uint, int, uint, int, int, void>)Get("glTexStorage2D");
            TexSubImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Get("glTexSubImage2D");
            Uniform1i = (delegate* unmanaged<int, int, void>)Get("glUniform1i");
            Uniform4fv = (delegate* unmanaged<int, int, float*, void>)Get("glUniform4fv");
            UseProgram = (delegate* unmanaged<uint, void>)Get("glUseProgram");
            VertexAttribDivisor = (delegate* unmanaged<uint, uint, void>)Get("glVertexAttribDivisor");
            VertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, nint, void>)Get("glVertexAttribPointer");
            Viewport = (delegate* unmanaged<int, int, int, int, void>)Get("glViewport");
        }
    }
}
