#if MUOC_DEVTOOLS
// Observes real submitted ranges/overrides before cleanup; MUOC_COT_GRADIENT_SHADER_CHECK.
// TEMPORARY: delete with the Gradient switch checker.
using System;
using System.Diagnostics;
namespace Uo.Render;
public sealed unsafe partial class WorldRenderer
{
    public Action<WorldRenderer> CotCheckSubmitted;
    public FrameUniforms CotCheckUniforms { get; private set; }
    public ReadOnlySpan<uint> CotCheckTranslucent => _trans.AsSpan(0, Math.Min(_transCount, Renderer.MaxTranslucent));
    public uint CotCheckDynamicFirst => _dynFirst;
    private bool[] _cotReadySlots;
    private long _cotAvailabilityFrame;

    public void CotCheckCaptureAvailability()
    {
        if (CotCheckSubmitted == null) return;
        _cotReadySlots ??= new bool[ChunkStore.MaxSlots];
        Chunks.CotCheckCaptureReady(_cotReadySlots);
        _cotAvailabilityFrame = Frame;
    }

    public bool CotCheckChunkReady(int x, int y)
    {
        if (_cotReadySlots == null || _cotAvailabilityFrame != Frame)
            throw new InvalidOperationException("CoT checker availability snapshot lost");
        // StageUploads may have made this slot Ready after the draw table was built.
        // Readiness is an input to submission, never inferred from the submitted ranges.
        return Chunks.TryGetReadySlot(x, y, out int slot) && _cotReadySlots[slot];
    }
    public SpriteInstance CotCheckInstance(uint gi, out bool forceShow)
    {
        SpriteInstance inst = Chunks.CpuInstanceAt(gi);
        uint ov = FindOverride(gi, (uint)(_ovTable.Length - 1), out bool found);
        forceShow = found && (ov >> 8 & OverrideEntry.ForceShow) != 0;
        if (found) inst.Alpha = (byte)OverrideAlpha(inst, ov);
        return inst;
    }

    private int _cotSubmittedChunks, _cotSubmittedInstances;
    private bool _cotSubmittedDraw;
    public byte CotCheckSubmissionMask(uint gi)
    {
        if (!_cotSubmittedDraw) return 0;
        ref readonly var instance = ref (gi >= _dynFirst && gi - _dynFirst < _dynCount
            ? ref _dynamic[gi - _dynFirst] : ref Chunks.CpuInstanceAt(gi));
        bool resident = (instance.Flags & SpriteInstance.FlagIndexed) != 0
            ? AnimPages != null && AnimPages.IsResident(instance.Page - Pack.AnimPageBase)
            : Pages.IsResident(instance.Page);
        if (!resident) return 0;
        bool opaque = CotSelectionCheck.Submitted(gi, _table.AsSpan(0, _cotSubmittedChunks), _cotSubmittedInstances);
        bool trans = CotCheckTranslucent.Contains(gi);
        return (byte)((opaque ? 1 : 0) | (trans ? 2 : 0));
    }
    private static class CotSubmissionCheck
    {
        [Conditional("MUOC_DEVTOOLS")]
        internal static void CaptureAvailability(WorldRenderer world) => world.CotCheckCaptureAvailability();

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Observe(WorldRenderer world, in Renderer.FrameInput frame, bool ok)
        {
            if (!ok || world.CotCheckSubmitted == null) return;
            world.CotCheckUniforms = frame.Uniforms;
            world._cotSubmittedChunks = frame.ChunkCount;
            world._cotSubmittedInstances = frame.Instances;
            world._cotSubmittedDraw = !frame.StreamOnly && !frame.Hold && !frame.Pages.ArtHeld;
            world.CotCheckSubmitted(world);
        }
    }
}
#endif
