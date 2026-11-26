#if MUOC_DEVTOOLS
// Independent submitted-chunk/dynamic demand and mapping/allowance checker: MUOC_GPU_ART_STARVATION_CHECK=1.
// TEMPORARY: retire with gpu_art_starvation after its default-on proving period.
using System.Diagnostics;

namespace Uo.Render.Diagnostics
{
    internal static class ArtStarvationCheck
    {
        static readonly bool On = Environment.GetEnvironmentVariable("MUOC_GPU_ART_STARVATION_CHECK") == "1";
        static PageResidency _owner;
        static ArtDemand _reference;
        static long _frames, _mismatches, _ownerId, _lastFrame, _lastBytes;
        static int _lastRequired, _lastReference;
        static bool _lastOn;

        static void BeginOwner(PageResidency pages)
        {
            if (ReferenceEquals(_owner, pages)) return;
            Flush(_owner, "owner-change");
            _owner = pages;
            _reference = new ArtDemand(pages.LogicalCount);
            _ownerId++;
            _frames = _mismatches = 0;
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Flush(PageResidency pages, string reason = "dispose")
        {
            if (pages == null || !ReferenceEquals(_owner, pages)) return;
            // An owner without observations has no coverage; never manufacture a zero-error pass.
            if (_frames > 0) Summary(true, reason);
            _owner = null;
            _reference = null;
            _frames = _mismatches = 0;
        }

        static void Summary(bool final, string reason)
            => Console.Error.WriteLine($"[art-starvation-check] on={_lastOn} frames={_frames} mismatches={_mismatches} frame={_lastFrame} " +
                $"required={_lastRequired}/{_lastReference} bytes={_lastBytes} owner={_ownerId} observations={_frames} final={final} reason={reason}");

        [Conditional("MUOC_DEVTOOLS")]
        internal static void Observe(PageResidency pages, ChunkStore chunks, ReadOnlySpan<ChunkDraw> draws,
            ReadOnlySpan<SpriteInstance> dynamic, long frame)
        {
            if (!On) return;
            BeginOwner(pages);
            _reference.BeginFrame();
            chunks.CheckDrawPages(draws, _reference);
            foreach (ref readonly var sprite in dynamic)
                if ((sprite.Flags & SpriteInstance.FlagIndexed) == 0) _reference.Touch(sprite.Page);
            int mismatch = _reference.Count != pages.Demand.Count ? 1 : 0;
            if (!pages.CheckAllMappings()) mismatch++;
            foreach (int page in _reference.Pages)
            {
                if (!pages.Demand.Pages.Contains(page) || !pages.CheckMapping(page, frame))
                {
                    mismatch++;
                    if (_mismatches + mismatch < 30)
                        Console.Error.WriteLine($"[art-starvation-check] frame={frame} page={page} layer={pages.Table[page]} required={pages.Demand.Count} reference={_reference.Count}");
                }
            }
            var a = pages.ReferenceAllowance ?? pages.Allowance;
            if (a != null)
            {
                var plan = a.Plan(_reference.Count, pages.Layers, pages.RetiringBytes);
                long bytes = checked((long)_reference.Count * pages.ChainBytes);
                bool fits = _reference.Count <= a.MaxLayers;
                bool peakFits = pages.VramBytes + pages.RetiringBytes + bytes <= a.PeakBytes;
                if (_reference.Count > pages.Layers && (plan.Reason == ArtFallbackReason.None) != (fits && peakFits)) mismatch++;
                if (plan.Reason == ArtFallbackReason.None && plan.TargetLayers > pages.Layers && (long)plan.TargetLayers * pages.ChainBytes > a.SteadyBytes) mismatch++;
            }
            _lastOn = pages.Allowance != null;
            _lastFrame = frame;
            _lastRequired = pages.Demand.Count;
            _lastReference = _reference.Count;
            _lastBytes = pages.Demand.Count * pages.ChainBytes;
            _mismatches += mismatch;
            if (++_frames % 300 == 0 || mismatch != 0 && _mismatches < 30)
                Summary(false, "periodic");
        }
    }
}

namespace Uo.Render
{
    public sealed unsafe partial class PageResidency
    {
        internal bool CheckAllMappings()
        {
            int resident = 0;
            for (int layer = 0; layer < Layers; layer++)
            {
                int page = _logicalOf[layer];
                if (page < 0) continue;
                resident++;
                if (page >= LogicalCount || _layerOf[page] != layer || Table[page] != (uint)layer) return false;
            }
            return resident == ResidentCount;
        }

        internal bool CheckMapping(int page, long frame)
        {
            int layer = _layerOf[page];
            return layer < 0 ? Table[page] == uint.MaxValue : layer < Layers && Table[page] == (uint)layer
                && _logicalOf[layer] == page && _layerUsed[layer] == frame;
        }
    }
}
#endif
