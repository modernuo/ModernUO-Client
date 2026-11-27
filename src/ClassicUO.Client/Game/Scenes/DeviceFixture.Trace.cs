// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal static partial class DeviceFixture
{
    private static readonly string TracePath = Environment.GetEnvironmentVariable("CUO_DEVICE_PARITY_TRACE");
    private static StreamWriter _trace;
    private static int[] _traceBodies, _traceShadows, _traceMesh;
    private static uint[] _traceBodyKey, _traceShadowKey;
    private static SpriteInstance[] _traceBodyInstance;
    private static int[] _traceBodySource;
    private static bool[] _traceInTable, _traceIntersects;
    private static int _traceCaptured, _traceCopied, _traceLegacyOffsetX, _traceLegacyOffsetY;
    private static long _traceFrame;
    private static string _traceRenderer;
    private static readonly LegacyTraceCapture TraceCapture = new();

    internal static bool InstrumentLegacyTraversal => Counting || _traceRenderer == "legacy";

    internal static void RouteEffects(List<GameObject> effects, List<GameObject> transparent)
    {
        if (!Active || _routing) return;
        foreach (var effect in Effects)
        {
            var source = _transparentEffect ? effects : transparent;
            var target = _transparentEffect ? transparent : effects;
            if (source.Remove(effect)) target.Add(effect);
        }
    }

    internal static void BeginTrace(string renderer, long frame)
    {
        if (!Active || _routing || _name == "baked33" || string.IsNullOrWhiteSpace(TracePath)) return;
        if (Environment.TickCount64 >= _expires)
        {
            Clear();
            throw new TimeoutException("Device parity fixture exceeded 180 seconds");
        }
        if (_trace == null)
        {
            string path = Path.GetFullPath(TracePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            _trace = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            _trace.WriteLine("case,renderer,frame,monotonic_ticks,index,x,y,z,priority,depth,hue,alpha,mesh,drawn_frame,dynamic_bodies,dynamic_shadows,mesh_bodies,baked_matches,baked_hidden,submitted,alive,effects_list,body_key,shadow_key,camera_key,body_window,shadow_window,in_draw_table,intersects_view");
        }
        if ((_traceBodies?.Length ?? 0) < Bodies.Count)
        {
            _traceBodies = new int[Bodies.Count];
            _traceShadows = new int[Bodies.Count];
            _traceMesh = new int[Bodies.Count];
            _traceBodyKey = new uint[Bodies.Count];
            _traceShadowKey = new uint[Bodies.Count];
            _traceBodyInstance = new SpriteInstance[Bodies.Count];
            _traceBodySource = new int[Bodies.Count];
            _traceInTable = new bool[Bodies.Count];
            _traceIntersects = new bool[Bodies.Count];
        }
        Array.Clear(_traceBodies);
        Array.Clear(_traceShadows);
        Array.Clear(_traceMesh);
        Array.Clear(_traceBodyKey);
        Array.Clear(_traceShadowKey);
        Array.Clear(_traceBodyInstance);
        Array.Clear(_traceBodySource);
        Array.Clear(_traceInTable);
        Array.Clear(_traceIntersects);
        _traceFrame = frame;
        _traceRenderer = renderer;
    }

    internal static void BeginLegacyTrace(long frame, int offsetX, int offsetY)
    {
        BeginTrace("legacy", frame);
        _traceLegacyOffsetX = offsetX; _traceLegacyOffsetY = offsetY;
    }

    internal static void GpuTraceLimits(int captured, int copied) { _traceCaptured = captured; _traceCopied = copied; }

    internal static void RecordGpuObject(GameObject obj, ReadOnlySpan<SpriteInstance> instances, int start)
    {
        if (_traceRenderer != "gpu") return;
        int index = Bodies.IndexOf(obj);
        if (index < 0) return;
        for (int k = 0; k < instances.Length; k++)
        {
            ref readonly var instance = ref instances[k];
            if (instance.Mode == HueMode.Shadow) { _traceShadows[index]++; _traceShadowKey[index] = instance.Depth; }
            else
            {
                _traceBodies[index]++; _traceBodyKey[index] = instance.Depth;
                _traceBodyInstance[index] = instance; _traceBodySource[index] = start + k;
            }
        }
    }

    internal static void BeginLegacyObject(UltimaBatcher2D batcher, GameObject obj)
    {
        if (_traceRenderer != "legacy") return;
        int index = Bodies.IndexOf(obj);
        if (index < 0) return;
        if (ReferenceEquals(batcher.Capture, TraceCapture)) throw new InvalidOperationException("Nested parity sprite capture");
        TraceCapture.Index = index;
        TraceCapture.Previous = batcher.Capture;
        batcher.Capture = TraceCapture;
    }

    internal static void EndLegacyObject(UltimaBatcher2D batcher)
    {
        if (!ReferenceEquals(batcher.Capture, TraceCapture)) return;
        batcher.Capture = TraceCapture.Previous;
        TraceCapture.Previous = null;
    }

    internal static void RecordLegacyMesh(MeshLayer layer)
    {
        if (_traceRenderer != "legacy") return;
        for (int i = 0; i < Bodies.Count; i++)
        {
            var body = Bodies[i];
            if (!body.InChunkMesh || body.MeshSpriteIndex < 0 || !ReferenceEquals(body.TileChunk?.Mesh.Statics, layer)) continue;
            foreach (short vertex in layer.VisibleIndices)
            {
                if ((ushort)vertex != (ushort)(body.MeshSpriteIndex * 4)) continue;
                _traceMesh[i]++;
                ref readonly var quad = ref layer.Vertices[body.MeshSpriteIndex];
                float x = Math.Min(Math.Min(quad.Position0.X, quad.Position1.X), Math.Min(quad.Position2.X, quad.Position3.X));
                float y = Math.Min(Math.Min(quad.Position0.Y, quad.Position1.Y), Math.Min(quad.Position2.Y, quad.Position3.Y));
                float w = Math.Max(Math.Max(quad.Position0.X, quad.Position1.X), Math.Max(quad.Position2.X, quad.Position3.X)) - x;
                float h = Math.Max(Math.Max(quad.Position0.Y, quad.Position1.Y), Math.Max(quad.Position2.Y, quad.Position3.Y)) - y;
                _traceIntersects[i] |= LegacyIntersects(x - _traceLegacyOffsetX, y - _traceLegacyOffsetY, w, h);
                _traceInTable[i] = true;
                // Each quad repeats two vertices. One submitted quad is one body.
                break;
            }
        }
    }

    internal static void RecordGpuSubmission(WorldRenderer world, bool submitted)
    {
        if (_traceRenderer != "gpu") return;
        Span<int> locals = stackalloc int[8];
        for (int i = 0; i < Bodies.Count; i++)
        {
            var body = (Static)Bodies[i];
            int count = world.Chunks.FindObject(body.X, body.Y, true, body.Z, body.OriginalGraphic, out int slot, locals);
            int matches = 0, hidden = 0;
            if (count > 0)
            {
                int ordinal = 0;
                for (var previous = body.TPrevious; previous != null; previous = previous.TPrevious)
                    if (previous is Static st && st.OriginalGraphic == body.OriginalGraphic && st.Z == body.Z) ordinal++;
                if (ordinal < count)
                {
                    uint gi = (uint)(world.Chunks.FirstInstance(slot) + locals[ordinal]);
                    // Upload staging can make a chunk searchable after this frame's draw table was built.
                    // Count only the baked copy that the submitted table actually addresses.
                    _traceInTable[i] = world.DeviceBakedInstanceVisible(gi);
                    matches = _traceInTable[i] ? 1 : 0;
                    uint value = world.DeviceOverride(gi, out bool found);
                    hidden = matches != 0 && found && (value >> 8 & OverrideEntry.Hidden) != 0 ? 1 : 0;
                    if (_traceBodies[i] == 0) _traceBodyKey[i] = world.Chunks.CpuInstanceAt(gi).Depth;
                    _traceIntersects[i] = world.DeviceIntersectsView(world.Chunks.CpuInstanceAt(gi));
                }
            }
            if (_traceBodies[i] != 0)
            {
                _traceInTable[i] = _traceBodySource[i] >= _traceCaptured - _traceCopied;
                _traceIntersects[i] = world.DeviceIntersectsView(_traceBodyInstance[i]);
            }
            TraceRow(i, matches, hidden, submitted, world.DeviceCameraKey);
        }
        _trace.Flush();
        CloseTraceFrame();
    }

    internal static void EndLegacyTrace()
    {
        if (_traceRenderer != "legacy") return;
        for (int i = 0; i < Bodies.Count; i++) TraceRow(i, 0, 0, true, 0);
        _trace.Flush();
        CloseTraceFrame();
    }

    private static void TraceRow(int i, int matches, int hidden, bool submitted, uint camera)
    {
        var body = Bodies[i];
        _trace.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{_name},{_traceRenderer},{_traceFrame},{Stopwatch.GetTimestamp()},{i},{body.X},{body.Y},{body.Z},{body.PriorityZ},{body.CalculateDepthZ():R},{body.Hue},{body.AlphaHue},{(body.InChunkMesh ? 1 : 0)},{body.DrawnFrame},{_traceBodies[i]},{_traceShadows[i]},{_traceMesh[i]},{matches},{hidden},{(submitted ? 1 : 0)},{(_world.Player?.IsDead == false ? 1 : 0)},{(_transparentEffect ? "transparent" : "opaque")},{_traceBodyKey[i]},{_traceShadowKey[i]},{camera},{Math.Clamp(.5f - unchecked((int)(_traceBodyKey[i] - camera)) * Uo.Render.Renderer.DepthScale, 0f, 1f):R},{Math.Clamp(.5f - unchecked((int)(_traceShadowKey[i] - camera)) * Uo.Render.Renderer.DepthScale, 0f, 1f):R},{(_traceInTable[i] ? 1 : 0)},{(_traceIntersects[i] ? 1 : 0)}"));
    }

    private static void CloseTraceFrame() => _traceRenderer = null;

    private static bool LegacyIntersects(float x, float y, float width, float height)
    {
        var camera = Client.Game.GetScene<GameScene>()?.Camera;
        if (camera == null) return false;
        Point a = camera.ScreenToWorld(Point.Zero), b = camera.ScreenToWorld(new Point(camera.Bounds.Width, camera.Bounds.Height));
        return x < b.X && x + width > a.X && y < b.Y && y + height > a.Y;
    }

    private sealed class LegacyTraceCapture : ISpriteCapture
    {
        internal int Index;
        internal ISpriteCapture Previous;
        private void Record(SpriteCaptureMode mode, Vector2 position, Rectangle source)
        {
            if (mode == SpriteCaptureMode.Shadow) _traceShadows[Index]++;
            else
            {
                _traceBodies[Index]++;
                _traceIntersects[Index] |= LegacyIntersects(position.X, position.Y, source.Width, source.Height);
                _traceInTable[Index] = true;
            }
        }
        public bool Draw(Texture2D texture, Vector2 position, Rectangle source, Vector3 hue, bool flip, bool scaled, float depth, SpriteCaptureMode mode)
        {
            Record(mode, position, source);
            return Previous?.Draw(texture, position, source, hue, flip, scaled, depth, mode) ?? false;
        }
        public bool DrawRotated(Texture2D texture, Vector2 position, Rectangle source, Vector3 hue, float rotation, float depth)
        {
            Record(SpriteCaptureMode.Normal, position, source);
            return Previous?.DrawRotated(texture, position, source, hue, rotation, depth) ?? false;
        }
        public bool DrawSitted(Texture2D texture, Vector2 position, Rectangle source, Vector3 mod, Vector3 hue, bool flip, float depth)
        {
            Record(SpriteCaptureMode.Normal, position, source);
            return Previous?.DrawSitted(texture, position, source, mod, hue, flip, depth) ?? false;
        }
    }
}
#endif
