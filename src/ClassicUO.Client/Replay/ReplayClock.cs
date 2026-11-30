// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ClassicUO.Renderer.Animations;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;
using Uo.Replay;

namespace ClassicUO.Replay;

public enum ReplayClockMode : byte { Capture, Replay }

internal sealed class ReplayClock : IDisposable
{
    public const ushort InventoryVersion = 1;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly uint _previousTicks = Time.Ticks, _previousFrame = Time.Frame;
    private readonly float _previousDelta = Time.Delta;
    private readonly long _previousAtlas = AtlasPageClock.NowMs;
    private ulong _lastUpdateUs, _lastDeltaUs, _drawElapsedUs;
    private bool _disposed;
    public static ReplayClock Active { get; private set; }
    public ReplayClockMode Mode { get; }
    public ulong TimeUs { get; private set; }
    public ulong UpdateCount { get; private set; }
    public ulong DrawCount { get; private set; }
    public ulong SkippedDrawCount { get; private set; }
    public ulong LastDrawUs { get; private set; }
    public ReplaySchedule LastSchedule { get; private set; }

    internal static void BeforeClientUpdate(GameTime time)
    {
        if (Active is not { } clock) return;
        if (clock.Mode != ReplayClockMode.Capture)
            throw new InvalidOperationException("Replay updates must use the recorded schedule");
        if (Network.Harness.NetHarness.On)
            throw new InvalidOperationException("A recording clock cannot share the live network-harness clock");
        ulong now = Microseconds(time.TotalGameTime), elapsed = Microseconds(time.ElapsedGameTime);
        ReplayAdmission.Require(now >= clock._lastUpdateUs, "capture update time regression");
        clock.Schedule(ReplayEventKind.Update, new(now, now - clock._lastUpdateUs, clock.UpdateCount + 1,
            clock.DrawCount, elapsed, false));
        if (ReplayCaptureScope.On) ReplayCaptureScope.Boundary(ReplayEventKind.Update, clock.LastSchedule);
    }

    internal static void BeforeClientDraw(GameTime time, bool skipped = false)
    {
        if (Active is not { } clock) return;
        if (clock.Mode != ReplayClockMode.Capture)
            throw new InvalidOperationException("Replay draws must use the recorded schedule");
        ulong elapsed = Microseconds(time.ElapsedGameTime);
        clock.Schedule(ReplayEventKind.DrawBoundary, new(Microseconds(time.TotalGameTime), elapsed,
            clock.UpdateCount, clock.DrawCount + 1, elapsed, skipped));
        if (ReplayCaptureScope.On) ReplayCaptureScope.Boundary(ReplayEventKind.DrawBoundary, clock.LastSchedule);
    }

    internal static double SkippedDrawElapsedMilliseconds(GameTime time) =>
        Active is { } clock ? clock.LastSchedule.ElapsedUs / 1000.0 : time.ElapsedGameTime.TotalMilliseconds;

    private static ulong Microseconds(TimeSpan time)
    {
        ReplayAdmission.Require(time.Ticks >= 0, "negative callback time");
        return (ulong)(time.Ticks / 10);
    }

