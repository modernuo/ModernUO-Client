#if CUO_DEVTOOLS
using System;
using System.Runtime.InteropServices;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Uo.Render;

namespace ClassicUO.Game.Scenes
{
    // A same-frame invariant: visibility metadata may change, submitted object bytes may not.
    // Does not replay extraction or consume RNG, queues or animation a second time.
    internal static class LandClipCheck
    {
        private static readonly string Env = Environment.GetEnvironmentVariable("CUO_LAND_CLIP_CHECK");
        internal static readonly bool Enabled = Env == "1" || Env == "every" || int.TryParse(Env, out int n) && n > 0;
        private static readonly int Period = Env == "every" ? 1 : int.TryParse(Env, out int n) && n > 1 ? n : 300;
        private static long _frames, _objects, _sprites, _mismatches, _cutObjects;
        private static ulong _gpuBefore;

        internal static void Configure()
        {
            LandClipVertex.Check = Enabled;
            LandClipVertex.Checked = ObserveVertices;
            Uo.Render.Renderer.LandFrameObserver = Enabled ? GpuFrame : null;
        }

        // Actual immutable frame-table/dynamic/baked/translucent/override inputs, immediately
        // before the added passes and after all GPU object submissions, in BOTH switch states.
        private static void GpuFrame(Uo.Render.Renderer.FrameInput frame, bool before)
        {
            ulong hash = HashFrame(frame);
            if (before) _gpuBefore = hash;
            else if (hash != _gpuBefore) Mismatch("Gpu frame order/key/override/blend inputs mutated by land/object passes");
        }

        internal static ulong HashFrame(Uo.Render.Renderer.FrameInput frame)
        {
            ulong h = 14695981039346656037UL;
            void Mix(ReadOnlySpan<byte> bytes) { foreach (byte b in bytes) h = (h ^ b) * 1099511628211UL; }
            Mix(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in frame.Uniforms, 1)));
            Mix(MemoryMarshal.AsBytes(frame.Table.AsSpan(0, frame.ChunkCount)));
            Mix(MemoryMarshal.AsBytes(frame.Dynamic.AsSpan(0, frame.DynamicCount)));
            Mix(MemoryMarshal.AsBytes(frame.Translucent.AsSpan(0, frame.TranslucentCount)));
            Mix(MemoryMarshal.AsBytes(frame.TransRuns.AsSpan(0, frame.TransRunCount)));
            Mix(MemoryMarshal.AsBytes(frame.Overrides.AsSpan()));
            for (int c = 0; c < frame.ChunkCount; c++)
            {
                int count = (c + 1 < frame.ChunkCount ? (int)frame.Table[c + 1].Prefix : frame.Instances) - (int)frame.Table[c].Prefix;
                for (int i = 0; i < count; i++)
                {
                    uint index = frame.Table[c].First + (uint)i;
                    if (LandSurface.IsDynamic(index, frame.DynamicFirst, frame.DynamicCount)) continue;
                    ref readonly var instance = ref frame.Chunks.CpuInstanceAt(index);
                    if (!LandSurface.IsLand(in instance)) Mix(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in instance, 1)));
                }
            }
            return h;
        }

        internal static void LegacyFrame(ulong before, ulong after)
        {
            if (Enabled && before != after) Mismatch("Legacy object list/depth/mesh inputs mutated by land pass");
        }

        private static void ObserveVertices(bool equal)
        {
            _sprites++;
            if (!equal) Mismatch("Legacy position/depth/UV/hue/normal changed");
        }

        internal static ulong Hash(ReadOnlySpan<SpriteInstance> instances)
        {
            ulong hash = 14695981039346656037UL;
            foreach (byte b in MemoryMarshal.AsBytes(instances)) hash = (hash ^ b) * 1099511628211UL;
            return hash;
        }

        internal static void Gpu(ulong before, ReadOnlySpan<SpriteInstance> after, bool active)
        {
            if (!Enabled) return;
            _objects++;
            _sprites += after.Length;
            if (active)
                foreach (ref readonly var instance in after)
                    if (instance.Mode != HueMode.Shadow) { _cutObjects++; break; }
            if (before != Hash(after)) Mismatch("Gpu submitted instance order/key/state changed");
        }

        internal static void Object(bool active, int count = 1)
        {
            if (!Enabled) return;
            _objects += count;
            if (active) _cutObjects += count;
        }

        private static void Mismatch(string reason)
        {
            _mismatches++;
            if (_mismatches <= 20) Log.Warn($"[land-clip-check] mismatch: {reason}");
        }

        internal static void Frame(bool gpu, bool active)
        {
            if (!Enabled) return;
            if (++_frames == 1 || _frames % Period == 0)
                Log.Info($"[land-clip-check] renderer={(gpu ? "Gpu" : "Legacy")} requested={LandSurfaceClip.Requested} active={active} frames={_frames} objects={_objects} sprites={_sprites} land_cut_objects={_cutObjects} mismatches={_mismatches} invariant=object-bytes-unchanged");
        }
    }
}
#endif
