using System;
using ClassicUO.Configuration;
using Uo.Render;

namespace ClassicUO.Game.Scenes;

internal static class GpuDepthKey
{
    internal static bool Collect
    {
        get
        {
#if CUO_DEVTOOLS
            return On || Uo.Render.Diagnostics.TieOrderCheck.Enabled;
#else
            return On;
#endif
        }
    }
    [ThreadStatic] private static bool? _frameConfigured;
    [ThreadStatic] private static bool? _frameOn;
    [ThreadStatic] private static bool _modelRefused;
    internal static bool ModelRefused => _modelRefused;
    internal static bool Configured => _frameConfigured ?? Settings.GlobalSettings?.GpuTieOrderExplicit == true;
    // Geometric and land-surface models have independent per-pixel projections. Admission is explicit until their
    // winner-history contract is implemented; never decode a primary-only instance as a packed key in those models.
    internal static bool On => _frameOn ?? (Configured && !DepthModel.On && !LandSurfaceClip.Requested);
    internal static FrameScope Frame(bool landRequested, WorldRenderer world = null) => new(landRequested, world);
    internal readonly struct FrameScope : IDisposable
    {
        private readonly bool? _previousConfigured, _previousOn;
        private readonly bool _previousModelRefused;
        internal FrameScope(bool landRequested, WorldRenderer world)
        {
            _previousConfigured = _frameConfigured;
            _previousOn = _frameOn;
            _previousModelRefused = _modelRefused;
            bool configured = Settings.GlobalSettings?.GpuTieOrderExplicit == true;
            _frameConfigured = configured;
            bool requested = configured && !DepthModel.On && !landRequested;
            _modelRefused = configured && !requested;
            bool checker = false;
#if CUO_DEVTOOLS
            checker = Uo.Render.Diagnostics.TieOrderCheck.Enabled;
#endif
            _frameOn = world == null ? requested : world.PrepareTieMetadata(requested, checker);
        }
        public void Dispose()
        {
            _frameConfigured = _previousConfigured;
            _frameOn = _previousOn;
            _modelRefused = _previousModelRefused;
        }
    }
    internal static uint FromD(int d, int x, int rank) => TieDepth.Encode(d, x, rank, On);
    internal static int Primary(uint key) => TieDepth.Primary(key, On);
    internal static uint Shadow(uint key) => TieDepth.Shadow(key, On);
    internal static uint Promote(uint key) => TieDepth.Promote(key, On);
    internal static uint Camera(float tileSum) => TieDepth.Camera(tileSum, On);
    internal static float Window(uint key, uint camera)
    {
        if (On) return TieDepth.TryProject(Primary(key), Primary(camera), out float z) ? z : float.NaN;
        return Math.Clamp(.5f - unchecked((int)(key - camera)) * Uo.Render.Renderer.DepthScale, 0f, 1f);
    }
}
