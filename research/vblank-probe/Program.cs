// SPDX-License-Identifier: BSD-2-Clause
// Which Windows source gives a per-monitor refresh time good enough to pace mailbox presents?
// DXGI WaitForVBlank is the reference; D3DKMTGetScanLine and DwmGetCompositionTimingInfo are compared with it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

unsafe class Program
{
    [DllImport("dxgi")] static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
    [DllImport("dwmapi")] static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, byte* info);
    [DllImport("gdi32")] static extern int D3DKMTOpenAdapterFromGdiDisplayName(OpenName* o);
    [DllImport("gdi32")] static extern int D3DKMTGetScanLine(ScanLine* s);

    [StructLayout(LayoutKind.Sequential)] struct OpenName { public fixed char Name[32]; public uint Adapter, LuidLow; public int LuidHigh; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] struct ScanLine { public uint Adapter, Source; public byte InVBlank; public uint Line; }
    [StructLayout(LayoutKind.Sequential)] struct OutputDesc { public fixed char Name[32]; public int L, T, R, B, Attached, Rotation; public IntPtr Monitor; }

    static IntPtr Slot(IntPtr o, int i) => (*(IntPtr**)o)[i];
    static double Us(double ticks) => ticks * 1e6 / Stopwatch.Frequency;

    static double Pct(IEnumerable<double> v, double p) { var a = v.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[(int)((a.Length - 1) * p)]; }

    // distance from the nearest vblank, in us, signed
    static double Phase(double t, double origin, double period) { double d = (t - origin) / period; return Us((d - Math.Round(d)) * period); }

    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "shown") { Shown.Run(args.Length > 1 ? double.Parse(args[1]) : 10); return; }
        double seconds = args.Length > 0 ? double.Parse(args[0]) : 10;
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(iid, out IntPtr factory));
        var outs = new List<(string name, IntPtr output, string size)>();

        for (uint a = 0; ; a++)
        {
            IntPtr adapter;
            if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(factory, 12))(factory, a, &adapter) != 0) break;
            for (uint o = 0; ; o++)
            {
                IntPtr output; OutputDesc d;
                if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(adapter, 7))(adapter, o, &output) != 0) break;
                ((delegate* unmanaged<IntPtr, OutputDesc*, int>)Slot(output, 7))(output, &d);
                outs.Add((new string(d.Name), output, $"{d.R - d.L}x{d.B - d.T} at {d.L},{d.T}"));
            }
        }

        // DWM timing while the outputs are sampled
        var dwm = new List<(long vblank, long period)>();
        double dwmCost = 0; int dwmN = 0;
        bool stop = false;
        var dt = new Thread(() =>
        {
            byte* b = stackalloc byte[292];
            while (!Volatile.Read(ref stop))
            {
                new Span<byte>(b, 292).Clear(); *(uint*)b = 292;
                long t0 = Stopwatch.GetTimestamp();
                int hr = DwmGetCompositionTimingInfo(IntPtr.Zero, b);
                dwmCost += Us(Stopwatch.GetTimestamp() - t0); dwmN++;
                if (hr != 0) { Console.WriteLine($"DWM hr 0x{hr:x8}"); return; }
                long vb = *(long*)(b + 28);
                if (dwm.Count == 0 || dwm[^1].vblank != vb) dwm.Add((vb, *(long*)(b + 12)));
                Thread.Sleep(1);
            }
        });
        dt.Start();

        var res = new (List<long> vb, List<(long t, uint line, bool blank)> scan, double cost)[outs.Count];
        var threads = new List<Thread>();
        long end = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        for (int i = 0; i < outs.Count; i++)
        {
            int n = i; res[n] = (new(), new(), 0);
            var w = new Thread(() =>
            {
                var f = (delegate* unmanaged<IntPtr, int>)Slot(outs[n].output, 10);
                while (Stopwatch.GetTimestamp() < end) { if (f(outs[n].output) != 0) break; res[n].vb.Add(Stopwatch.GetTimestamp()); }
            }) { Priority = ThreadPriority.Highest };
            var s = new Thread(() =>
            {
                OpenName on = default; for (int k = 0; k < outs[n].name.Length && k < 31 && outs[n].name[k] != 0; k++) on.Name[k] = outs[n].name[k];
                int st = D3DKMTOpenAdapterFromGdiDisplayName(&on);
                if (st != 0) { Console.WriteLine($"{outs[n].name}: open adapter 0x{st:x8}"); return; }
                double cost = 0; var g = new Random(1);
                while (Stopwatch.GetTimestamp() < end)
                {
                    var q = new ScanLine { Adapter = on.Adapter, Source = on.Source };
                    long t0 = Stopwatch.GetTimestamp(); st = D3DKMTGetScanLine(&q); long t1 = Stopwatch.GetTimestamp();
                    if (st != 0) { Console.WriteLine($"{outs[n].name}: scanline 0x{st:x8}"); return; }
                    cost += Us(t1 - t0); res[n].scan.Add(((t0 + t1) / 2, q.Line, q.InVBlank != 0));
                    Thread.Sleep(g.Next(1, 8));
                }
                res[n].cost = cost / Math.Max(1, res[n].scan.Count);
            });
            threads.Add(w); threads.Add(s); w.Start(); s.Start();
        }
        foreach (var t in threads) t.Join();
        Volatile.Write(ref stop, true); dt.Join();

        for (int i = 0; i < outs.Count; i++)
        {
            var v = res[i].vb; Console.WriteLine($"== {outs[i].name.TrimEnd('\0')} {outs[i].size}: {v.Count} vblanks");
            if (v.Count < 100) continue;
            // least squares on the refresh index, twice: the second fit drops late wakes
            double p = Pct(v.Zip(v.Skip(1), (a, b) => (double)(b - a)), .5), o = v[0];
            var use = v.Select(x => (k: Math.Round((x - o) / p), t: (double)(x - v[0]))).ToArray();
            for (int pass = 0; pass < 3; pass++)
            {
                double mk = use.Average(x => x.k), mt = use.Average(x => x.t);
                p = use.Sum(x => (x.k - mk) * (x.t - mt)) / use.Sum(x => (x.k - mk) * (x.k - mk)); o = v[0] + mt - p * mk;
                double med = Pct(v.Select(x => Phase(x, o, p)), .5); o += med * Stopwatch.Frequency / 1e6;
                use = v.Where(x => Math.Abs(Phase(x, o, p)) < 100).Select(x => (k: Math.Round((x - o) / p), t: (double)(x - v[0]))).ToArray();
                if (use.Length < 50) break;
            }
            var e = v.Select(x => Phase(x, o, p)).ToArray();
            Console.WriteLine(FormattableString.Invariant($"  refresh {Stopwatch.Frequency / p:F4} Hz; DXGI wake error us p1 {Pct(e, .01):F0} p50 {Pct(e, .5):F0} p99 {Pct(e, .99):F0} max {e.Max():F0}"));
            var sc = res[i].scan;
            if (sc.Count > 50)
            {
                double top = sc.Max(x => x.line) + 1;
                // line/total * period = time since scanout start, up to a constant: spread is the error
                var ph = sc.Where(x => !x.blank && x.line > 0).Select(x => ((x.t - o) / p % 1 + 1) % 1 * 1).Zip(sc.Where(x => !x.blank && x.line > 0), (f, x) => (f, l: (double)x.line)).ToArray();
                double ml = ph.Average(x => x.l), mf = ph.Average(x => x.f), k = ph.Sum(x => (x.l - ml) * (x.f - mf)) / ph.Sum(x => (x.l - ml) * (x.l - ml));
                var er = ph.Select(x => Us((x.f - mf - k * (x.l - ml)) * p)).ToArray();
                Console.WriteLine(FormattableString.Invariant($"  scanline: call {res[i].cost:F1} us, max line {top - 1}, lines/refresh {1 / k:F0}, line 0 at {Us((mf - k * ml) * p):F0} us after vblank wake, error us p1 {Pct(er, .01):F0} p50 {Pct(er, .5):F0} p99 {Pct(er, .99):F0}"));
            }
            var dp = dwm.Select(x => Phase(x.vblank, o, p)).ToArray();
            Console.WriteLine(FormattableString.Invariant($"  DWM vblank vs this output us p1 {Pct(dp, .01):F0} p50 {Pct(dp, .5):F0} p99 {Pct(dp, .99):F0}"));
        }
        if (dwm.Count > 0) Console.WriteLine(FormattableString.Invariant($"DWM: call {dwmCost / dwmN:F1} us, {dwm.Count} distinct, period {Stopwatch.Frequency / Pct(dwm.Select(x => (double)x.period), .5):F4} Hz"));
    }
}
