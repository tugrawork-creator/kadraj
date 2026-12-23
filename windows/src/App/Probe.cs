using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Kadraj.Capture;
using Kadraj.Interop;

namespace Kadraj.App
{
    /// <summary>Temporary: which of the stages between a window and the film stands still.</summary>
    static class Probe
    {
        public static readonly List<long> Paint = new List<long>(), Arrived = new List<long>(), Second = new List<long>(), Taken = new List<long>(), Loop = new List<long>(), Wrote = new List<long>();
        /// <summary>When, frames, pixels, busy %, milliseconds of dwm</summary>
        static readonly List<long[]> samples = new List<long[]>();
        static volatile bool ends;
        static Thread thread;

        public static void Add(List<long> to)
        {
            lock (to) to.Add(RecordingClock.Now);
        }

        public static void Start()
        {
            thread = new Thread(Watch);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.Highest;
            thread.Start();
            if (Environment.GetEnvironmentVariable("PROBE_FLUSH") == "1")
            {
                Thread flush = new Thread(delegate() { while (!ends) { if (DwmFlush() != 0) Thread.Sleep(10); Add(Second); } });
                flush.IsBackground = true;
                flush.Start();
            }
            Thread busy = new Thread(Busy);
            busy.IsBackground = true;
            busy.Start();
        }

        public static void Stop()
        {
            ends = true;
            thread.Join(1000);
        }

        static void Watch()
        {
            byte[] info = new byte[292];
            Process[] dwm = Process.GetProcessesByName("dwm");
            long idle0 = 0, all0 = 0;
            while (!ends)
            {
                BitConverter.GetBytes(292).CopyTo(info, 0);
                int r = DwmGetCompositionTimingInfo(IntPtr.Zero, info);
                long idle, kernel, user, cpu = 0;
                GetSystemTimes(out idle, out kernel, out user);
                long all = kernel + user, busy = all == all0 ? 0 : 100 - 100 * (idle - idle0) / (all - all0);
                idle0 = idle;
                all0 = all;
                foreach (Process p in dwm)
                    try { p.Refresh(); cpu += (long)p.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { cpu = -1; }
                samples.Add(new[] { RecordingClock.Now, r != 0 ? r : BitConverter.ToInt64(info, 56), BitConverter.ToInt64(info, 276), busy, cpu, BitConverter.ToInt64(info, 36) });
                Thread.Sleep(20);
            }
        }

        static readonly List<KeyValuePair<long, string>> programs = new List<KeyValuePair<long, string>>();

        /// <summary>Who has the processor, every half second. Only on GitHub's machines.</summary>
        static void Busy()
        {
            Dictionary<int, double> last = new Dictionary<int, double>();
            while (!ends)
            {
                long now = RecordingClock.Now;
                List<KeyValuePair<double, string>> list = new List<KeyValuePair<double, string>>();
                foreach (Process p in Process.GetProcesses())
                    using (p)
                        try
                        {
                            double ms = p.TotalProcessorTime.TotalMilliseconds, was;
                            if (last.TryGetValue(p.Id, out was) && ms > was) list.Add(new KeyValuePair<double, string>(ms - was, p.ProcessName));
                            last[p.Id] = ms;
                        }
                        catch (Exception) { }
                list.Sort(delegate(KeyValuePair<double, string> a, KeyValuePair<double, string> b) { return b.Key.CompareTo(a.Key); });
                string s = "";
                for (int i = 0; i < Math.Min(5, list.Count); i++) s += " " + list[i].Value + " " + (int)list[i].Key;
                programs.Add(new KeyValuePair<long, string>(now, s));
                Thread.Sleep(500);
            }
        }

        static long Gap(List<long> of, long from, long to)
        {
            long last = from, most = 0;
            lock (of)
                foreach (long t in of)
                    if (t > from && t < to) { most = Math.Max(most, t - last); last = t; }
            return Math.Max(most, to - last) / 10000;
        }

        /// <summary>One line for every recording: the longest time without one of each, up to the end.</summary>
        public static void Gaps(long first, long end)
        {
            Console.WriteLine("  boşluk ms: çizim " + Gap(Paint, first, end) + ", dwm " + Gap(Second, first, end) + ", gelen " + Gap(Arrived, first, end) + ", alınan " + Gap(Taken, first, end) + ", döngü " + Gap(Loop, first, end));
        }

        static int Count(List<long> of, long from, long to)
        {
            lock (of) return of.Count(delegate(long t) { return t >= from && t < to; });
        }

        public static void Print(RecordingClock clock, long first, double length)
        {
            Console.WriteLine("  ölçüm: film | çizim | gelen | dwm | alınan | yazılan | döngü | dwm kare | dwm piksel | tazeleme | işlemci % | dwm ms | örnek");
            long step = RecordingClock.Second / 10;
            for (long t = first - 3 * step; t < first + (long)(length * 1e7) + 25 * step; t += step)
            {
                List<long[]> s = samples.FindAll(delegate(long[] x) { return x[0] >= t && x[0] < t + step; }), before = samples.FindAll(delegate(long[] x) { return x[0] < t; });
                long[] a = before.Count > 0 ? before[before.Count - 1] : null, b = s.Count > 0 ? s[s.Count - 1] : null;
                string d = a == null || b == null ? "?" : (b[1] - a[1]) + " | " + (b[2] - a[2]) + " | " + (b[5] - a[5]) + " | " + (int)s.Average(delegate(long[] x) { return (double)x[3]; }) + " | " + (b[4] - a[4]);
                Console.WriteLine("  ölçüm: " + (clock.Position(t) / 1e7).ToString("0.0") + " | " + Count(Paint, t, t + step) + " | " + Count(Arrived, t, t + step) + " | " + Count(Second, t, t + step) + " | " + Count(Taken, t, t + step)
                    + " | " + Count(Wrote, t, t + step) + " | " + Count(Loop, t, t + step) + " | " + d + " | " + s.Count);
            }
            foreach (KeyValuePair<long, string> p in programs) Console.WriteLine("  ölçüm programlar " + (clock.Position(p.Key) / 1e7).ToString("0.0") + ":" + p.Value);
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmGetCompositionTimingInfo(IntPtr window, byte[] info);

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmFlush();

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    }
}