    // Calendar is logical UTC from the Unix epoch; it is never the installed machine's current date.
    public static ReplayClockDomain[] Inventory() => new[]
    {
        new ReplayClockDomain(0,"game",1,1000000,0),
        new ReplayClockDomain(1,"atlas-page-age",1,1000,0),
        new ReplayClockDomain(2,"gpu-policy",1,1000000,0),
        new ReplayClockDomain(3,"journal-calendar",1,1000000,0)
    };
    public ReplayClock(ReplayHeader header, ReplayClockMode mode)
    {
        ReplayAdmission.Require(Enum.IsDefined(mode) && header.Clocks != null && header.Clocks.SequenceEqual(Inventory()),
            "unregistered semantic clock domain, units or offset");
        if (Active != null || ReplayClockSource.Active || Uo.Render.ReplayRenderClock.Active)
            throw new InvalidOperationException("Only one recording clock may be active");
        Mode = mode;
        TimeUs = _lastUpdateUs = LastDrawUs = header.InitialTimeUs;
        ReplayClockSource.Install(); Active = this;
        try { Latch(TimeUs); Time.Delta = 0; Time.Frame = 0; }
        catch { Dispose(); throw; }
    }
    public void Latch(ulong timeUs)
    {
        RequireThread();
        ValidateTime(timeUs);
        TimeUs = timeUs;
        ReplayClockSource.Latch(timeUs);
        Time.Ticks = unchecked((uint)(timeUs / 1000));
        AtlasPageClock.NowMs = checked((long)(timeUs / 1000));
        Uo.Render.ReplayRenderClock.Latch(timeUs, _drawElapsedUs);
    }
    public void Schedule(ReplayEventKind kind, in ReplaySchedule schedule)
    {
        RequireThread();
        ValidateTime(schedule.TicksUs);
        ReplayAdmission.Require(kind is ReplayEventKind.Update or ReplayEventKind.DrawBoundary && schedule.TicksUs >= TimeUs,
            "schedule boundary/time");
        if (kind == ReplayEventKind.Update)
        {
            ReplayAdmission.Require(!schedule.Skipped && schedule.UpdateCount == UpdateCount + 1 && schedule.DrawCount == DrawCount &&
                schedule.DeltaUs == schedule.TicksUs - _lastUpdateUs && schedule.ElapsedUs <= schedule.DeltaUs, "update delta/count");
            Latch(schedule.TicksUs);
            Time.Delta = schedule.DeltaUs / 1000000f;
            _lastDeltaUs = schedule.DeltaUs;
            UpdateCount = schedule.UpdateCount;
            Time.Frame = unchecked((uint)UpdateCount);
            _lastUpdateUs = schedule.TicksUs;
        }
        else
        {
            // T1 carries draw elapsed independently, including zero elapsed on a draw-only frame.
            // Only an Update changes Time.Delta; replacing it here invents an unrecorded simulation step.
            ReplayAdmission.Require(schedule.UpdateCount == UpdateCount && schedule.DrawCount == DrawCount + 1 &&
                schedule.ElapsedUs <= schedule.DeltaUs, "draw elapsed/count");
            _drawElapsedUs = schedule.ElapsedUs;
            Latch(schedule.TicksUs);
            LastDrawUs = schedule.TicksUs; DrawCount = schedule.DrawCount;
            if (schedule.Skipped) SkippedDrawCount++;
        }
        LastSchedule = schedule;
    }
    private void ValidateTime(ulong timeUs)
    {
        // Validate every participating representation before publishing any part of the boundary.
        ulong calendarMaximum = (ulong)((DateTime.MaxValue.Ticks - DateTime.UnixEpoch.Ticks) / 10);
        UInt128 gpuTicks = (UInt128)timeUs * (ulong)Stopwatch.Frequency / 1000000;
        ReplayAdmission.Require(timeUs >= TimeUs && timeUs <= calendarMaximum && gpuTicks <= (UInt128)long.MaxValue,
            "semantic time regression/domain overflow");
    }
    private void RequireThread()
    {
        if (_disposed || Active != this) throw new ObjectDisposedException(nameof(ReplayClock));
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Replay clock requires the mutation thread");
    }
    internal void WriteReplayState(ReplayCanonicalBuffer bytes)
    {
        RequireThread();
        bytes.Value(TimeUs); bytes.Value(_lastUpdateUs); bytes.Value(_lastDeltaUs); bytes.Value(_drawElapsedUs);
        bytes.Value(UpdateCount); bytes.Value(DrawCount); bytes.Value(SkippedDrawCount); bytes.Value(LastDrawUs);
        bytes.Value(Time.Ticks); bytes.Value(Time.Frame); bytes.Value(Time.Delta);
    }
    public void Dispose()
    {
        if (_disposed) return;
        RequireThread();
        Uo.Render.ReplayRenderClock.Clear(); ReplayClockSource.Remove(); Active = null;
        Time.Ticks = _previousTicks; Time.Delta = _previousDelta; Time.Frame = _previousFrame;
        AtlasPageClock.NowMs = _previousAtlas; _disposed = true;
    }
}
#endif
