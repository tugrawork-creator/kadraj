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

        static int Count(List<long> of, long from, long to)
        {
            lock (of) return of.Count(delegate(long t) { return t >= from && t < to; });
        }

        public static void Print(RecordingClock clock, long first, double length)
        {
            Console.WriteLine("  ölçüm: film | çizim | gelen | ikinci | alınan | yazılan | döngü | dwm kare | dwm piksel | tazeleme | işlemci % | dwm ms | örnek");
            long step = RecordingClock.Second / 10;
            for (long t = first - 3 * step; t < first + (long)(length * 1e7) + 25 * step; t += step)
            {
                List<long[]> s = samples.FindAll(delegate(long[] x) { return x[0] >= t && x[0] < t + step; }), before = samples.FindAll(delegate(long[] x) { return x[0] < t; });
                long[] a = before.Count > 0 ? before[before.Count - 1] : null, b = s.Count > 0 ? s[s.Count - 1] : null;
                string d = a == null || b == null ? "?" : (b[1] - a[1]) + " | " + (b[2] - a[2]) + " | " + (b[5] - a[5]) + " | " + (int)s.Average(delegate(long[] x) { return (double)x[3]; }) + " | " + (b[4] - a[4]);
                Console.WriteLine("  ölçüm: " + (clock.Position(t) / 1e7).ToString("0.0") + " | " + Count(Paint, t, t + step) + " | " + Count(Arrived, t, t + step) + " | " + Count(Second, t, t + step) + " | " + Count(Taken, t, t + step)
                    + " | " + Count(Wrote, t, t + step) + " | " + Count(Loop, t, t + step) + " | " + d + " | " + s.Count);
            }
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmGetCompositionTimingInfo(IntPtr window, byte[] info);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    }
}
