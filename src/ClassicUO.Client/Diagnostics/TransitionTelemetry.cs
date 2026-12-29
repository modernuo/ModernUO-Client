#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClassicUO.Configuration;
using ClassicUO.Renderer;

namespace ClassicUO.DevTools;

// The epoch is assigned independently when each pass finishes, and follows the texture through
// candidate commit/rollback. Reporting a complete frame must never manufacture a matching pair.
internal sealed class TargetContentGenerations
{
    private sealed class Content { internal long Generation; }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Content> _content = new();
    private long _frame;
    internal void BeginFrame() => _frame++;
    internal void Produced(object target)
    {
        if (target != null) _content.GetOrCreateValue(target).Generation = _frame;
    }
    internal (long World, long Light) Observe(object world, object light) => (Read(world), Read(light));
    internal long Read(object target) => target != null && _content.TryGetValue(target, out var content) ? content.Generation : 0;
}

internal sealed class TransitionTimeline
{
    private readonly TextWriter _writer;
    private long _present, _lastTicks = -1, _update, _gameplayUpdates, _lastGameplay = -1, _duplicates;
    internal TransitionTimeline(TextWriter writer)
    {
        _writer = writer;
        writer.WriteLine("present_sequence,monotonic_ticks,effective_renderer,saved_preference,world_generation,light_generation,present,held,loading,demand,missing,layer_old,layer_new,live_bytes,retiring_bytes,fitting_frames,not_before_ms,failure_count,candidate_width,candidate_height,candidate_generation,update_sequence,gameplay_updates,duplicate_gameplay_updates,monotonic_frequency,world_complete,demand_complete,capture_status,capture_sequence,world_width,world_height,light_width,light_height,screen_width,screen_height,screen_sha256,light_layer");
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
        long live, long retiring, int fitting, long notBefore, int failures, int width, int height, long candidate, bool complete = true, bool demandComplete = true,
        string captureStatus = "off", long captureSequence = 0, int worldWidth = 0, int worldHeight = 0,
        int lightWidth = 0, int lightHeight = 0, int screenWidth = 0, int screenHeight = 0, string screenHash = "", bool lightLayer = true)
    {
        if (ticks < _lastTicks) throw new InvalidOperationException("Nonmonotonic presentation telemetry");
        _lastTicks = ticks;
        _writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{++_present},{ticks},{renderer},{Csv(preference)},{world},{light},{(shown ? 1 : 0)},{(held ? 1 : 0)},{(loading ? 1 : 0)},{demand},{missing},{oldLayers},{newLayers},{live},{retiring},{fitting},{notBefore},{failures},{width},{height},{candidate},{_update},{_gameplayUpdates},{_duplicates},{Stopwatch.Frequency},{(complete ? 1 : 0)},{(demandComplete ? 1 : 0)},{captureStatus},{captureSequence},{worldWidth},{worldHeight},{lightWidth},{lightHeight},{screenWidth},{screenHeight},{screenHash},{(lightLayer ? 1 : 0)}"));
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
    private static long _sequence;
    private static readonly TargetContentGenerations Generations = new();
    private static int _layers, _captures;
    private static bool _shown, _held, _complete;
    private static bool _captureArmed;
    private static int _captureTail;
    private static (long World, long Light, bool Loading, bool Complete, int Version, long Candidate, string Renderer, int Width, int Height, string ScreenHash, bool LightLayer) _lastCapture;
    private static string _captureStatus = "off", _screenHash = "";
    private static long _captureSequence, _lastCaptureSequence;
    private static int _screenWidth, _screenHeight;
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
    internal static void BeginDraw() { if (Enabled) { _shown = false; _held = false; _captureStatus = "off"; _captureSequence = 0; Generations.BeginFrame(); } }
    internal static void WorldProduced(RenderTargets targets)
    {
        if (Enabled) Generations.Produced(targets.WorldRenderTarget);
    }
    internal static void LightProduced(RenderTargets targets)
    {
        if (Enabled) Generations.Produced(targets.LightLayer);
    }
    internal static void WorldLight(RenderTargets targets, bool complete, bool held)
    {
        if (!Enabled) return;
        _shown = !held;
        _held = held;
        _complete = complete;
    }
    internal static string ScreenContentHash(ReadOnlySpan<Microsoft.Xna.Framework.Color> colors) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(colors)));

    internal static void Composed(RenderTargets targets, int screenWidth, int screenHeight)
    {
        if (!Enabled || Client.Game.UO.World?.InGame != true) return;
        // Fatal/no-previous arms need independently observed complete pixels before releasing them.
        if (!_captureArmed && targets.HasCompleteWorld) { _captureArmed = true; _captureTail = 3; }
        if (!_captureArmed) return;
        var pages = Client.Game.DiagnosticGpuWorld?.World?.Pages;
        bool active = pages?.RetiringBytes > 0 || (pages != null && pages.Layers != _layers) || Client.Game.ArtRetryActive || (Client.Game.Scene is ClassicUO.Game.Scenes.GameScene scene && scene.DiagnosticArtCompatibilityActive) || targets.WorldLoading;
        if (active) _captureTail = 2;
        else if (_captureTail-- <= 0) return;
        _captureStatus = "missing";
        if (string.IsNullOrWhiteSpace(CaptureDirectory)) return;
        _screenWidth = screenWidth;
        _screenHeight = screenHeight;
        if (_screenWidth <= 0 || _screenHeight <= 0) return;
        var colors = new Microsoft.Xna.Framework.Color[checked(_screenWidth * _screenHeight)];
        if (!Client.Game.Gfx.ReadPixels(null, new Microsoft.Xna.Framework.Rectangle(0, 0, _screenWidth, _screenHeight),
            System.Runtime.InteropServices.MemoryMarshal.AsBytes<Microsoft.Xna.Framework.Color>(colors))) return;
        _screenHash = ScreenContentHash(colors);
        var state = (Generations.Read(targets.WorldRenderTarget), Generations.Read(targets.LightLayer), targets.WorldLoading,
            targets.HasCompleteWorld, targets.WorldTargetsVersion, targets.DiagnosticCandidateGeneration, Settings.GlobalSettings.WorldRenderer, _screenWidth, _screenHeight, _screenHash, targets.HasLightLayer);
        // Only held target contents can reuse retained evidence. Every reference identifies the
        // original sequence and is checked against that row's generations, geometry and mode.
        if (_held && _captures != 0 && state == _lastCapture)
        {
            _captureStatus = "reused";
            _captureSequence = _lastCaptureSequence;
            return;
        }
        if (_captures >= CaptureLimit) { _captureStatus = "exhausted"; return; }
        Directory.CreateDirectory(CaptureDirectory);
        long id = _sequence + 1;
        if (!Save(targets.WorldRenderTarget, "world") || !Save(targets.LightLayer, "light")) return;
        int width = _screenWidth, height = _screenHeight;
        if (width > 0 && height > 0)
        {
            using var stream = new FileStream(Path.Combine(CaptureDirectory, $"{id:D6}-screen.png"), FileMode.CreateNew);
            ClassicUO.Graphics.Images.SavePng(stream, width, height, System.Runtime.InteropServices.MemoryMarshal.AsBytes<Microsoft.Xna.Framework.Color>(colors));
        }
        _captures++;
        _captureStatus = "captured";
        _captureSequence = _lastCaptureSequence = id;
        _lastCapture = state;
        bool Save(ClassicUO.Graphics.GfxTarget target, string kind)
        {
            if (target == null || target.IsDisposed) return true;
            return ClassicUO.Graphics.Images.SaveTarget(Client.Game.Gfx, Path.Combine(CaptureDirectory, $"{id:D6}-{kind}.png"), target, FileMode.CreateNew);
        }
    }
    internal static void Presented(GameController game, RenderTargets targets)
    {
        if (!Enabled) return;
        var pages = game.DiagnosticGpuWorld?.World?.Pages;
        var outcome = pages?.ArtOutcome ?? default;
        int layers = pages?.Layers ?? 0;
        bool loading = targets.WorldLoading || targets.WorldRenderTarget == null || targets.LightRenderTarget == null;
        var generations = Generations.Observe(targets.WorldRenderTarget, targets.LightLayer);
        Timeline.Present(Stopwatch.GetTimestamp(), Settings.GlobalSettings.WorldRenderer, Settings.GlobalSettings.WorldRendererSetting,
            generations.World, generations.Light,
            _shown && !loading, _held || (!_shown && !loading), loading,
            pages != null ? outcome.RequiredPages : game.ArtSurvey?.Demand.Count ?? 0, pages != null ? outcome.MissingPages : game.ArtSurvey?.Complete == false ? -1 : 0,
            _layers, layers, outcome.LiveBytes, pages?.RetiringBytes ?? 0, game.ArtRetry.FittingFrames,
            game.ArtRetry.NotBeforeMs, game.ArtRetry.FailureCount, targets.DiagnosticCandidateWidth, targets.DiagnosticCandidateHeight, targets.DiagnosticCandidateGeneration,
            targets.HasCompleteWorld && (_held || _complete), pages != null || game.ArtSurvey?.Complete != false,
            _captureStatus, _captureSequence, targets.WorldRenderTarget?.Width ?? 0, targets.WorldRenderTarget?.Height ?? 0,
            targets.LightLayer?.Width ?? 0, targets.LightLayer?.Height ?? 0, _screenWidth, _screenHeight, _screenHash, targets.HasLightLayer);
        _layers = layers;
        _sequence++;
    }
}
#endif
