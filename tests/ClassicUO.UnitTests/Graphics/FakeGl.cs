// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using ClassicUO.Graphics.Gles;
using Microsoft.Xna.Framework;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// An OpenGL ES 3.0 context without a driver: writes the calls down and keeps the state a draw would see, with OpenGL's own
    /// rules (what a delete unbinds, that names are used again, what belongs to the vertex array object). What a driver or
    /// WebGL2 would refuse, or would leave undefined, is in <see cref="Errors"/>, which every test expects to be empty. As with a
    /// real context the calls go to the current one of the thread: the one made last.
    /// </summary>
    internal sealed unsafe class FakeGl
    {
        [ThreadStatic] private static FakeGl _current;

        public readonly List<string> Calls = new();
        public readonly List<string> Errors = new();

        /// <summary>Whether <see cref="Calls"/> and <see cref="Draws"/> are written; without them no call allocates.</summary>
        public bool Record = true;

        /// <summary>All calls, also those that are not written down.</summary>
        public int Count;

        public int MaxTexture = 16384, MaxRenderbuffer = 16384;

        /// <summary>There is no memory: nothing gets storage, so the next framebuffers are not complete.</summary>
        public bool FailTargets;

        /// <summary>The compiler refuses the shaders with this in their text.</summary>
        public string RefusedShader;

        public bool RefusesPrograms;

        /// <summary>A uniform that the driver does not know.</summary>
        public string MissingUniform;

        /// <summary>What glGetError gives, one at a time.</summary>
        public readonly Queue<uint> PendingErrors = new();

        /// <summary>The storage function that finds no memory: it makes none and leaves GL_OUT_OF_MEMORY.</summary>
        public string NoMemoryIn;

        /// <summary>From which call of it on, counted down.</summary>
        public int NoMemoryInCall = 1;

        /// <summary>The context is lost in this function.</summary>
        public string LostIn;

        /// <summary>In which call of it, counted down.</summary>
        public int LostInCall = 1;

        /// <summary>glGetError does not tell of a loss, only the reset status does.</summary>
        public bool SilentLoss;

        /// <summary>This function leaves GL_INVALID_OPERATION, once.</summary>
        public string ErrorIn;

        /// <summary>A function the context lacks.</summary>
        public string Missing;

        /// <summary>What glGetGraphicsResetStatus gives; not 0: the context is lost.</summary>
        public uint ResetStatus;

        /// <summary>How often it was asked.</summary>
        public int ResetChecks;

        /// <summary>What the context says it does at a reset; LOSE_CONTEXT_ON_RESET when it was made with notices.</summary>
        public int ResetStrategy = (int)Gl.LOSE_CONTEXT_ON_RESET;

        /// <summary>The device has heard of the loss: every later call is in <see cref="AfterLoss"/>.</summary>
        public bool Told;
        public readonly List<string> AfterLoss = new();

        // ---- objects ----

        public const uint RGB5_A1 = 0x8057, UNSIGNED_SHORT_5_5_5_1 = 0x8034;

        public sealed class Texture
        {
            public int Width, Height;
            public uint Format;
            public ushort[] Words; // of RGB5_A1: what was uploaded
        }

        public sealed class Buffer
        {
            public byte[] Data;
            public int Storages;   // how often it got new storage
            public uint Binding;   // the first it was bound to
        }

        public sealed class Framebuffer
        {
            public uint Colour, Depth, Stencil;
        }

        public struct Attribute
        {
            public bool Enabled;
            public int Size, Stride;
            public uint Type, Buffer, Divisor;
            public nint Offset;

            public override string ToString() => $"{Size}x{Type:X4}/{Stride}@{Offset}{(Divisor == 0 ? "" : "/i")}:{Buffer}";
        }

        public sealed class Draw
        {
            public string Call;
            public uint Framebuffer, Program, ElementBuffer;
            public Rectangle Viewport;
            public Rectangle? Scissor;
            public uint[] Textures, Samplers;
            public Attribute[] Attributes;
            public float[] Uniforms;
            public uint FrontFace;
            public bool Mask, DepthTest, DepthMask, Stencil, Blending;
            public (uint, uint, uint, uint, uint) Blend;
            public (uint Function, int Reference, uint Pass, uint Mask) StencilValues;

            /// <summary>Of each vertex: the first float of attribute 0.</summary>
            public float[] X;
        }

        public readonly List<Draw> Draws = new();
        public readonly SortedDictionary<uint, Texture> Textures = new();
        public readonly SortedDictionary<uint, Buffer> Buffers = new();
        public readonly SortedDictionary<uint, Framebuffer> Framebuffers = new();
        public readonly SortedDictionary<uint, (uint Format, int Width, int Height)> Renderbuffers = new();
        public readonly SortedDictionary<uint, Dictionary<uint, int>> SamplerObjects = new();
        public readonly SortedDictionary<uint, float[]> Programs = new();
        public readonly SortedSet<uint> Shaders = new(), VertexArrays = new();
        public readonly Dictionary<string, int> Units = new();

        /// <summary>The number of objects that are left.</summary>
        public int Left => Textures.Count + Buffers.Count + Framebuffers.Count + Renderbuffers.Count + SamplerObjects.Count + Programs.Count + Shaders.Count + VertexArrays.Count;

        // ---- state ----

        public readonly HashSet<uint> Enabled = new() { Gl.DITHER };
        public uint DrawFramebuffer, ReadFramebuffer, ArrayBuffer, ElementBuffer, VertexArray, Unit, Program, Renderbuffer;
        public readonly uint[] BoundTextures = new uint[16], BoundSamplers = new uint[16];
        public readonly Attribute[] Attributes = new Attribute[16];
        public Rectangle Viewport, Scissor;
        public (uint, uint, uint, uint) BlendFunc = (Gl.ONE, Gl.ZERO, Gl.ONE, Gl.ZERO);
        public uint Equation = Gl.FUNC_ADD, FrontFace = Gl.CCW, DepthFunc = 0x0201, StencilMask = uint.MaxValue;
        public bool ColourMask = true, DepthMask = true;
        public (uint Function, int Reference, uint Pass) Stencil = (Gl.ALWAYS, 0, Gl.KEEP);
        public Vector4 ClearColour;
        public float ClearDepth = 1;
        public int ClearStencil, UnpackAlignment = 4;

        public FakeGl() => _current = this;

        public GlApi Load() => GlApi.Load(Find);

        public IntPtr Find(string name) =>
            name == Missing ? IntPtr.Zero : typeof(FakeGl).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)?.MethodHandle.GetFunctionPointer() ?? IntPtr.Zero;

        public string[] Take()
        {
            string[] calls = Calls.ToArray();
            Calls.Clear();

            return calls;
        }

        private static FakeGl Called([CallerMemberName] string name = null)
        {
            FakeGl gl = _current;
            gl.Count++;

            if (name == gl.ErrorIn)
            {
                gl.ErrorIn = null;
                gl.PendingErrors.Enqueue(0x0502);
            }

            if (name == gl.LostIn && --gl.LostInCall <= 0)
            {
                gl.ResetStatus = 0x8253;
            }

            if (gl.Told)
            {
                gl.AfterLoss.Add(name);
            }

            return gl;
        }

        private void Add(FormattableString call)
        {
            if (Record)
            {
                Calls.Add(call.ToString(CultureInfo.InvariantCulture));
            }
        }

        private void Check(bool good, string error, uint value = 0)
        {
            if (!good)
            {
                Errors.Add(value == 0 ? error : $"{error}: {value} = 0x{value:X}");
            }
        }

        private bool Fails([CallerMemberName] string name = null)
        {
            if (name != NoMemoryIn || --NoMemoryInCall > 0)
            {
                return false;
            }

            PendingErrors.Enqueue(Gl.OUT_OF_MEMORY);

            return true;
        }

        private static uint NewName(ICollection<uint> used)
        {
            uint id = 1;

            while (used.Contains(id))
            {
                id++;
            }

            return id;
        }

        // ---- the functions; an exception must not leave them ----

        [UnmanagedCallersOnly]
        private static uint glGetError()
        {
            FakeGl g = Called();

            // a lost context answers so every time, and before what was pending. Told waits for the status question, which
            // is still allowed then
            if (g.ResetStatus != 0 && !g.SilentLoss)
            {
                return Gl.CONTEXT_LOST;
            }

            bool any = g.PendingErrors.TryDequeue(out uint error);
            g.Told |= any && error == Gl.CONTEXT_LOST;

            return any ? error : 0;
        }

        [UnmanagedCallersOnly]
        private static uint glGetGraphicsResetStatus() => Called().AskedForReset();

        [UnmanagedCallersOnly]
        private static uint glGetGraphicsResetStatusKHR() => Called().AskedForReset();

        [UnmanagedCallersOnly]
        private static uint glGetGraphicsResetStatusEXT() => Called().AskedForReset();

        private uint AskedForReset()
        {
            ResetChecks++;
            Told |= ResetStatus != 0;

            return ResetStatus;
        }

        [UnmanagedCallersOnly]
        private static void glGetIntegerv(uint name, int* value)
        {
            FakeGl g = Called();
            g.Check(name is Gl.MAX_TEXTURE_SIZE or Gl.MAX_RENDERBUFFER_SIZE or Gl.RESET_NOTIFICATION_STRATEGY, "unknown limit", name);
            *value = name == Gl.MAX_TEXTURE_SIZE ? g.MaxTexture : name == Gl.MAX_RENDERBUFFER_SIZE ? g.MaxRenderbuffer : g.ResetStrategy;
        }

        private static void Set(uint capability, bool on)
        {
            FakeGl g = Called();
            g.Check(capability is Gl.BLEND or Gl.CULL_FACE or Gl.DEPTH_TEST or Gl.DITHER or Gl.SCISSOR_TEST or Gl.STENCIL_TEST, "unknown capability", capability);

            if (on) g.Enabled.Add(capability); else g.Enabled.Remove(capability);
            if (g.Record) g.Add($"{(on ? "enable" : "disable")}:{capability:X4}");
        }

        [UnmanagedCallersOnly]
        private static void glEnable(uint capability) => Set(capability, true);

        [UnmanagedCallersOnly]
        private static void glDisable(uint capability) => Set(capability, false);

        [UnmanagedCallersOnly]
        private static void glViewport(int x, int y, int width, int height)
        {
            FakeGl g = Called();
            g.Check((width | height) >= 0, "negative viewport");
            g.Viewport = new Rectangle(x, y, width, height);
            if (g.Record) g.Add($"viewport:{x},{y},{width},{height}");
        }

        [UnmanagedCallersOnly]
        private static void glScissor(int x, int y, int width, int height)
        {
            FakeGl g = Called();
            g.Check((width | height) >= 0, "negative scissor");
            g.Scissor = new Rectangle(x, y, width, height);
            if (g.Record) g.Add($"scissor:{x},{y},{width},{height}");
        }

        [UnmanagedCallersOnly]
        private static void glCullFace(uint face)
        {
            FakeGl g = Called();
            g.Check(face == Gl.BACK, "another face is culled");
        }

        [UnmanagedCallersOnly]
        private static void glFrontFace(uint face)
        {
            FakeGl g = Called();
            g.Check(face is Gl.CW or Gl.CCW, "front face");
            g.FrontFace = face;
            if (g.Record) g.Add($"front:{(face == Gl.CW ? "cw" : "ccw")}");
        }

        [UnmanagedCallersOnly]
        private static void glBlendFuncSeparate(uint source, uint destination, uint alphaSource, uint alphaDestination)
        {
            FakeGl g = Called();
            g.BlendFunc = (source, destination, alphaSource, alphaDestination);
            if (g.Record) g.Add($"blend:{source:X},{destination:X},{alphaSource:X},{alphaDestination:X}");
        }

        [UnmanagedCallersOnly]
        private static void glBlendEquationSeparate(uint colour, uint alpha)
        {
            FakeGl g = Called();
            g.Check(alpha == Gl.FUNC_ADD, "alpha equation");
            g.Equation = colour;
            if (g.Record) g.Add($"equation:{colour:X}");
        }

        [UnmanagedCallersOnly]
        private static void glColorMask(byte r, byte green, byte b, byte a)
        {
            FakeGl g = Called();
            g.Check(r == green && r == b && r == a, "a part of the colour is masked");
            g.ColourMask = r != 0;
            if (g.Record) g.Add($"mask:{r}");
        }

        [UnmanagedCallersOnly]
        private static void glDepthMask(byte on)
        {
            FakeGl g = Called();
            g.DepthMask = on != 0;
            if (g.Record) g.Add($"depthmask:{on}");
        }

        [UnmanagedCallersOnly]
        private static void glDepthFunc(uint function) => Called().DepthFunc = function;

        [UnmanagedCallersOnly]
        private static void glStencilMask(uint mask)
        {
            FakeGl g = Called();
            g.StencilMask = mask;
            if (g.Record) g.Add($"stencilmask:{mask:X}");
        }

        [UnmanagedCallersOnly]
        private static void glStencilFunc(uint function, int reference, uint mask)
        {
            FakeGl g = Called();
            g.Check(mask == uint.MaxValue, "stencil read mask");
            g.Stencil = (function, reference, g.Stencil.Pass);
            if (g.Record) g.Add($"stencil:{function:X},{reference}");
        }

        [UnmanagedCallersOnly]
        private static void glStencilOp(uint fail, uint depthFail, uint pass)
        {
            FakeGl g = Called();
            g.Check(fail == Gl.KEEP && depthFail == Gl.KEEP, "stencil operations");
            g.Stencil.Pass = pass;
            if (g.Record) g.Add($"stencilop:{pass:X}");
        }

        [UnmanagedCallersOnly]
        private static void glClearColor(float r, float green, float b, float a) => Called().ClearColour = new Vector4(r, green, b, a);

        [UnmanagedCallersOnly]
        private static void glClearDepthf(float depth) => Called().ClearDepth = depth;

        [UnmanagedCallersOnly]
        private static void glClearStencil(int stencil) => Called().ClearStencil = stencil;

        [UnmanagedCallersOnly]
        private static void glClear(uint bits)
        {
            FakeGl g = Called();

            // the interface's clear is never limited
            g.Check(!g.Enabled.Contains(Gl.SCISSOR_TEST), "a clear under the scissor");
            g.Check((bits & Gl.COLOR_BUFFER_BIT) == 0 || g.ColourMask, "a clear under the colour mask");
            g.Check((bits & Gl.DEPTH_BUFFER_BIT) == 0 || g.DepthMask, "a clear under the depth mask");
            g.Check((bits & Gl.STENCIL_BUFFER_BIT) == 0 || g.StencilMask == uint.MaxValue, "a clear under the stencil mask");
            if (g.Record) g.Add($"clear:{bits:X} fb{g.DrawFramebuffer} {g.ClearColour.X},{g.ClearColour.Y},{g.ClearColour.Z},{g.ClearColour.W}/{g.ClearDepth}/{g.ClearStencil}");
        }

        // ---- textures and samplers ----

        [UnmanagedCallersOnly]
        private static void glActiveTexture(uint unit)
        {
            FakeGl g = Called();
            g.Check(unit - Gl.TEXTURE0 < 16, "texture unit");
            g.Unit = Math.Min(unit - Gl.TEXTURE0, 15);
            if (g.Record) g.Add($"unit:{g.Unit}");
        }

        [UnmanagedCallersOnly]
        private static void glBindTexture(uint target, uint id)
        {
            FakeGl g = Called();
            g.Check(target == Gl.TEXTURE_2D && (id == 0 || g.Textures.ContainsKey(id)), "texture does not exist", id);
            g.BoundTextures[g.Unit] = id;
            if (g.Record) g.Add($"texture:{g.Unit}={id}");
        }

        [UnmanagedCallersOnly]
        private static void glGenTextures(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Textures[ids[i] = NewName(g.Textures.Keys)] = new Texture();
            }
        }

        [UnmanagedCallersOnly]
        private static void glDeleteTextures(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                uint id = ids[i];
                g.Check(id == 0 || g.Textures.Remove(id), "texture deleted twice", id);

                for (int unit = 0; unit < 16; unit++)
                {
                    if (g.BoundTextures[unit] == id) g.BoundTextures[unit] = 0;
                }

                if (g.Record) g.Add($"delete texture:{id}");
            }
        }

        [UnmanagedCallersOnly]
        private static void glTexStorage2D(uint target, int levels, uint format, int width, int height)
        {
            FakeGl g = Called();
            g.Check(g.Textures.TryGetValue(g.BoundTextures[g.Unit], out Texture texture) && texture.Width == 0, "storage for no texture, or twice");
            g.Check(levels == 1 && format is Gl.RGBA8 or Gl.RGB565 or RGB5_A1, "texture format", format);

            if (!g.Fails() && texture != null && !g.FailTargets)
            {
                (texture.Width, texture.Height, texture.Format) = (width, height, format);
                texture.Words = format == RGB5_A1 ? new ushort[width * height] : null;
            }

            if (g.Record) g.Add($"storage:{format:X},{width}x{height}");
        }

        [UnmanagedCallersOnly]
        private static void glTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, void* data)
        {
            FakeGl g = Called();
            bool known = g.Textures.TryGetValue(g.BoundTextures[g.Unit], out Texture texture);
            g.Check(known && x >= 0 && y >= 0 && x + width <= texture.Width && y + height <= texture.Height, "an upload outside of its texture");
            (uint, uint) wanted = texture?.Format switch
            {
                Gl.RGBA8 => (Gl.RGBA, Gl.UNSIGNED_BYTE),
                RGB5_A1 => (Gl.RGBA, UNSIGNED_SHORT_5_5_5_1),
                _ => (Gl.RGB, Gl.UNSIGNED_SHORT_5_6_5)
            };
            g.Check(known && (format, type) == wanted, "the format of an upload");
            int row = width * (type == Gl.UNSIGNED_BYTE ? 4 : 2);
            g.Check(row % g.UnpackAlignment == 0, "rows without gaps need a smaller alignment");

            if (known && texture.Words != null && type == UNSIGNED_SHORT_5_5_5_1)
            {
                for (int line = 0; line < height; line++)
                {
                    new ReadOnlySpan<ushort>((ushort*)data + line * width, width).CopyTo(texture.Words.AsSpan((y + line) * texture.Width + x, width));
                }
            }

            if (g.Record) g.Add($"upload:{g.BoundTextures[g.Unit]}@{x},{y},{width},{height} {format:X},{type:X}");
        }

        [UnmanagedCallersOnly]
        private static void glPixelStorei(uint name, int value)
        {
            FakeGl g = Called();
            g.Check(name is Gl.PACK_ALIGNMENT or Gl.UNPACK_ALIGNMENT && value is 1 or 2 or 4 or 8, "pixel store");
            if (name == Gl.UNPACK_ALIGNMENT) g.UnpackAlignment = value;
            if (g.Record) g.Add($"pixelstore:{name:X},{value}");
        }

        [UnmanagedCallersOnly]
        private static void glGenSamplers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.SamplerObjects[ids[i] = NewName(g.SamplerObjects.Keys)] = new Dictionary<uint, int>();
            }
        }

        [UnmanagedCallersOnly]
        private static void glDeleteSamplers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Check(ids[i] == 0 || g.SamplerObjects.Remove(ids[i]), "sampler deleted twice");
            }
        }

        [UnmanagedCallersOnly]
        private static void glSamplerParameteri(uint id, uint name, int value)
        {
            FakeGl g = Called();

            if (g.SamplerObjects.TryGetValue(id, out Dictionary<uint, int> sampler)) sampler[name] = value; else g.Check(false, "no such sampler");
        }

        [UnmanagedCallersOnly]
        private static void glBindSampler(uint unit, uint id)
        {
            FakeGl g = Called();
            g.Check(unit < 16 && g.SamplerObjects.ContainsKey(id), "no such sampler or unit");
            g.BoundSamplers[Math.Min(unit, 15)] = id;
            if (g.Record) g.Add($"sampler:{unit}={id}");
        }

        // ---- targets ----

        [UnmanagedCallersOnly]
        private static void glGenFramebuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Framebuffers[ids[i] = NewName(g.Framebuffers.Keys)] = new Framebuffer();
            }
        }

        [UnmanagedCallersOnly]
        private static void glDeleteFramebuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Check(g.Framebuffers.Remove(ids[i]), "framebuffer deleted twice", ids[i]);
                if (g.DrawFramebuffer == ids[i]) g.DrawFramebuffer = 0;
                if (g.ReadFramebuffer == ids[i]) g.ReadFramebuffer = 0;
                if (g.Record) g.Add($"delete framebuffer:{ids[i]}");
            }
        }

        [UnmanagedCallersOnly]
        private static void glBindFramebuffer(uint target, uint id)
        {
            FakeGl g = Called();
            g.Check(id == 0 || g.Framebuffers.ContainsKey(id), "framebuffer does not exist", id);
            g.Check(target is Gl.DRAW_FRAMEBUFFER or Gl.READ_FRAMEBUFFER, "framebuffer binding");
            if (target == Gl.READ_FRAMEBUFFER) g.ReadFramebuffer = id; else g.DrawFramebuffer = id;
            if (g.Record) g.Add($"{(target == Gl.READ_FRAMEBUFFER ? "read" : "draw")} framebuffer:{id}");
        }

        [UnmanagedCallersOnly]
        private static void glFramebufferTexture2D(uint target, uint attachment, uint textureTarget, uint texture, int level)
        {
            FakeGl g = Called();
            g.Check(target == Gl.DRAW_FRAMEBUFFER && attachment == Gl.COLOR_ATTACHMENT0 && g.Textures.ContainsKey(texture), "colour attachment");
            if (g.Framebuffers.TryGetValue(g.DrawFramebuffer, out Framebuffer framebuffer)) framebuffer.Colour = texture; else g.Check(false, "an attachment to the back buffer");
        }

        [UnmanagedCallersOnly]
        private static void glFramebufferRenderbuffer(uint target, uint attachment, uint renderbufferTarget, uint renderbuffer)
        {
            FakeGl g = Called();
            // drivers are known that do nothing for both in one call (FNA3D's OPENGL_SetRenderTargets)
            g.Check(g.Renderbuffers.TryGetValue(renderbuffer, out var storage) &&
                (attachment == Gl.DEPTH_ATTACHMENT || attachment == Gl.STENCIL_ATTACHMENT && storage.Format == Gl.DEPTH24_STENCIL8), "depth or stencil attachment", attachment);
            if (!g.Framebuffers.TryGetValue(g.DrawFramebuffer, out Framebuffer framebuffer)) g.Check(false, "an attachment to the back buffer");
            else if (attachment == Gl.STENCIL_ATTACHMENT) framebuffer.Stencil = renderbuffer;
            else framebuffer.Depth = renderbuffer;
        }

        [UnmanagedCallersOnly]
        private static void glGenRenderbuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Renderbuffers[ids[i] = NewName(g.Renderbuffers.Keys)] = default;
            }
        }

        [UnmanagedCallersOnly]
        private static void glDeleteRenderbuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Check(g.Renderbuffers.Remove(ids[i]), "renderbuffer deleted twice");
                if (g.Renderbuffer == ids[i]) g.Renderbuffer = 0;
            }
        }

        [UnmanagedCallersOnly]
        private static void glBindRenderbuffer(uint target, uint id)
        {
            FakeGl g = Called();
            g.Check(target == Gl.RENDERBUFFER && (id == 0 || g.Renderbuffers.ContainsKey(id)), "no such renderbuffer");
            g.Renderbuffer = id;
        }

        [UnmanagedCallersOnly]
        private static void glRenderbufferStorage(uint target, uint format, int width, int height)
        {
            FakeGl g = Called();
            g.Check(g.Renderbuffer != 0 && format is Gl.DEPTH24_STENCIL8 or Gl.DEPTH_COMPONENT24, "renderbuffer storage");
            g.Renderbuffers[g.Renderbuffer] = g.Fails() || g.FailTargets ? (format, 0, 0) : (format, width, height);
        }

        [UnmanagedCallersOnly]
        private static uint glCheckFramebufferStatus(uint target)
        {
            FakeGl g = Called();

            if (g.ResetStatus != 0)
            {
                return 0; // as every function of a lost context that gives a value
            }

            if (!g.Framebuffers.TryGetValue(g.DrawFramebuffer, out Framebuffer framebuffer))
            {
                return Gl.FRAMEBUFFER_COMPLETE; // the back buffer
            }

            if (framebuffer.Colour == 0 && framebuffer.Depth == 0)
            {
                return 0x8CD7; // nothing attached
            }

            // an attachment that is deleted, or has no storage, is not complete
            Texture colour = g.Textures.GetValueOrDefault(framebuffer.Colour);
            var depth = g.Renderbuffers.GetValueOrDefault(framebuffer.Depth);

            if (framebuffer.Colour != 0 && colour is not { Width: > 0 } || framebuffer.Depth != 0 && depth.Width == 0)
            {
                return 0x8CD6;
            }

            return colour != null && framebuffer.Depth != 0 && (colour.Width, colour.Height) != (depth.Width, depth.Height) ? 0x8CD9 : Gl.FRAMEBUFFER_COMPLETE;
        }

        [UnmanagedCallersOnly]
        private static void glInvalidateFramebuffer(uint target, int n, uint* parts)
        {
            FakeGl g = Called();
            g.Check(target == Gl.DRAW_FRAMEBUFFER, "framebuffer binding");
            g.Framebuffers.TryGetValue(g.DrawFramebuffer, out Framebuffer framebuffer);

            for (int i = 0; i < n; i++)
            {
                g.Check(framebuffer == null ? parts[i] is Gl.COLOR or Gl.DEPTH or Gl.STENCIL
                    : parts[i] == Gl.COLOR_ATTACHMENT0 || framebuffer.Depth != 0 && parts[i] == (framebuffer.Stencil == 0 ? Gl.DEPTH_ATTACHMENT : Gl.DEPTH_STENCIL_ATTACHMENT), "the framebuffer has no part", parts[i]);
            }

            if (g.Record) g.Add($"invalidate:fb{g.DrawFramebuffer} {string.Join(',', new ReadOnlySpan<uint>(parts, n).ToArray().Select(p => p.ToString("X")))}");
        }

        /// <summary>Each pixel says where it is in OpenGL's coordinates: x, y (two bytes) and the framebuffer.</summary>
        [UnmanagedCallersOnly]
        private static void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* into)
        {
            FakeGl g = Called();
            g.Check((format, type) == (Gl.RGBA, Gl.UNSIGNED_BYTE), "WebGL2 reads RGBA8 only");
            byte* p = (byte*)into;

            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++, p += 4)
                {
                    p[0] = (byte)(x + column);
                    p[1] = (byte)(y + row);
                    p[2] = (byte)((y + row) >> 8);
                    p[3] = (byte)g.ReadFramebuffer;
                }
            }

            if (g.Record) g.Add($"read:fb{g.ReadFramebuffer} {x},{y},{width},{height}");
        }

        // ---- buffers ----

        [UnmanagedCallersOnly]
        private static void glGenBuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Buffers[ids[i] = NewName(g.Buffers.Keys)] = new Buffer();
            }
        }

        [UnmanagedCallersOnly]
        private static void glDeleteBuffers(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                uint id = ids[i];

                if (id == 0)
                {
                    continue;
                }

                g.Check(g.Buffers.Remove(id), "buffer deleted twice", id);
                if (g.ArrayBuffer == id) g.ArrayBuffer = 0;
                if (g.ElementBuffer == id) g.ElementBuffer = 0;

                for (int a = 0; a < 16; a++)
                {
                    if (g.Attributes[a].Buffer == id) g.Attributes[a].Buffer = 0;
                }

                if (g.Record) g.Add($"delete buffer:{id}");
            }
        }

        [UnmanagedCallersOnly]
        private static void glBindBuffer(uint target, uint id)
        {
            FakeGl g = Called();

            if (g.Buffers.TryGetValue(id, out Buffer buffer))
            {
                if (buffer.Binding == 0) buffer.Binding = target;
                g.Check(buffer.Binding == target, "WebGL2: a buffer of indices is bound to nothing else");
            }
            else
            {
                g.Check(id == 0, "buffer does not exist", id);
            }

            if (target == Gl.ELEMENT_ARRAY_BUFFER)
            {
                g.Check(g.VertexArray != 0, "no vertex array object");
                g.ElementBuffer = id;
            }
            else
            {
                g.Check(target == Gl.ARRAY_BUFFER, "buffer binding", target);
                g.ArrayBuffer = id;
            }

            if (g.Record) g.Add($"{(target == Gl.ELEMENT_ARRAY_BUFFER ? "indices" : "vertices")}:{id}");
        }

        private Buffer Bound(uint target) => Buffers.GetValueOrDefault(target == Gl.ELEMENT_ARRAY_BUFFER ? ElementBuffer : ArrayBuffer);

        [UnmanagedCallersOnly]
        private static void glBufferData(uint target, nint size, void* data, uint usage)
        {
            FakeGl g = Called();
            Buffer buffer = g.Bound(target);
            g.Check(buffer != null && size > 0 && usage is Gl.STREAM_DRAW or Gl.STATIC_DRAW, "buffer storage");

            if (!g.Fails() && buffer != null)
            {
                // the same array for the same size, so that a frame allocates nothing
                if (buffer.Data?.Length != size) buffer.Data = new byte[size];
                buffer.Data.AsSpan().Clear(); // as WebGL2 does
                buffer.Storages++;
                if (data != null) new ReadOnlySpan<byte>(data, (int)size).CopyTo(buffer.Data);
            }

            if (g.Record) g.Add($"bufferdata:{(target == Gl.ELEMENT_ARRAY_BUFFER ? g.ElementBuffer : g.ArrayBuffer)}+{size}");
        }

        [UnmanagedCallersOnly]
        private static void glBufferSubData(uint target, nint offset, nint size, void* data)
        {
            FakeGl g = Called();
            Buffer buffer = g.Bound(target);
            bool good = buffer?.Data != null && offset >= 0 && offset + size <= buffer.Data.Length;
            g.Check(good, "a write outside of its buffer");
            if (good) new ReadOnlySpan<byte>(data, (int)size).CopyTo(buffer.Data.AsSpan((int)offset));
            if (g.Record) g.Add($"write:{(target == Gl.ELEMENT_ARRAY_BUFFER ? g.ElementBuffer : g.ArrayBuffer)}@{offset}+{size}");
        }

        [UnmanagedCallersOnly]
        private static void glGenVertexArrays(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.VertexArrays.Add(ids[i] = NewName(g.VertexArrays));
            }

            g.Check(g.VertexArrays.Count == 1, "more than one vertex array object");
        }

        [UnmanagedCallersOnly]
        private static void glDeleteVertexArrays(int n, uint* ids)
        {
            FakeGl g = Called();

            for (int i = 0; i < n; i++)
            {
                g.Check(ids[i] == 0 || g.VertexArrays.Remove(ids[i]), "vertex array object deleted twice");
            }
        }

        [UnmanagedCallersOnly]
        private static void glBindVertexArray(uint id)
        {
            FakeGl g = Called();
            g.Check(id == 0 || g.VertexArrays.Contains(id), "no such vertex array object");
            g.VertexArray = id;
        }

        [UnmanagedCallersOnly]
        private static void glEnableVertexAttribArray(uint index)
        {
            FakeGl g = Called();
            g.Attributes[index & 15].Enabled = true;
            if (g.Record) g.Add($"attribute:{index},on");
        }

        [UnmanagedCallersOnly]
        private static void glDisableVertexAttribArray(uint index)
        {
            FakeGl g = Called();
            g.Attributes[index & 15].Enabled = false;
            if (g.Record) g.Add($"attribute:{index},off");
        }

        [UnmanagedCallersOnly]
        private static void glVertexAttribDivisor(uint index, uint divisor)
        {
            FakeGl g = Called();
            g.Attributes[index & 15].Divisor = divisor;
            if (g.Record) g.Add($"divisor:{index}={divisor}");
        }

        [UnmanagedCallersOnly]
        private static void glVertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, nint offset)
        {
            FakeGl g = Called();
            g.Check(g.ArrayBuffer != 0 && normalized == 0 && offset >= 0 && stride is > 0 and <= 255, "WebGL2: a pointer needs a buffer and a stride of at most 255");
            ref Attribute a = ref g.Attributes[index & 15];
            (a.Size, a.Type, a.Stride, a.Offset, a.Buffer) = (size, type, stride, offset, g.ArrayBuffer);
            if (g.Record) g.Add($"pointer:{index},{a}");
        }

        // ---- programs ----

        [UnmanagedCallersOnly]
        private static uint glCreateShader(uint kind)
        {
            FakeGl g = Called();
            uint id = NewName(g.Shaders);
            g.Shaders.Add(id);

            return id;
        }

        private bool _refused;

        [UnmanagedCallersOnly]
        private static void glShaderSource(uint shader, int n, byte** text, int* length)
        {
            FakeGl g = Called();
            string source = Encoding.UTF8.GetString(text[0], length[0]);
            g.Check(n == 1 && source.StartsWith("#version 300 es\n"), "shader text");
            g._refused = g.RefusedShader != null && source.Contains(g.RefusedShader);
        }

        [UnmanagedCallersOnly]
        private static void glCompileShader(uint shader) => Called();

        [UnmanagedCallersOnly]
        private static void glGetShaderiv(uint shader, uint name, int* value) => *value = Called()._refused ? 0 : 1;

        [UnmanagedCallersOnly]
        private static void glGetShaderInfoLog(uint shader, int size, int* length, byte* log)
        {
            Called();
            *length = Encoding.UTF8.GetBytes("no good", new Span<byte>(log, size));
        }

        [UnmanagedCallersOnly]
        private static void glDeleteShader(uint shader)
        {
            FakeGl g = Called();
            g.Check(shader == 0 || g.Shaders.Remove(shader), "shader deleted twice");
        }

        [UnmanagedCallersOnly]
        private static uint glCreateProgram()
        {
            FakeGl g = Called();
            uint id = NewName(g.Programs.Keys);
            g.Programs[id] = new float[40];

            return id;
        }

        [UnmanagedCallersOnly]
        private static void glAttachShader(uint program, uint shader)
        {
            FakeGl g = Called();
            g.Check(g.Programs.ContainsKey(program) && g.Shaders.Contains(shader), "no such program or shader");
        }

        [UnmanagedCallersOnly]
        private static void glLinkProgram(uint program) => Called();

        [UnmanagedCallersOnly]
        private static void glGetProgramiv(uint program, uint name, int* value)
        {
            *value = Called().RefusesPrograms ? 0 : 1;
        }

        [UnmanagedCallersOnly]
        private static void glGetProgramInfoLog(uint program, int size, int* length, byte* log)
        {
            Called();
            *length = Encoding.UTF8.GetBytes("no match", new Span<byte>(log, size));
        }

        [UnmanagedCallersOnly]
        private static void glDeleteProgram(uint program)
        {
            FakeGl g = Called();
            g.Check(program == 0 || g.Programs.Remove(program), "program deleted twice");
        }

        [UnmanagedCallersOnly]
        private static void glUseProgram(uint program)
        {
            FakeGl g = Called();
            g.Check(program == 0 || g.Programs.ContainsKey(program), "no such program");
            g.Program = program;
            if (g.Record) g.Add($"program:{program}");
        }

        private static readonly string[] _uniformNames = { "type_Uniforms", "Art", "Hues", "Lights" };

        [UnmanagedCallersOnly]
        private static int glGetUniformLocation(uint program, byte* name)
        {
            FakeGl g = Called();
            string wanted = Marshal.PtrToStringUTF8((IntPtr)name);

            if (wanted == g.MissingUniform)
            {
                return -1;
            }

            int location = Array.IndexOf(_uniformNames, wanted);
            g.Check(location >= 0, "no such uniform");

            return location;
        }

        [UnmanagedCallersOnly]
        private static void glUniform1i(int location, int value)
        {
            FakeGl g = Called();
            g.Check(location is > 0 and < 4, "not a sampler");
            g.Units[$"{g.Program}.{_uniformNames[location & 3]}"] = value;
        }

        [UnmanagedCallersOnly]
        private static void glUniform4fv(int location, int count, float* values)
        {
            FakeGl g = Called();
            g.Check(location == 0 && count == 10, "not the uniforms");
            if (g.Programs.TryGetValue(g.Program, out float[] uniforms) && count == 10) new ReadOnlySpan<float>(values, 40).CopyTo(uniforms);
            if (g.Record) g.Add($"uniforms:{g.Program}");
        }

        // ---- draws ----

        [UnmanagedCallersOnly]
        private static void glDrawElements(uint mode, int count, uint type, nint offset)
        {
            FakeGl g = Called();
            g.Check(mode == Gl.TRIANGLES && type == Gl.UNSIGNED_SHORT, "draw");
            g.Drawn(count, offset, 0);
        }

        [UnmanagedCallersOnly]
        private static void glDrawElementsInstanced(uint mode, int count, uint type, nint offset, int instances)
        {
            FakeGl g = Called();
            g.Check(mode == Gl.TRIANGLES && type == Gl.UNSIGNED_SHORT && instances > 0, "draw");
            g.Drawn(count, offset, instances);
        }

        private void Drawn(int count, nint offset, int instances)
        {
            Buffer indices = Buffers.GetValueOrDefault(ElementBuffer);

            if (indices?.Data == null || offset + count * 2 > indices.Data.Length)
            {
                Check(false, "indices outside of their buffer");

                return;
            }

            Check(Programs.ContainsKey(Program), "a draw without a program");
            uint target = Framebuffers.TryGetValue(DrawFramebuffer, out Framebuffer framebuffer) ? framebuffer.Colour : 0;

            for (int unit = 0; unit < 3; unit++)
            {
                Check(target == 0 || BoundTextures[unit] != target, "a draw that samples its own target");
                Check(BoundSamplers[unit] != 0, "a texture without a sampler: its own filter needs mip levels");
            }

            ReadOnlySpan<ushort> values = MemoryMarshal.Cast<byte, ushort>(indices.Data.AsSpan((int)offset, count * 2));
            int last = 0;

            foreach (ushort index in values)
            {
                Check(index != 0xFFFF, "WebGL2: the index 65535 ends the strip");
                last = Math.Max(last, index);
            }

            foreach (ref readonly Attribute a in Attributes.AsSpan())
            {
                if (a.Enabled)
                {
                    long end = a.Offset + (long)a.Stride * (a.Divisor == 0 ? last : instances - 1) + a.Size * (a.Type == Gl.FLOAT ? 4 : 1);
                    Check(Buffers.TryGetValue(a.Buffer, out Buffer buffer) && end <= buffer.Data.Length, "an attribute outside of its buffer, or without one");
                    Check(a.Divisor == 0 || instances != 0, "an attribute per instance in a draw without instances");
                }
            }

            if (!Record)
            {
                return;
            }

            Add($"draw:{count}@{offset}{(instances == 0 ? "" : "x" + instances)}");
            Attribute position = Attributes[0];
            byte[] vertices = Buffers.GetValueOrDefault(position.Buffer)?.Data;
            var x = new float[vertices == null ? 0 : count];

            for (int i = 0; i < x.Length; i++)
            {
                int at = (int)position.Offset + values[i] * position.Stride;
                x[i] = at + 4 <= vertices.Length ? MemoryMarshal.Read<float>(vertices.AsSpan(at)) : float.NaN;
            }

            Draws.Add(new Draw
            {
                Call = Calls[^1], Framebuffer = DrawFramebuffer, Program = Program, ElementBuffer = ElementBuffer, Viewport = Viewport,
                Scissor = Enabled.Contains(Gl.SCISSOR_TEST) ? Scissor : null, Textures = BoundTextures[..3], Samplers = BoundSamplers[..3],
                Attributes = Attributes[..5], Uniforms = (float[])Programs.GetValueOrDefault(Program)?.Clone(), FrontFace = FrontFace,
                Mask = ColourMask, DepthTest = Enabled.Contains(Gl.DEPTH_TEST), DepthMask = DepthMask, Stencil = Enabled.Contains(Gl.STENCIL_TEST),
                Blending = Enabled.Contains(Gl.BLEND), Blend = (BlendFunc.Item1, BlendFunc.Item2, BlendFunc.Item3, BlendFunc.Item4, Equation),
                StencilValues = (Stencil.Function, Stencil.Reference, Stencil.Pass, StencilMask), X = x
            });
        }
    }
}
