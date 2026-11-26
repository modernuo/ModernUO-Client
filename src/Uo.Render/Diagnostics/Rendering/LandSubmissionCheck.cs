#if MUOC_DEVTOOLS
// Checks live GPU commands against the same frame's immutable reference; MUOC_LAND_CLIP_CHECK.
// TEMPORARY: delete with land_surface_clip after its default-on proving period.
using System.Diagnostics;
using System.Runtime.InteropServices;
using static SDL3.SDL;

namespace Uo.Render;

public sealed unsafe partial class Renderer
{
    internal static class LandSubmissionCheck
    {
        static readonly string Control = Environment.GetEnvironmentVariable("MUOC_LAND_CLIP_CHECK");
        internal static bool Enabled => On;
        static readonly bool On = Control == "every" || int.TryParse(Control, out int n) && n > 0;
        static readonly int Period = Control == "every" ? 1 : int.TryParse(Control, out int n) && n > 1 ? n : 300;
        static Dictionary<IntPtr, Policy> Policies;
        static LandSubmissionReference Reference;
        static Diagnostics.Rendering.LandFrameSnapshot Snapshot;
        static Policy _bound;
        static bool _active;
        static int _surfaceDraws, _colorDraws, _resources;
        static long _frames, _mismatches, _anchorUploadFrame = -1;
        static List<(uint Id, SpriteInstance Value)> Objects;
        internal readonly record struct Policy(IntPtr Vertex, IntPtr Fragment, SDL_GPUDepthStencilState Depth,
            SDL_GPUColorTargetBlendState Blend, bool Translucent, bool Effect, int LandPass);

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Pipeline(IntPtr handle, in SDL_GPUGraphicsPipelineCreateInfo info,
            in SDL_GPUColorTargetDescription color, bool translucent, bool effect, int landPass)
        {
            if (!On) return;
            (Policies ??= new())[handle] = new(info.vertex_shader, info.fragment_shader, info.depth_stencil_state,
                color.blend_state, translucent, effect, landPass);
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Begin(Renderer renderer, in FrameInput frame)
        {
            if (!On) return;
            _active = renderer._landClipFrame;
            _surfaceDraws = _colorDraws = 0;
            (Reference ??= new()).Begin(frame, renderer.MaxTranslucent, renderer.TransBase);
            (Snapshot ??= new()).Capture(in frame, renderer.MaxTranslucent);
            (Objects ??= new()).Clear();
            if (_active && frame.DynamicCount > 0 && _anchorUploadFrame != frame.Frame) Mismatch(frame, "missing anchor upload");
            for (int c = 0; c < frame.ChunkCount; c++)
            {
                int count = (c + 1 < frame.ChunkCount ? (int)frame.Table[c + 1].Prefix : frame.Instances) - (int)frame.Table[c].Prefix;
                for (int i = 0; i < count; i++)
                {
                    uint id = frame.Table[c].First + (uint)i;
                    var value = LandSurface.IsDynamic(id, frame.DynamicFirst, frame.DynamicCount)
                        ? frame.Dynamic[id - frame.DynamicFirst] : frame.Chunks.CpuInstanceAt(id);
                    if (!LandSurface.IsLand(value)) Objects.Add((id, value));
                }
            }
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Bound(Renderer renderer, IntPtr pipeline, in FrameInput frame, bool sampleSurface)
        {
            if (!On) return;
            if (Policies == null || !Policies.TryGetValue(pipeline, out _bound)) { Mismatch(frame, "unknown pipeline"); return; }
            _resources = 0;
            int stage = _active ? (int)renderer._landPass : 0;
            bool surface = stage == 2;
            IntPtr vs = _active ? surface ? renderer._vsLandSurface : renderer._vsLandClip
                : frame.Uniforms.DepthModel != 0 ? renderer._vsGeo : renderer._vs;
            IntPtr ps = _active ? surface ? renderer._psLandSurface : stage == 1 ? renderer._ps : renderer._psLandClip
                : frame.Uniforms.DepthModel != 0 ? renderer._psGeo : renderer._ps;
            var expectedCompare = _bound.Translucent && _bound.Effect ? SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL : SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS;
            if (_bound.Vertex != vs || _bound.Fragment != ps || _bound.LandPass != stage ||
                _bound.Depth.compare_op != expectedCompare || !_bound.Depth.enable_depth_test ||
                _bound.Depth.enable_depth_write == _bound.Translucent ||
                (_active && stage == 0 && (!sampleSurface || renderer._landSurface == IntPtr.Zero || renderer._landAnchorBuffer == IntPtr.Zero)))
                Mismatch(frame, $"pipeline stage={stage} shaders={_bound.Vertex}/{_bound.Fragment} expected={vs}/{ps} compare={_bound.Depth.compare_op}/{expectedCompare} write={_bound.Depth.enable_depth_write}/{!_bound.Translucent}");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Storage(Renderer renderer, in FrameInput frame, uint first, ReadOnlySpan<IntPtr> buffers)
        {
            if (!On) return;
            bool equal;
            if (first == 0)
            {
                _resources |= 1;
                equal = buffers.Length == 3 && buffers[0] == renderer.InstanceBuffer && buffers[1] == renderer._frameTableBuf && buffers[2] == renderer._pageTableBuf;
            }
            else
            {
                _resources |= 2;
                equal = first == 3 && buffers.Length == 1 && buffers[0] == renderer._landAnchorBuffer;
            }
            if (!equal) Mismatch(frame, $"storage first={first} count={buffers.Length} differs from frame bindings");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Samplers(Renderer renderer, in FrameInput frame, uint first, ReadOnlySpan<SDL_GPUTextureSamplerBinding> bindings)
        {
            if (!On) return;
            bool equal;
            if (first == 0)
            {
                _resources |= 4;
                equal = bindings.Length == 3 && bindings[0].texture == frame.Pages.Texture && bindings[1].texture == renderer._hueTex &&
                    bindings[2].texture == (frame.AnimPages?.Texture ?? renderer._dummyAnimTex) &&
                    bindings[0].sampler == (renderer.ForcePoint && !frame.LinearFilter ? renderer._samplerPoint : renderer._samplerLinear) &&
                    bindings[1].sampler == renderer._samplerHue && bindings[2].sampler == renderer._samplerHue;
            }
            else
            {
                _resources |= 8;
                equal = first == 3 && bindings.Length == 1 && bindings[0].texture == renderer._landSurface && bindings[0].sampler == renderer._samplerPoint;
            }
            if (!equal) Mismatch(frame, $"samplers first={first} count={bindings.Length} differs from frame bindings");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Uniforms(Renderer renderer, in FrameInput frame, uint dynamicFirst, uint pass, float cameraQ, uint dynamicCount)
        {
            if (!On) return;
            _resources |= 16;
            if (dynamicFirst != frame.DynamicFirst || pass != renderer._landPass || cameraQ != frame.Uniforms.CamPxY / 22f || dynamicCount != (uint)frame.DynamicCount)
                Mismatch(frame, $"land uniforms first={dynamicFirst}/{frame.DynamicFirst} pass={pass}/{renderer._landPass} camera={cameraQ}/{frame.Uniforms.CamPxY / 22f} count={dynamicCount}/{frame.DynamicCount}");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void AnchorUpload(Renderer renderer, in FrameInput frame, IntPtr buffer, uint size)
        {
            if (!On) return;
            _anchorUploadFrame = frame.Frame;
            if (buffer != renderer._landAnchorBuffer || size != (uint)frame.DynamicCount * 4)
                Mismatch(frame, $"anchor upload buffer={buffer}/{renderer._landAnchorBuffer} bytes={size}/{frame.DynamicCount * 4}");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Draw(Renderer renderer, in FrameInput frame, in FrameUniforms uniforms, uint vertexCount, uint count, uint firstVertex, uint firstInstance)
        {
            if (!On) return;
            string rangeError = LandSubmissionReference.NativeRangeDifference(vertexCount, firstVertex, firstInstance);
            if (rangeError != null) Mismatch(frame, rangeError);
            int stage = _active ? (int)renderer._landPass : 0;
            int expectedResources = _active ? stage == 0 ? 31 : 23 : 5;
            if (_resources != expectedResources) Mismatch(frame, $"resource bindings actual={_resources} expected={expectedResources}");
            if (stage == 2) { _surfaceDraws++; return; }
            if (stage == 1) { _colorDraws++; return; }
            InstanceBlend blend = Reference.NextBlend;
            if (!BlendMatches(_bound.Blend, _bound.Translucent, blend)) Mismatch(frame, $"blend actual={_bound.Blend.src_color_blendfactor}/{_bound.Blend.dst_color_blendfactor}/{_bound.Blend.color_blend_op} expected={blend}");
            string error = Reference.Draw(count, uniforms.Pass, uniforms.TransBase, _bound.Translucent, _bound.Effect);
            int transIndex = unchecked((int)(uniforms.TransBase - renderer.TransBase));
            uint id = uniforms.Pass == 0 ? frame.ChunkCount > 0 ? frame.Table[0].First : uint.MaxValue
                : transIndex >= 0 && transIndex < frame.TranslucentCount ? frame.Translucent[transIndex] : uint.MaxValue;
            if (error != null) Mismatch(frame, $"object={id} {error}");
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void End(Renderer renderer, in FrameInput frame)
        {
            if (!On) return;
            string snapshotError = Snapshot.Difference(in frame);
            Snapshot.Release();
            if (snapshotError != null) Mismatch(frame, snapshotError);
            string error = Reference.End();
            if (error != null) Mismatch(frame, error);
            if (_active && frame.Instances > 0 && frame.ChunkCount > 0 && (_surfaceDraws != 1 || _colorDraws < 1))
                Mismatch(frame, $"missing land commands surface={_surfaceDraws}/1 color={_colorDraws}/1+");
            foreach (var saved in Objects)
            {
                var actual = LandSurface.IsDynamic(saved.Id, frame.DynamicFirst, frame.DynamicCount)
                    ? frame.Dynamic[saved.Id - frame.DynamicFirst] : frame.Chunks.CpuInstanceAt(saved.Id);
                if (!MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in saved.Value, 1)).SequenceEqual(
                    MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in actual, 1))))
                {
                    Mismatch(frame, $"object={saved.Id} depth={actual.Depth}/{saved.Value.Depth} flags={actual.Flags}/{saved.Value.Flags} submitted bytes changed");
                    break;
                }
            }
            if (++_frames == 1 || _frames % Period == 0)
                Console.Error.WriteLine($"[land-clip-check] renderer=Gpu requested={frame.LandClip} active={_active} frames={_frames} objects={Objects.Count} commands={Reference.Ordinal} surface={_surfaceDraws} mismatches={_mismatches}");
        }

        internal static bool BlendMatches(SDL_GPUColorTargetBlendState actual, bool translucent, InstanceBlend blend)
        {
            if (!translucent) return !actual.enable_blend;
            var factors = blend switch
            {
                InstanceBlend.Multiply => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.ScreenLess => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.NormalHalf => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD),
                InstanceBlend.ShadowBlue => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR, SDL_GPUBlendOp.SDL_GPU_BLENDOP_REVERSE_SUBTRACT),
                _ => (SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE, SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA, SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD)
            };
            bool premultiplied = blend is InstanceBlend.Normal or InstanceBlend.NormalOrdered or InstanceBlend.Screen;
            return actual.enable_blend && actual.src_color_blendfactor == factors.Item1 && actual.dst_color_blendfactor == factors.Item2 &&
                actual.color_blend_op == factors.Item3 && actual.src_alpha_blendfactor == SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE &&
                actual.dst_alpha_blendfactor == (premultiplied ? SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA : SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO) &&
                actual.alpha_blend_op == SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD;
        }

        static void Mismatch(in FrameInput frame, string error)
        {
            if (++_mismatches <= 20)
                Console.Error.WriteLine($"[land-clip-check] frame={frame.Frame} requested={frame.LandClip} active={_active} path=Gpu ordinal={Reference?.Ordinal ?? 0} {error}");
        }
    }
}

// Independent old command walk; does not submit, sort, run extracts, or advance world state.
public sealed class LandSubmissionReference
{
    readonly List<(uint Count, uint Pass, uint Base, bool Translucent, bool Effect)> _commands = new();
    readonly List<InstanceBlend> _blends = new();
    public InstanceBlend NextBlend => Ordinal < _blends.Count ? _blends[Ordinal] : InstanceBlend.Normal;
    public int Ordinal { get; private set; }
    public void Begin(Renderer.FrameInput f, int maxTranslucent, uint transBase)
    {
        _commands.Clear();
        _blends.Clear();
        Ordinal = 0;
        if (f.ChunkCount > 0 && f.Instances > 0)
        {
            _commands.Add(((uint)f.Instances, 0, transBase, false, false));
            _blends.Add(InstanceBlend.Normal);
        }
        int trans = Math.Min(f.TranslucentCount, maxTranslucent);
        if (trans > 0 && f.TransRunCount == 0)
        {
            _commands.Add(((uint)trans, 1, transBase, true, false));
            _blends.Add(InstanceBlend.Normal);
        }
        else for (int r = 0; r < f.TransRunCount; r++)
        {
            var run = f.TransRuns[r];
            int count = Math.Min(run.Count, trans - run.Start);
            if (count > 0)
            {
                _commands.Add(((uint)count, 1, transBase + (uint)run.Start, true, run.Blend != InstanceBlend.Normal));
                _blends.Add(run.Blend);
            }
        }
    }
    public string Draw(uint count, uint pass, uint transBase, bool translucent, bool effect)
    {
        int ordinal = Ordinal++;
        var actual = (count, pass, transBase, translucent, effect);
        if (ordinal >= _commands.Count) return $"extra draw {actual}";
        var expected = _commands[ordinal];
        return actual == expected ? null : $"draw actual={actual} expected={expected}";
    }
    public static string NativeRangeDifference(uint vertices, uint firstVertex, uint firstInstance)
        => vertices == 6 && firstVertex == 0 && firstInstance == 0 ? null :
            $"native draw vertices={vertices}/6 firstVertex={firstVertex}/0 firstInstance={firstInstance}/0";

    public string End() => Ordinal == _commands.Count ? null : $"draw count actual={Ordinal} expected={_commands.Count}";
}
#endif
