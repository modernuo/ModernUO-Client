// SPDX-License-Identifier: BSD-2-Clause
// vblank-probe shown <seconds>: which client frame did each refresh show? Reads the CUO_PRESENT_MARKER cells of the running client
// from the desktop image (DXGI desktop duplication) every time the desktop changes. Copies only the marker strip; saves nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

static unsafe class Shown
{
    [DllImport("dxgi")] static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
    [DllImport("d3d11")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("dwmapi")] static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, byte* info);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct OutputDesc { public fixed char Name[32]; public int L, T, R, B, Attached, Rotation; public IntPtr Monitor; }
    [StructLayout(LayoutKind.Sequential)] struct TexDesc { public uint W, H, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public byte* Data; public uint Row, Depth; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public uint L, T, Front, R, B, Back; }
    [StructLayout(LayoutKind.Sequential)] struct FrameInfo { public long Present, Mouse; public uint Accumulated; public int Coalesced, Protected; public int PX, PY, PVisible; public uint Meta, Shape; }

    const int Cell = 4, Bits = 48;
    static IntPtr S(IntPtr o, int i) => (*(IntPtr**)o)[i];
    static void Ok(int hr, string what) { if (hr < 0) throw new Exception($"{what}: 0x{hr:x8}"); }
    static IntPtr Query(IntPtr o, string iid) { var g = new Guid(iid); IntPtr r; Ok(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)S(o, 0))(o, &g, &r), "QueryInterface"); return r; }
    static void Release(IntPtr o) => ((delegate* unmanaged<IntPtr, uint>)S(o, 2))(o);

    record struct Sample(long T, uint Frame, uint Ms, int Mode, int Mult, bool Locked, bool Moving, uint Acc);

    public static void Run(double seconds)
    {
        SetProcessDpiAwarenessContext(-4);
        var proc = Process.GetProcessesByName("cuo").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero) ?? throw new Exception("no cuo window");
        POINT origin = default; ClientToScreen(proc.MainWindowHandle, ref origin);
        var fid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); Ok(CreateDXGIFactory1(fid, out IntPtr fac), "factory");
        IntPtr adapter = default, output = default; OutputDesc od = default;
        for (uint a = 0; output == IntPtr.Zero; a++)
        {
            IntPtr ad; if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)S(fac, 12))(fac, a, &ad) != 0) throw new Exception("window is on no output");
            for (uint o = 0; ; o++)
            {
                IntPtr op; if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)S(ad, 7))(ad, o, &op) != 0) break;
                OutputDesc d; ((delegate* unmanaged<IntPtr, OutputDesc*, int>)S(op, 7))(op, &d);
                if (origin.X >= d.L && origin.X < d.R && origin.Y >= d.T && origin.Y < d.B) { adapter = ad; output = op; od = d; }
            }
        }
        Ok(D3D11CreateDevice(adapter, 0, 0, 0, 0, 0, 7, out IntPtr dev, out _, out IntPtr ctx), "device");
        IntPtr out1 = Query(output, "00cddea8-939b-4b83-a340-a685226666cc"), dup;
        Ok(((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)S(out1, 22))(out1, dev, &dup), "DuplicateOutput");
        var td = new TexDesc { W = Bits * Cell, H = Cell, Mips = 1, Array = 1, Format = 87, Samples = 1, Usage = 3, Cpu = 0x20000 };
        const int Ring = 4; var stage = stackalloc IntPtr[Ring]; var meta = new (long t, uint acc)[Ring];
        for (int i = 0; i < Ring; i++) Ok(((delegate* unmanaged<IntPtr, TexDesc*, void*, IntPtr*, int>)S(dev, 5))(dev, &td, null, &stage[i]), "staging");
        var box = new Box { L = (uint)(origin.X - od.L), T = (uint)(origin.Y - od.T), Back = 1 }; box.R = box.L + td.W; box.B = box.T + td.H;

        var all = new List<Sample>(20000); int bad = 0, n = 0, lost = 0;
        long end = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < end)
        {
            FrameInfo fi; IntPtr res;
            int hr = ((delegate* unmanaged<IntPtr, uint, FrameInfo*, IntPtr*, int>)S(dup, 8))(dup, 100, &fi, &res);
            if (hr == unchecked((int)0x887A0027)) continue; // timeout
            Ok(hr, "AcquireNextFrame");
            if (fi.Present != 0)
            {
                int slot = n % Ring;
                if (n >= Ring) Read(ctx, stage[slot], meta[slot], all, ref bad);
                IntPtr tex = Query(res, "6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                ((delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)S(ctx, 46))(ctx, stage[slot], 0, 0, 0, 0, tex, 0, &box);
                Release(tex); meta[slot] = (fi.Present, fi.Accumulated); n++; if (fi.Accumulated > 1) lost++;
            }
            Release(res); ((delegate* unmanaged<IntPtr, int>)S(dup, 14))(dup);
        }

        byte* info = stackalloc byte[292]; new Span<byte>(info, 292).Clear(); *(uint*)info = 292; Ok(DwmGetCompositionTimingInfo(0, info), "dwm");
        double period = *(long*)(info + 12); double ms = 1000.0 / Stopwatch.Frequency;
        Console.WriteLine(FormattableString.Invariant($"window at {origin.X},{origin.Y}; {n} desktop updates, {bad} without a readable marker, {lost} covered more than one update; refresh {Stopwatch.Frequency / period:F3} Hz"));
        if (Environment.GetEnvironmentVariable("SHOWN_CSV") is { Length: > 0 } csv)
            System.IO.File.WriteAllLines(csv, all.Select(x => FormattableString.Invariant($"{x.T},{x.Frame},{x.Ms},{x.Mode},{x.Mult},{(x.Locked ? 1 : 0)},{(x.Moving ? 1 : 0)},{x.Acc},{*(long*)(info + 28)},{(long)period}")));
        foreach (var g in Split(all, period))
        {
            var f = g[0]; int refreshes = 0, rep = 0, skip = 0, stall = 0; var adv = new List<double>(); var ph = new List<double>();
            for (int i = 1; i < g.Count; i++)
            {
                int slots = (int)Math.Round((g[i].T - g[i - 1].T) / period); if (slots <= 0 || slots > 12) continue; // a longer gap is a pause between walks
                int df = (ushort)(g[i].Frame - g[i - 1].Frame); double dms = (ushort)(g[i].Ms - g[i - 1].Ms);
                refreshes += slots; rep += slots - 1; if (df == 0) rep++;
                // the first frame after the repeats is the very next one drawn, and the game time in it is late as well: nothing was drawn in between
                if (slots > 1 && df == 1 && dms > period * ms * (slots - 0.5)) stall += slots - 1;
                for (int k = 1; k < slots; k++) adv.Add(0);
                adv.Add(dms); if (dms > period * ms * 1.5) skip++;
            }
            if (refreshes < 100) continue;
            double p = period * ms, mean = adv.Average(), sd = Math.Sqrt(adv.Average(x => (x - mean) * (x - mean)));
            int frames = (ushort)(g[^1].Frame - g[0].Frame);
            double sec = (g[^1].T - g[0].T) * ms / 1000;
            // worst single second: judder comes and goes
            int per = (int)(1000 / p), worst = 0; for (int i = 0; i + per <= adv.Count; i += per / 4) worst = Math.Max(worst, adv.Skip(i).Take(per).Count(x => x == 0 || x > p * 1.5));
            Console.WriteLine(FormattableString.Invariant($"{(f.Mode == 2 ? "mailbox" : f.Mode == 1 ? "vsync" : "immediate")} x{f.Mult} locked={f.Locked}: {sec:F1} s, drawn {frames / sec:F0}/s, refreshes {refreshes}, repeated {100.0 * rep / refreshes:F2}% (client drew nothing {100.0 * stall / refreshes:F2}%, frame missed its refresh {100.0 * (rep - stall) / refreshes:F2}%), skipped {100.0 * skip / refreshes:F2}%, worst second {worst} of {per}, uneven step sd {100 * sd / p:F1}% of a refresh"));
        }
    }

    // runs of moving frames in one mode
    static IEnumerable<List<Sample>> Split(List<Sample> all, double period)
        => all.Where(x => x.Moving).GroupBy(x => (x.Mode, x.Mult, x.Locked)).Select(g => g.ToList());

    static void Read(IntPtr ctx, IntPtr tex, (long t, uint acc) m, List<Sample> all, ref int bad)
    {
        Mapped map; Ok(((delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, Mapped*, int>)S(ctx, 14))(ctx, tex, 0, 1, 0, &map), "Map");
        ulong v = 0; byte* row = map.Data + map.Row * (Cell / 2);
        for (int i = 0; i < Bits; i++) v = v << 1 | (row[(i * Cell + Cell / 2) * 4 + 1] > 127 ? 1UL : 0);
        ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)S(ctx, 15))(ctx, tex, 0);
        if (v >> 40 != 0xB2 || (BitOperations.PopCount(v) & 1) != 0) { bad++; return; }
        all.Add(new Sample(m.t, (uint)(v >> 24 & 0xFFFF), (uint)(v >> 8 & 0xFFFF), (int)(v >> 6 & 3), (int)(v >> 3 & 7), (v & 4) != 0, (v & 2) != 0, m.acc));
    }
}
