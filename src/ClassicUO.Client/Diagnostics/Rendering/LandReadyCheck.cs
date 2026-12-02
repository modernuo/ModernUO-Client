#if CUO_DEVTOOLS
// TEMPORARY land_ready checker. Retire with the OFF path after default-on visual and cost acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Rendering.Diagnostics;

internal sealed class LandReadyCheck
{
    private static readonly LandReadyCheck Session = new(
        Environment.GetEnvironmentVariable("CUO_LAND_READY_CHECK") == "1", static text => Log.Warn(text));
    private readonly bool _on;
    private readonly Action<string> _log;
    private int _referencePending;
    private long _decisions, _lookups, _holds, _capReleases;
    private object _owner;
    private bool _pendingEpisode, _capExpired;
    private uint _pendingSince;
    internal long Mismatches { get; private set; }

    internal LandReadyCheck(bool on, Action<string> log) { _on = on; _log = log; }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Begin(Map map) => Session.BeginFrame();
    [Conditional("CUO_DEVTOOLS")]
    internal static void Lookup(World world, int x, int y, Chunk actual)
    {
        if (Session._on)
            Session.ObserveLookup(world.Map, x, y, actual,
                Map.Incremental || Replay.ReplayMapSchedule.IsActive && Replay.ReplayMapSchedule.For(world) != null);
    }
    [Conditional("CUO_DEVTOOLS")]
    internal static void Decision(bool enabled, int pending, bool held, uint frame, uint now, bool capRelease, object owner)
        => Session.ObserveDecision(enabled, pending, held, frame, now, capRelease, owner);

    internal void BeginFrame() { _referencePending = 0; }

    internal void ObserveLookup(Map map, int x, int y, Chunk actual, bool? queues = null)
    {
        if (!_on || !map.IsInMap(x, y)) return;
        // Read the resident slot independently of GetChunkForDraw's returned value and DrawPending counter.
        var resident = map.PeekChunkAt(x, y);
        ObserveResident(x, y, resident, actual, queues ?? Map.Incremental);
    }

    internal void ObserveResident(int x, int y, Chunk resident, Chunk actual, bool queues)
    {
        if (!_on) return;
        bool ready = resident != null && !resident.IsDestroyed && !resident.ArtPending;
        if (!ready && queues) _referencePending++;
        _lookups++;
        if (ready ? !ReferenceEquals(resident, actual) : actual != null)
            Mismatch($"lookup chunk={x},{y} resident={resident != null} ready={ready} returned={actual != null}");
    }

    internal void ObserveDecision(bool enabled, int pending, bool held, uint frame, uint now = 0, bool capRelease = false, object owner = null)
    {
        if (!_on) return;
        if (!ReferenceEquals(owner, _owner))
        {
            _owner = owner;
            _pendingEpisode = _capExpired = false;
        }
        bool referenceDemand = enabled && _referencePending != 0;
        bool expectedRelease = false;
        if (!referenceDemand) _pendingEpisode = _capExpired = false;
        else
        {
            if (!_pendingEpisode) { _pendingEpisode = true; _pendingSince = now; }
            // Independent shadow clock and literal budget, never trust the production expiry flag.
            if (!_capExpired && unchecked(now - _pendingSince) >= 250)
                _capExpired = expectedRelease = true;
        }
        _decisions++;
        if (held) _holds++;
        if (capRelease) _capReleases++;
        if (pending != _referencePending || held != (referenceDemand && !_capExpired) || capRelease != expectedRelease)
            Mismatch($"decision frame={frame} switch={enabled} pending={pending} referencePending={_referencePending} held={held} capRelease={capRelease} expectedRelease={expectedRelease}");
        if (capRelease || _decisions == 1 || (_decisions & 255) == 0)
            _log($"[land-ready-check] summary switch={enabled} frame={frame} decisions={_decisions} lookups={_lookups} holds={_holds} cap_releases={_capReleases} mismatches={Mismatches}");
    }

    private void Mismatch(string detail)
    {
        if (++Mismatches <= 32) _log("[land-ready-check] mismatch " + detail);
    }
}
#endif
