#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClassicUO.Configuration;
using ClassicUO.Renderer;

namespace ClassicUO.DevTools;

internal sealed class TransitionTimeline
{
    private readonly TextWriter _writer;
    private long _present, _lastTicks = -1, _update, _gameplayUpdates, _lastGameplay = -1, _duplicates;
    internal TransitionTimeline(TextWriter writer)
    {
        _writer = writer;
        writer.WriteLine("present_sequence,monotonic_ticks,effective_renderer,saved_preference,world_generation,light_generation,present,held,loading,demand,missing,layer_old,layer_new,live_bytes,retiring_bytes,fitting_frames,not_before_ms,failure_count,candidate_width,candidate_height,candidate_generation,update_sequence,gameplay_updates,duplicate_gameplay_updates,monotonic_frequency,world_complete,demand_complete");
    }
    internal void Update() => _update++;
    internal void GameplayUpdate()
    {
        if (_lastGameplay == _update) _duplicates++;
        _lastGameplay = _update;
        _gameplayUpdates++;
    }
    internal void Present(long ticks, string renderer, string preference, long world, long light,
        bool shown, bool held, bool loading, int demand, int missing, int oldLayers, int newLayers,
        long live, long retiring, int fitting, long notBefore, int failures, int width, int height, long candidate, bool complete = true, bool demandComplete = true)
    {
        if (ticks < _lastTicks) throw new InvalidOperationException("Nonmonotonic presentation telemetry");
        _lastTicks = ticks;
        _writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{++_present},{ticks},{renderer},{Csv(preference)},{world},{light},{(shown ? 1 : 0)},{(held ? 1 : 0)},{(loading ? 1 : 0)},{demand},{missing},{oldLayers},{newLayers},{live},{retiring},{fitting},{notBefore},{failures},{width},{height},{candidate},{_update},{_gameplayUpdates},{_duplicates},{Stopwatch.Frequency},{(complete ? 1 : 0)},{(demandComplete ? 1 : 0)}"));
        _writer.Flush();
    }
    private static string Csv(string text) => "\"" + (text ?? "").Replace("\"", "\"\"") + "\"";
}

internal static class TransitionTelemetry
{
    private static readonly string PathName = Environment.GetEnvironmentVariable("CUO_TRANSITION_TELEMETRY");
    private static readonly string CaptureDirectory = Environment.GetEnvironmentVariable("CUO_TRANSITION_CAPTURE_DIR");
    private static readonly int CaptureLimit = int.TryParse(Environment.GetEnvironmentVariable("CUO_TRANSITION_CAPTURE_LIMIT"), out int limit) ? Math.Clamp(limit, 1, 600) : 600;
    private static TransitionTimeline _timeline;
    private static long _sequence, _pair;
    private static int _layers, _captures;
    private static long _worldGeneration, _lightGeneration;
    private static bool _shown, _held;
    private static bool _captureArmed;
    private static int _captureTail;
    private static (long Pair, bool Loading, bool Complete, int Version, long Candidate, string Renderer) _lastCapture;
    internal static void BeginTransition() { if (Enabled) { _captureArmed = true; _captureTail = 2; } }
    internal static bool Enabled => !string.IsNullOrWhiteSpace(PathName);

    private static TransitionTimeline Timeline
    {
        get
        {
            if (_timeline == null)
            {
                string full = Path.GetFullPath(PathName);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                _timeline = new TransitionTimeline(new StreamWriter(new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.Read)));
            }
            return _timeline;
        }
    }
    internal static void Update() { if (Enabled) Timeline.Update(); }
    internal static void GameplayUpdate() { if (Enabled) Timeline.GameplayUpdate(); }
    internal static void BeginDraw() { if (Enabled) { _shown = false; _held = false; } }
    internal static void WorldLight(RenderTargets targets, bool complete, bool held)
    {
        if (!Enabled) return;
        _shown = !held;
        _held = held;
        if (_shown) _worldGeneration = _lightGeneration = ++_pair;
        else if (!targets.HasCompleteWorld) _worldGeneration = _lightGeneration = 0;
    }
    internal static void Composed(RenderTargets targets, Microsoft.Xna.Framework.Graphics.GraphicsDevice device)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(CaptureDirectory) || _captures >= CaptureLimit || !_captureArmed || Client.Game.UO.World?.InGame != true) return;
        bool active = Client.Game.ArtRetryActive || (Client.Game.Scene is ClassicUO.Game.Scenes.GameScene scene && scene.DiagnosticArtCompatibilityActive) || targets.WorldLoading;
        if (!active && _captureTail-- <= 0) return;
        var state = (_pair, targets.WorldLoading, targets.HasCompleteWorld, targets.WorldTargetsVersion, targets.DiagnosticCandidateGeneration, Settings.GlobalSettings.WorldRenderer);
        if (_captures != 0 && state == _lastCapture) return;
        _lastCapture = state;
        Directory.CreateDirectory(CaptureDirectory);
        long id = _sequence + 1;
        Save(targets.WorldRenderTarget, "world");
        Save(targets.LightRenderTarget, "light");
        int width = device.PresentationParameters.BackBufferWidth, height = device.PresentationParameters.BackBufferHeight;
        if (width > 0 && height > 0)
        {
            var colors = new Microsoft.Xna.Framework.Color[checked(width * height)];
            device.GetBackBufferData(colors);
            using var screen = new Microsoft.Xna.Framework.Graphics.Texture2D(device, width, height);
            screen.SetData(colors);
            TextureUploads.Changed();
            using var stream = new FileStream(Path.Combine(CaptureDirectory, $"{id:D6}-screen.png"), FileMode.CreateNew);
            screen.SaveAsPng(stream, width, height);
        }
        _captures++;
        void Save(Microsoft.Xna.Framework.Graphics.RenderTarget2D target, string kind)
        {
            if (target == null || target.IsDisposed) return;
            using var stream = new FileStream(Path.Combine(CaptureDirectory, $"{id:D6}-{kind}.png"), FileMode.CreateNew);
            target.SaveAsPng(stream, target.Width, target.Height);
        }
    }
    internal static void Presented(GameController game, RenderTargets targets)
    {
        if (!Enabled) return;
        var pages = game.DiagnosticGpuWorld?.World?.Pages;
        var outcome = pages?.ArtOutcome ?? default;
        int layers = pages?.Layers ?? 0;
        bool loading = targets.WorldLoading || targets.WorldRenderTarget == null || targets.LightRenderTarget == null;
        Timeline.Present(Stopwatch.GetTimestamp(), Settings.GlobalSettings.WorldRenderer, Settings.GlobalSettings.WorldRendererSetting,
            targets.WorldRenderTarget != null ? _worldGeneration : 0, targets.LightRenderTarget != null ? _lightGeneration : 0,
            _shown && !loading, _held || (!_shown && !loading), loading,
            pages != null ? outcome.RequiredPages : game.ArtSurvey?.Demand.Count ?? 0, pages != null ? outcome.MissingPages : game.ArtSurvey?.Complete == false ? -1 : 0,
            _layers, layers, outcome.LiveBytes, pages?.RetiringBytes ?? 0, game.ArtRetry.FittingFrames,
            game.ArtRetry.NotBeforeMs, game.ArtRetry.FailureCount, targets.DiagnosticCandidateWidth, targets.DiagnosticCandidateHeight, targets.DiagnosticCandidateGeneration,
            targets.HasCompleteWorld, pages != null || game.ArtSurvey?.Complete != false);
        _layers = layers;
        _sequence++;
    }
}
#endif
